using System.Diagnostics;
using System.Text;

// Фаза подготовки docker-статики интеграционных тестов etcdNode — ОТДЕЛЬНЫЙ
// запуск ДО тестов, одним процессом: publish DataCluster.EtcdNode.App
// (self-contained, RID хоста) в artifacts/e2e/etcdnode и docker build образа
// datacluster/etcdnode:dev (в образ — только publish-вывод). Тестовые процессы
// статику не строят — параллельные dotnet publish в общий каталог ломают друг
// друга; запись взаимоисключается локом подготовки artifacts/e2e/.prepare.lock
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

        await Prepare.EnsureEtcdNodeImageAsync(root, ct);
        await Prepare.EnsureStartupPanelImageAsync(root, ct);
        await Prepare.EnsureAdminPanelImageAsync(root, ct);
        await Prepare.EnsureServiceProbeImageAsync(ct);
    }
    finally
    {
        prepareLock?.Dispose();
    }
}

internal static class Prepare
{
    public static async Task EnsureEtcdNodeImageAsync(string root, CancellationToken ct)
    {
        // RID хоста: self-contained publish агента (в образ — только
        // publish-вывод, канон «сборка на хосте, в контейнер — артефакты»).
        var rid = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
            == System.Runtime.InteropServices.Architecture.Arm64 ? "linux-arm64" : "linux-x64";
        var publishDir = Path.Combine(root, "artifacts", "e2e", "etcdnode");

        var sw = Stopwatch.StartNew();
        StaticPhase($"etcdnode-image datacluster/etcdnode:dev: dotnet publish EtcdNode.App self-contained {rid} (host)…");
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
        StaticPhase($"etcdnode-image datacluster/etcdnode:dev: publish ready in {sw.Elapsed.TotalSeconds:F0} s — docker build (context root)…");

        sw.Restart();
        await RunAsync("docker",
        [
            "build", "-q", "-f", $"{root}/docker/etcdnode/Dockerfile",
            "--build-arg", "ETCDNODE_PUBLISH_DIR=artifacts/e2e/etcdnode",
            "-t", "datacluster/etcdnode:dev", root,
        ], ct, timeout: TimeSpan.FromMinutes(10),
            logFile: StaticProcessLogPath("etcdnode-image"));
        StaticPhase($"etcdnode-image datacluster/etcdnode:dev: ready in {sw.Elapsed.TotalSeconds:F0} s");
    }

    // Панель старта (arch/startup-panel/05-deployment.md §3): self-contained
    // publish Api (RID хоста, как etcdnode) + docker build
    // datacluster/startup-panel:dev — порядок прогона: etcdnode → panel.
    public static async Task EnsureStartupPanelImageAsync(string root, CancellationToken ct)
    {
        var rid = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
            == System.Runtime.InteropServices.Architecture.Arm64 ? "linux-arm64" : "linux-x64";
        var publishDir = Path.Combine(root, "artifacts", "e2e", "startup-panel");

        var sw = Stopwatch.StartNew();
        StaticPhase($"panel-image datacluster/startup-panel:dev: dotnet publish StartupPanel.Api self-contained {rid} (host)…");
        await RunAsync("dotnet",
        [
            "publish", $"{root}/src/DataCluster.StartupPanel.Api/DataCluster.StartupPanel.Api.csproj",
            "-c", "Release", "-r", rid, "--self-contained", "-o", publishDir,
            "--nologo", "/nodeReuse:false",
        ], ct, timeout: TimeSpan.FromMinutes(10), env: NoMsBuildReuseEnv,
            logFile: StaticProcessLogPath("startup-panel-publish"));
        StaticPhase($"panel-image datacluster/startup-panel:dev: publish ready in {sw.Elapsed.TotalSeconds:F0} s — docker build (context root)…");

        sw.Restart();
        await RunAsync("docker",
        [
            "build", "-q", "-f", $"{root}/docker/startup-panel/Dockerfile",
            "--build-arg", "STARTUP_PANEL_PUBLISH_DIR=artifacts/e2e/startup-panel",
            "-t", "datacluster/startup-panel:dev", root,
        ], ct, timeout: TimeSpan.FromMinutes(10),
            logFile: StaticProcessLogPath("startup-panel-image"));
        StaticPhase($"panel-image datacluster/startup-panel:dev: ready in {sw.Elapsed.TotalSeconds:F0} s");
    }

    // AdminPanel (arch/adminpanel/01-architecture.md §9): SPA и publish
    // выполняются НА ХОСТЕ, в образ — только артефакты.
    public static async Task EnsureAdminPanelImageAsync(string root, CancellationToken ct)
    {
        var rid = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture
            == System.Runtime.InteropServices.Architecture.Arm64 ? "linux-arm64" : "linux-x64";
        var publishDir = Path.Combine(root, "artifacts", "e2e", "adminpanel");
        var frontend = $"{root}/frontend";

        var sw = Stopwatch.StartNew();
        StaticPhase("adminpanel-image datacluster/adminpanel:dev: npm ci (host)…");
        await RunAsync("npm", ["--prefix", frontend, "ci"], ct,
            timeout: TimeSpan.FromMinutes(10),
            logFile: StaticProcessLogPath("adminpanel-npm-ci"));
        StaticPhase($"adminpanel-image datacluster/adminpanel:dev: npm ci ready in {sw.Elapsed.TotalSeconds:F0} s — npm run build (host)…");

        sw.Restart();
        await RunAsync("npm", ["--prefix", frontend, "run", "build"], ct,
            timeout: TimeSpan.FromMinutes(10),
            logFile: StaticProcessLogPath("adminpanel-npm-build"));
        StaticPhase($"adminpanel-image datacluster/adminpanel:dev: SPA build ready in {sw.Elapsed.TotalSeconds:F0} s — dotnet publish (host)…");

        sw.Restart();
        await RunAsync("dotnet",
        [
            "publish", $"{root}/src/DataCluster.AdminPanel.Api/DataCluster.AdminPanel.Api.csproj",
            "-c", "Release", "-r", rid, "--self-contained", "-o", publishDir,
            "--nologo", "/nodeReuse:false",
        ], ct, timeout: TimeSpan.FromMinutes(10), env: NoMsBuildReuseEnv,
            logFile: StaticProcessLogPath("adminpanel-publish"));
        StaticPhase($"adminpanel-image datacluster/adminpanel:dev: publish ready in {sw.Elapsed.TotalSeconds:F0} s — docker build (context root)…");

        sw.Restart();
        await RunAsync("docker",
        [
            "build", "-q", "-f", $"{root}/docker/adminpanel/Dockerfile.e2e",
            "--build-arg", "ADMINPANEL_PUBLISH_DIR=artifacts/e2e/adminpanel",
            "-t", "datacluster/adminpanel:dev", root,
        ], ct, timeout: TimeSpan.FromMinutes(10),
            logFile: StaticProcessLogPath("adminpanel-image"));
        StaticPhase($"adminpanel-image datacluster/adminpanel:dev: ready in {sw.Elapsed.TotalSeconds:F0} s");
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
    {
        var dir = new DirectoryInfo(start);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docker", "etcdnode", "Dockerfile")))
            dir = dir.Parent;
        return dir?.FullName
            ?? throw new ApplicationException("the repository root (docker/etcdnode/Dockerfile) was not found");
    }

    // ===== Per-process журналы статических фаз =====

    // Суффикс {ветка|fallback}-{pid} вычисляется ОДИН раз на процесс; соседние
    // процессы (любые ветки) пишут в разные файлы.
    private static readonly string ProcessLogSuffix = ComputeProcessLogSuffix();

    private static string StaticProcessLogPath(string step)
        => $"/tmp/datacluster-e2e-static-process-{ProcessLogSuffix}-{step}.log";

    private static string ComputeProcessLogSuffix()
    {
        string root;
        try { root = FindRoot(AppContext.BaseDirectory); }
        catch { root = AppContext.BaseDirectory; }
        var branch = BranchFor(root);
        if (branch.Length == 0)
            branch = "fallback";
        return $"{branch}-{Environment.ProcessId}";
    }

    private static string BranchFor(string root)
    {
        try
        {
            var head = File.ReadAllText(Path.Combine(root, ".git", "HEAD")).Trim();
            const string prefix = "ref: refs/heads/";
            return head.StartsWith(prefix, StringComparison.Ordinal)
                ? head[prefix.Length..]
                : head.Length == 40 ? head[..12] : "";
        }
        catch
        {
            return "";
        }
    }

    private static void StaticPhase(string message)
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
