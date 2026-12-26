using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DataCluster.Shared.Core.Docker;

/// <summary>
/// Хост-часть механизма тега локальных образов по ветке
/// (arch/etcdnode/processes/m-branch-image-tag.md): вывод ветки из worktree
/// (в т.ч. через .git-файл gitdir:), имя образа с тегом ветки, отпечаток
/// входов каждого из четырёх образов и чтение Label dc.image.inputs.
/// Файл подключается в E2ePrepare и оба интеграционных тест-проекта.
/// </summary>
public static class BranchImageTag
{
    public const string InputsLabel = "dc.image.inputs";

    private static readonly string[] SharedDirs =
    [
        "src/DataCluster.Shared.Core",
        "src/DataCluster.Shared.Docker",
        "src/DataCluster.Shared.Etcd",
        "src/DataCluster.Shared.Metrics",
        "src/DataCluster.Shared.Tls",
    ];

    private static readonly string[] SharedFiles =
    [
        "src/Directory.Build.props",
        "src/Directory.Packages.props",
        "src/DataCluster.slnx",
    ];

    private static readonly Dictionary<string, (string[] Dirs, string[] Files, string Dockerfile)> Inputs =
        new(StringComparer.Ordinal)
        {
            ["etcdnode"] = (
                ["src/DataCluster.EtcdNode.App", "src/DataCluster.EtcdNode.Core", "docker/etcdnode"],
                ["src/DataCluster.EtcdNode.App/DataCluster.EtcdNode.App.csproj"],
                "docker/etcdnode/Dockerfile"),
            ["startup-panel"] = (
                ["src/DataCluster.StartupPanel.Api", "src/DataCluster.StartupPanel.Core", "docker/startup-panel"],
                ["src/DataCluster.StartupPanel.Api/DataCluster.StartupPanel.Api.csproj"],
                "docker/startup-panel/Dockerfile"),
            ["adminpanel"] = (
                [
                    "src/DataCluster.AdminPanel.Api",
                    "src/DataCluster.AdminPanel.Core",
                    "src/DataCluster.AdminPanel.Etcd",
                    "frontend",
                ],
                ["docker/adminpanel/Dockerfile.e2e", "src/DataCluster.AdminPanel.Api/DataCluster.AdminPanel.Api.csproj"],
                "docker/adminpanel/Dockerfile.e2e"),
            ["s3worker"] = (
                ["src/DataCluster.S3Worker.App", "src/DataCluster.S3Worker.Core", "docker/s3worker"],
                ["src/DataCluster.S3Worker.App/DataCluster.S3Worker.App.csproj"],
                "docker/s3worker/Dockerfile"),
        };

    /// <summary>Корень worktree, найденный по docker/etcdnode/Dockerfile.</summary>
    public static string Root { get; } = FindRoot(AppContext.BaseDirectory);

    /// <summary>Текущий тег ветки (fail-fast при detached HEAD).</summary>
    public static string Current => BranchImageName.Sanitize(BranchFor(Root));

    /// <summary>Образ репозитория с тегом текущей ветки.</summary>
    public static string Image(string repository) => $"{repository}:{Current}";

    public static string FindRoot(string start)
    {
        var dir = new DirectoryInfo(start);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "docker", "etcdnode", "Dockerfile")))
            dir = dir.Parent;
        return dir?.FullName
            ?? throw new ApplicationException("the repository root (docker/etcdnode/Dockerfile) was not found");
    }

    /// <summary>Имя ветки из git-факта; в worktree .git — файл "gitdir: …".</summary>
    public static string BranchFor(string root)
    {
        var gitDir = GitDirFor(root);
        if (gitDir.Length == 0)
            return "";
        var headPath = Path.Combine(gitDir, "HEAD");
        if (!File.Exists(headPath))
            return "";
        var head = File.ReadAllText(headPath).Trim();
        const string prefix = "ref: refs/heads/";
        return head.StartsWith(prefix, StringComparison.Ordinal)
            ? head[prefix.Length..]
            : ""; // detached HEAD: тег ветки не определён
    }

    /// <summary>Санитизированный тег ближайшей локальной ветки-предка HEAD
    /// (базовая ветка трека/задачи); null, если предков нет.</summary>
    public static string? BaseTag(string root)
    {
        var branch = BranchFor(root);
        if (branch.Length == 0)
            return null;
        var refs = RunGit(root, ["for-each-ref", "--format=%(refname:short)", "refs/heads"]);
        string? best = null;
        long bestTs = long.MinValue;
        foreach (var line in refs.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (line == branch || GitExitCode(root, ["merge-base", "--is-ancestor", line, "HEAD"]) != 0)
                continue;
            var tsText = RunGit(root, ["log", "-1", "--format=%ct", line]).Trim();
            if (long.TryParse(tsText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ts)
                && (ts > bestTs || (ts == bestTs && best is not null
                    && string.CompareOrdinal(line, best) < 0)))
            {
                bestTs = ts;
                best = line;
            }
        }
        if (best is null)
            return null;
        try { return BranchImageName.Sanitize(best); }
        catch (InvalidOperationException) { return null; } // fail-safe: только REBUILD
    }

    /// <summary>Отпечаток всех входов одного локального образа: исходники,
    /// общие библиотеки, Dockerfile, конфиги сборки и image ID базовых FROM.
    /// null — отпечаток неизвестен (базовый FROM-образ ещё не стянут), что
    /// ведёт к fail-safe REBUILD без REUSE/TAG-FROM-BASE.</summary>
    public static string? InputsFingerprint(string root, string service)
    {
        if (!Inputs.TryGetValue(service, out var spec))
            throw new ApplicationException($"unknown local image service '{service}'");

        var entries = new List<(string Path, byte[] Content)>();
        foreach (var rel in SharedDirs.Concat(spec.Dirs))
            CollectFiles(root, rel, entries);
        foreach (var rel in SharedFiles.Concat(spec.Files))
        {
            var abs = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(abs))
                entries.Add((rel, File.ReadAllBytes(abs)));
        }
        entries.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (path, content) in entries)
        {
            Feed(hash, path);
            Feed(hash, "\0");
            Feed(hash, content.Length.ToString(CultureInfo.InvariantCulture));
            Feed(hash, "\0");
            hash.AppendData(content);
            Feed(hash, "\0");
        }

        foreach (var fromImage in FromImages(root, spec.Dockerfile))
        {
            var id = DockerInspect(fromImage, "{{.Id}}");
            if (id is null)
                return null; // базовый FROM-образ ещё не стянут → отпечаток неизвестен → REBUILD
            Feed(hash, "from:" + fromImage + "=" + id.Trim() + "\0");
        }
        return Convert.ToHexString(hash.GetHashAndReset())[..16].ToLowerInvariant();
    }

    /// <summary>Значение Label dc.image.inputs у локального образа; null, если
    /// образа нет либо Label отсутствует/нечитаем.</summary>
    public static string? ReadInputsLabel(string image)
    {
        var raw = DockerInspect(image, $"{{{{index .Config.Labels \"{InputsLabel}\"}}}}");
        if (raw is null)
            return null;
        var label = raw.Trim();
        return label.Length == 0 || label == "<no value>" ? null : label;
    }

    private static void Feed(IncrementalHash hash, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        hash.AppendData(bytes);
    }

    private static void CollectFiles(string root, string relDir, List<(string Path, byte[] Content)> entries)
    {
        var absDir = Path.Combine(root, relDir.Replace('/', Path.DirectorySeparatorChar));
        if (!Directory.Exists(absDir))
            return;
        foreach (var abs in Directory.EnumerateFiles(absDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, abs).Replace(Path.DirectorySeparatorChar, '/');
            // SPA-бандл генерируется npm run build в gitignored wwwroot/assets:
            // это артефакт сборки, а не вход образа.
            if (rel.StartsWith("src/DataCluster.AdminPanel.Api/wwwroot/assets/", StringComparison.Ordinal))
                continue;
            var segments = rel.Split('/');
            if (segments.Any(s => s is "bin" or "obj" or "node_modules" or "dist" or ".vite"))
                continue;
            entries.Add((rel, File.ReadAllBytes(abs)));
        }
    }

    private static List<string> FromImages(string root, string dockerfile)
    {
        var path = Path.Combine(root, dockerfile.Replace('/', Path.DirectorySeparatorChar));
        var aliases = new HashSet<string>(StringComparer.Ordinal);
        var images = new List<string>();
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (!line.StartsWith("FROM ", StringComparison.OrdinalIgnoreCase))
                continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                continue;
            var image = parts[1];
            if (!aliases.Contains(image) && image != "scratch" && !images.Contains(image))
                images.Add(image);
            if (parts.Length >= 4 && parts[2].Equals("AS", StringComparison.OrdinalIgnoreCase))
                aliases.Add(parts[3]);
        }
        return images;
    }

    private static string GitDirFor(string root)
    {
        var dotGit = Path.Combine(root, ".git");
        if (Directory.Exists(dotGit))
            return dotGit;
        if (File.Exists(dotGit))
        {
            var text = File.ReadAllText(dotGit).Trim();
            const string prefix = "gitdir: ";
            if (!text.StartsWith(prefix, StringComparison.Ordinal))
                return "";
            var path = text[prefix.Length..].Trim();
            return Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(root, path));
        }
        return "";
    }

    private static string RunGit(string root, string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0)
            throw new ApplicationException($"git {string.Join(' ', args)} → {p.ExitCode}: {stderr.Trim()}");
        return stdout;
    }

    private static int GitExitCode(string root, string[] args)
    {
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args)
            psi.ArgumentList.Add(arg);
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode;
    }

    private static string? DockerInspect(string image, string format)
    {
        var psi = new ProcessStartInfo("docker")
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in new[] { "image", "inspect", "--format", format, image })
            psi.ArgumentList.Add(arg);
        using var p = Process.Start(psi)!;
        var stdout = p.StandardOutput.ReadToEnd();
        p.StandardError.ReadToEnd();
        p.WaitForExit();
        return p.ExitCode == 0 ? stdout : null;
    }
}
