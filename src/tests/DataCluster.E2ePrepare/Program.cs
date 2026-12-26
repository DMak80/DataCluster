using System.Diagnostics;
using System.Text;

// Фаза подготовки docker-статики интеграционных тестов — ОТДЕЛЬНЫЙ запуск
// ДО тестов: тег формируется из текущей git-ветки (в т.ч. worktree с
// .git-файлом gitdir:), по каждому из четырёх локальных образов принимается
// решение REUSE / TAG-FROM-BASE / REBUILD по отпечатку входов
// (arch/etcdnode/processes/m-branch-image-tag.md). Publish выполняется на
// хосте, в образ — только publish-вывод; запись в publish-каталог этого
// worktree взаимоисключается локом artifacts/e2e/.prepare.lock
// (НЕ глобальный лок запуска серий — тестируемые процессы лок не берут).
//
// Запуск: dotnet run --project src/tests/DataCluster.E2ePrepare -c Release

Console.WriteLine("[PHASE] e2e-prepare: building static assets (publish + docker image)…");
var sw = Stopwatch.StartNew();
using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

await PrepareAsync(cts.Token);
Console.WriteLine(
    $"[PHASE] e2e-prepare: done in {sw.Elapsed.TotalSeconds:F0} s — tests can be run");
return;

static async Task PrepareAsync(CancellationToken ct)
{
    var root = Prepare.FindRoot(AppContext.BaseDirectory);
    var lockPath = Path.Combine(root, "artifacts", "e2e", ".prepare.lock");
    FileStream? prepareLock = null;
    try
    {
        try
        {
            prepareLock = await E2ePrepareLock.AcquireAsync(lockPath, ct);
        }
        catch (IOException e)
        {
            string holder;
            try { holder = File.ReadAllText(lockPath).Trim(); }
            catch { holder = "<unreadable>"; }
            throw new ApplicationException(
                "another preparation holds the lock for over "
                + $"{(int)E2ePrepareLock.TotalBudget.TotalMinutes} min (holder: {holder})", e);
        }

        var tag = BranchImageTag.Current;
        var baseTag = BranchImageTag.BaseTag(root);
        Prepare.StaticPhase($"branch tag {tag} (base {baseTag ?? "none"}) — preparing 4 local images");
        await Prepare.EnsureEtcdNodeImageAsync(root, tag, baseTag, ct);
        await Prepare.EnsureStartupPanelImageAsync(root, tag, baseTag, ct);
        await Prepare.EnsureAdminPanelImageAsync(root, tag, baseTag, ct);
        await Prepare.EnsureS3WorkerImageAsync(root, tag, baseTag, ct);
        await Prepare.EnsureServiceProbeImageAsync(ct);
    }
    finally
    {
        prepareLock?.Dispose();
    }
}

internal static class Prepare
{
    // Решение по одному образу: REUSE (отпечаток совпал) либо TAG-FROM-BASE
    // (тега ветки нет, у базовой ветки образ с тем же отпечатком). Иначе
    // вызывающая фаза делает полную пересборку под тем же тегом ветки.
    private static async Task<bool> TryReuseOrTagFromBaseAsync(
        string service, string repository, string tag, string? baseTag,
        string fingerprint, CancellationToken ct)
    {
        var image = $"{repository}:{tag}";
        var existing = BranchImageTag.ReadInputsLabel(image);
        if (existing == fingerprint)
        {
            StaticPhase($"{service}-image {image}: REUSE fingerprint={fingerprint}");
            return true;
        }
        if (existing is null && baseTag is not null && baseTag != tag)
        {
            var baseImage = $"{repository}:{baseTag}";
            if (BranchImageTag.ReadInputsLabel(baseImage) == fingerprint)
            {
                StaticPhase($"{service}-image {image}: TAG-FROM-BASE {baseImage} fingerprint={fingerprint}");
                await RunAsync("docker", ["tag", baseImage, image], ct,
                    timeout: TimeSpan.FromSeconds(30),
                    logFile: StaticProcessLogPath($"{service}-tag-from-base"));
                return true;
            }
        }
        return false;
    }

    public static async Task EnsureEtcdNodeImageAsync(
        string root, string tag, string? baseTag, CancellationToken ct)
    {
        const string service = "etcdnode";
        const string repository = "datacluster/etcdnode";
        var image = $"{repository}:{tag}";
        var fingerprint = BranchImageTag.InputsFingerprint(root, service);
        if (fingerprint is not null
            && await TryReuseOrTagFromBaseAsync(service, repository, tag, baseTag, fingerprint, ct))
            return;

        // RID хоста: self-contained publish агента (в образ — только
        // publish-вывод, канон «сборка на хосте, в контейнер — артефакты»).
        var rid = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
            == System.Runtime.InteropServices.Architecture.Arm64 ? "linux-arm64" : "linux-x64";
        var publishDir = Path.Combine(root, "artifacts", "e2e", "etcdnode");

        var sw = Stopwatch.StartNew();
        StaticPhase($"{service}-image {image}: REBUILD fingerprint={fingerprint ?? "unknown"}: dotnet publish EtcdNode.App self-contained {rid} (host)…");
        // NoMsBuildReuseEnv: build-server/ноды переживают сборку и держат
        // stdout-пайп после завершения publish — без реюза процесс умирает
        // вместе с пайпом; зависание = fail-fast за бюджет.
        await RunAsync("dotnet",
        [
            "publish", $"{root}/src/DataCluster.EtcdNode.App/DataCluster.EtcdNode.App.csproj",
            "-c", "Release", "-r", rid, "--self-contained", "-o", publishDir,
            "--nologo", "/nodeReuse:false",
        ], ct, timeout: TimeSpan.FromMinutes(10), env: NoMsBuildReuseEnv,
            logFile: StaticProcessLogPath("etcdnode-publish"));
        StaticPhase($"{service}-image {image}: publish ready in {sw.Elapsed.TotalSeconds:F0} s — docker build (context root)…");

        sw.Restart();
        await RunAsync("docker", BuildArgs(root, "docker/etcdnode/Dockerfile",
            "ETCDNODE_PUBLISH_DIR=artifacts/e2e/etcdnode", image, fingerprint),
            ct, timeout: TimeSpan.FromMinutes(10),
            logFile: StaticProcessLogPath("etcdnode-image"));
        StaticPhase($"{service}-image {image}: REBUILD ready in {sw.Elapsed.TotalSeconds:F0} s fingerprint={fingerprint ?? "unknown"}");
    }

    // Панель старта (arch/startup-panel/05-deployment.md §3): self-contained
    // publish Api (RID хоста, как etcdnode) + docker build — порядок прогона:
    // etcdnode → panel.
    public static async Task EnsureStartupPanelImageAsync(
        string root, string tag, string? baseTag, CancellationToken ct)
    {
        const string service = "startup-panel";
        const string repository = "datacluster/startup-panel";
        var image = $"{repository}:{tag}";
        var fingerprint = BranchImageTag.InputsFingerprint(root, service);
        if (fingerprint is not null
            && await TryReuseOrTagFromBaseAsync(service, repository, tag, baseTag, fingerprint, ct))
            return;

        var rid = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
            == System.Runtime.InteropServices.Architecture.Arm64 ? "linux-arm64" : "linux-x64";
        var publishDir = Path.Combine(root, "artifacts", "e2e", "startup-panel");

        var sw = Stopwatch.StartNew();
        StaticPhase($"{service}-image {image}: REBUILD fingerprint={fingerprint ?? "unknown"}: dotnet publish StartupPanel.Api self-contained {rid} (host)…");
        await RunAsync("dotnet",
        [
            "publish", $"{root}/src/DataCluster.StartupPanel.Api/DataCluster.StartupPanel.Api.csproj",
            "-c", "Release", "-r", rid, "--self-contained", "-o", publishDir,
            "--nologo", "/nodeReuse:false",
        ], ct, timeout: TimeSpan.FromMinutes(10), env: NoMsBuildReuseEnv,
            logFile: StaticProcessLogPath("startup-panel-publish"));
        StaticPhase($"{service}-image {image}: publish ready in {sw.Elapsed.TotalSeconds:F0} s — docker build (context root)…");

        sw.Restart();
        await RunAsync("docker", BuildArgs(root, "docker/startup-panel/Dockerfile",
            "STARTUP_PANEL_PUBLISH_DIR=artifacts/e2e/startup-panel", image, fingerprint),
            ct, timeout: TimeSpan.FromMinutes(10),
            logFile: StaticProcessLogPath("startup-panel-image"));
        StaticPhase($"{service}-image {image}: REBUILD ready in {sw.Elapsed.TotalSeconds:F0} s fingerprint={fingerprint ?? "unknown"}");
    }

    // AdminPanel (arch/adminpanel/01-architecture.md §9): SPA и publish
    // выполняются НА ХОСТЕ, в образ — только артефакты.
    public static async Task EnsureAdminPanelImageAsync(
        string root, string tag, string? baseTag, CancellationToken ct)
    {
        const string service = "adminpanel";
        const string repository = "datacluster/adminpanel";
        var image = $"{repository}:{tag}";
        var fingerprint = BranchImageTag.InputsFingerprint(root, service);
        if (fingerprint is not null
            && await TryReuseOrTagFromBaseAsync(service, repository, tag, baseTag, fingerprint, ct))
            return;

        var rid = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
            == System.Runtime.InteropServices.Architecture.Arm64 ? "linux-arm64" : "linux-x64";
        var publishDir = Path.Combine(root, "artifacts", "e2e", "adminpanel");
        var frontend = $"{root}/frontend";

        var sw = Stopwatch.StartNew();
        StaticPhase($"{service}-image {image}: REBUILD fingerprint={fingerprint ?? "unknown"}: npm ci (host)…");
        await RunAsync("npm", ["--prefix", frontend, "ci"], ct,
            timeout: TimeSpan.FromMinutes(10),
            logFile: StaticProcessLogPath("adminpanel-npm-ci"));
        StaticPhase($"{service}-image {image}: npm ci ready in {sw.Elapsed.TotalSeconds:F0} s — npm run build (host)…");

        sw.Restart();
        await RunAsync("npm", ["--prefix", frontend, "run", "build"], ct,
            timeout: TimeSpan.FromMinutes(10),
            logFile: StaticProcessLogPath("adminpanel-npm-build"));
        StaticPhase($"{service}-image {image}: SPA build ready in {sw.Elapsed.TotalSeconds:F0} s — dotnet publish (host)…");

        sw.Restart();
        await RunAsync("dotnet",
        [
            "publish", $"{root}/src/DataCluster.AdminPanel.Api/DataCluster.AdminPanel.Api.csproj",
            "-c", "Release", "-r", rid, "--self-contained", "-o", publishDir,
            "--nologo", "/nodeReuse:false",
        ], ct, timeout: TimeSpan.FromMinutes(10), env: NoMsBuildReuseEnv,
            logFile: StaticProcessLogPath("adminpanel-publish"));
        StaticPhase($"{service}-image {image}: publish ready in {sw.Elapsed.TotalSeconds:F0} s — docker build (context root)…");

        sw.Restart();
        await RunAsync("docker", BuildArgs(root, "docker/adminpanel/Dockerfile.e2e",
            "ADMINPANEL_PUBLISH_DIR=artifacts/e2e/adminpanel", image, fingerprint),
            ct, timeout: TimeSpan.FromMinutes(10),
            logFile: StaticProcessLogPath("adminpanel-image"));
        StaticPhase($"{service}-image {image}: REBUILD ready in {sw.Elapsed.TotalSeconds:F0} s fingerprint={fingerprint ?? "unknown"}");
    }

    // S3Worker (этап 8): publish на хосте, в образ — только publish-вывод;
    // общий тег ветки и отпечаток входов по m-branch-image-tag.md.
    public static async Task EnsureS3WorkerImageAsync(
        string root, string tag, string? baseTag, CancellationToken ct)
    {
        const string service = "s3worker";
        const string repository = "datacluster/s3worker";
        var image = $"{repository}:{tag}";
        var fingerprint = BranchImageTag.InputsFingerprint(root, service);
        if (fingerprint is not null
            && await TryReuseOrTagFromBaseAsync(service, repository, tag, baseTag, fingerprint, ct))
            return;

        var rid = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
            == System.Runtime.InteropServices.Architecture.Arm64 ? "linux-arm64" : "linux-x64";
        var publishDir = Path.Combine(root, "artifacts", "e2e", "s3worker");

        var sw = Stopwatch.StartNew();
        StaticPhase($"{service}-image {image}: REBUILD fingerprint={fingerprint ?? "unknown"}: dotnet publish S3Worker.App self-contained {rid} (host)…");
        await RunAsync("dotnet",
        [
            "publish", $"{root}/src/DataCluster.S3Worker.App/DataCluster.S3Worker.App.csproj",
            "-c", "Release", "-r", rid, "--self-contained", "-o", publishDir,
            "--nologo", "/nodeReuse:false",
        ], ct, timeout: TimeSpan.FromMinutes(10), env: NoMsBuildReuseEnv,
            logFile: StaticProcessLogPath("s3worker-publish"));
        StaticPhase($"{service}-image {image}: publish ready in {sw.Elapsed.TotalSeconds:F0} s — docker build (context root)…");

        sw.Restart();
        await RunAsync("docker", BuildArgs(root, "docker/s3worker/Dockerfile",
            "S3WORKER_PUBLISH_DIR=artifacts/e2e/s3worker", image, fingerprint),
            ct, timeout: TimeSpan.FromMinutes(10),
            logFile: StaticProcessLogPath("s3worker-image"));
        StaticPhase($"{service}-image {image}: REBUILD ready in {sw.Elapsed.TotalSeconds:F0} s fingerprint={fingerprint ?? "unknown"}");
    }

    private static string[] BuildArgs(
        string root, string dockerfile, string buildArg, string image, string? fingerprint)
    {
        var args = new List<string>
        {
            "build", "-q", "-f", $"{root}/{dockerfile}", "--build-arg", buildArg,
        };
        if (fingerprint is not null)
        {
            args.Add("--label");
            args.Add($"{BranchImageTag.InputsLabel}={fingerprint}");
        }
        args.Add("-t");
        args.Add(image);
        args.Add(root);
        return args.ToArray();
    }

    // Long-running probe-образ сервисных интеграций: локальный registry,
    // N2. Образ не пушится; отсутствие — pull. Команда в декларацию сервиса
    // не добавляется (план этапа 2).
    public static async Task EnsureServiceProbeImageAsync(CancellationToken ct)
    {
        const string image = "192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21";
        var sw = Stopwatch.StartNew();
        StaticPhase($"service probe image {image}: docker image inspect…");
        var present = await TryRunAsync("docker", ["image", "inspect", image], ct,
            timeout: TimeSpan.FromSeconds(30),
            logFile: StaticProcessLogPath("service-probe-inspect"));
        if (present)
        {
            StaticPhase($"service probe image {image}: already present in {sw.Elapsed.TotalSeconds:F0} s");
            return;
        }

        StaticPhase($"service probe image {image}: docker pull…");
        sw.Restart();
        await RunAsync("docker", ["pull", image], ct,
            timeout: TimeSpan.FromMinutes(10),
            logFile: StaticProcessLogPath("service-probe-pull"));
        StaticPhase($"service probe image {image}: ready in {sw.Elapsed.TotalSeconds:F0} s");
    }

    private static async Task<bool> TryRunAsync(
        string file, string[] args, CancellationToken ct, TimeSpan timeout,
        string? logFile = null)
    {
        try
        {
            await RunAsync(file, args, ct, timeout, logFile: logFile);
            return true;
        }
        catch (ApplicationException)
        {
            return false;
        }
    }

    public static string FindRoot(string start)
        => BranchImageTag.FindRoot(start);

    // ===== Per-process журналы статических фаз =====

    // Суффикс {ветка|fallback}-{pid} вычисляется ОДИН раз на процесс; соседние
    // процессы (любые ветки) пишут в разные файлы.
    private static readonly string ProcessLogSuffix = ComputeProcessLogSuffix();

    private static string StaticProcessLogPath(string step)
        => $"/tmp/datacluster-e2e-static-process-{ProcessLogSuffix}-{step}.log";

    private static string ComputeProcessLogSuffix()
    {
        string root;
        try { root = BranchImageTag.FindRoot(AppContext.BaseDirectory); }
        catch { root = AppContext.BaseDirectory; }
        var branch = BranchImageTag.BranchFor(root);
        if (branch.Length == 0)
            branch = "fallback";
        return $"{branch}-{Environment.ProcessId}";
    }

    public static void StaticPhase(string message)
        => Console.WriteLine($"{DateTime.UtcNow:HH:mm:ss} [PHASE] e2e-static: {message}");

    // NoMsBuildReuseEnv: долгоживущие MSBuild/Roslyn build-server'ы переживают
    // процесс сборки и удерживают stdout-пайп навсегда — отключаем обе формы
    // реюза: сборка живёт ровно столько, сколько её процесс.
    private static readonly IReadOnlyDictionary<string, string> NoMsBuildReuseEnv =
        new Dictionary<string, string>
        {
            ["DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER"] = "1",
            ["MSBUILDDISABLENODEREUSE"] = "1",
            ["UseSharedCompilation"] = "false",
        };

    /// <summary>Процесс с бюджетом: по истечении дерево процесса убивается,
    /// наружу ApplicationException с хвостом вывода; полный вывод — в logFile
    /// (успех и таймаут — единый журнал). Оба потока читаются ПАРАЛЛЕЛЬНО и
    /// БЕЗ токена бюджета: при kill пайпы закрываются, чтения завершаются
    /// сами, накопленный вывод доступен.</summary>
    private static async Task RunAsync(
        string file, string[] args, CancellationToken ct, TimeSpan timeout,
        IReadOnlyDictionary<string, string>? env = null,
        string? logFile = null)
    {
        var psi = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
        if (env is not null)
            foreach (var (key, value) in env)
                psi.EnvironmentVariables[key] = value;
        using var process = new Process { StartInfo = psi };
        process.Start();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        var outTask = process.StandardOutput.ReadToEndAsync();
        var errTask = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token);
            var output = await outTask;
            var error = await errTask;
            await WriteLogAsync(logFile, output + error);
            if (process.ExitCode != 0)
                throw new ApplicationException(
                    $"{file} {string.Join(' ', args)} → {process.ExitCode}: {error.Trim()}");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch
            {
                // процесс мог уже выйти
            }

            var killed = string.Concat(await Task.WhenAll(outTask, errTask));
            await WriteLogAsync(logFile, killed);
            var tail = OutputTail(killed, lines: 40);
            throw new ApplicationException(
                $"{file} {string.Join(' ', args)} did not finish within {timeout.TotalSeconds:0} s — killed"
                + (tail.Length == 0 ? "" : $"; output tail:\n{tail}"));
        }
    }

    private static async Task WriteLogAsync(string? logFile, string output)
    {
        if (logFile is null)
            return;
        try
        {
            await File.AppendAllTextAsync(logFile, output);
        }
        catch
        {
            // файловая телеметрия — «лучшими усилиями», не роняет подготовку
        }
    }

    // Последние строки вывода — для диагностики в исключении (полный лог
    // сборки в исключение не влезает, ошибки обычно в конце).
    private static string OutputTail(string text, int lines)
    {
        var all = text.Split(
            ['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join("\n", all.TakeLast(lines));
    }
}

/// <summary>Файловый лок подготовки статики `artifacts/e2e/.prepare.lock`:
/// взаимное исключение ЗАПИСИ в publish-каталог одного worktree (НЕ глобальный
/// лок запуска серий; тестируемые процессы лок не берут). Занят — поллинг
/// шагом 5 с, общий бюджет 10 минут; pid/started владельца пишется В ОТКРЫТЫЙ
/// лок-файл — через тот же удерживаемый FileStream, что держит лок (отдельное
/// открытие пути при удерживаемом FileShare.None конфликтует само с собой);
/// освобождение — Dispose потока-владельца (finally).</summary>
internal static class E2ePrepareLock
{
    public static readonly TimeSpan PollStep = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan TotalBudget = TimeSpan.FromMinutes(10);

    /// <summary>Захват лока. Занят (IOException от FileShare.None) — ждёт до
    /// бюджета; истёкший бюджет — исходный IOException наружу (вызывающий
    /// оборачивает в ApplicationException; при живом держателе лок-файл
    /// нечитаем — FileShare.None — и сообщение деградирует до
    /// holder: &lt;unreadable&gt;).</summary>
    public static async Task<FileStream> AcquireAsync(string lockPath, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + TotalBudget;
        while (true)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lockPath)!);
            FileStream? stream = null;
            try
            {
                stream = new FileStream(
                    lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                stream.SetLength(0);
                var payload = System.Text.Encoding.UTF8.GetBytes(
                    $"pid={Environment.ProcessId} started={DateTime.UtcNow:O}");
                await stream.WriteAsync(payload, ct);
                await stream.FlushAsync(ct);
                return stream;
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                // Хэндл освобождаем ДО retry: «утёкший» stream продолжал бы
                // держать лок до конца процесса.
                if (stream is not null)
                    await stream.DisposeAsync();
                await Task.Delay(PollStep, ct);
            }
            catch
            {
                if (stream is not null)
                    await stream.DisposeAsync();
                throw;
            }
        }
    }
}
