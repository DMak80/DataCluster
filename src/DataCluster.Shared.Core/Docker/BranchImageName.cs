using System.Text;

namespace DataCluster.Shared.Core.Docker;

/// <summary>
/// Имя тега локальных образов DataCluster: канонический дефолт <c>dev</c>
/// при отсутствии env <c>DC_IMAGE_TAG</c>, иначе санитизированное значение
/// этого env (mechanism — arch/etcdnode/processes/m-branch-image-tag.md).
/// Харнесс на хосте вычисляет тег из ветки и передаёт его явно либо через
/// <c>DC_IMAGE_TAG</c> в контейнеры панели/агента.
/// </summary>
public static class BranchImageName
{
    public const string DefaultTag = "dev";
    public const string TagEnvVar = "DC_IMAGE_TAG";

    /// <summary>Текущий тег из env (для контейнеров панели и агента).</summary>
    public static string Tag => FromEnvironment(Environment.GetEnvironmentVariable(TagEnvVar));

    /// <summary>Полное имя образа с тегом из env или дефолтом <c>dev</c>.</summary>
    public static string For(string repository, string? tag = null)
        => $"{repository}:{tag ?? Tag}";

    /// <summary>Полное имя образа с тегом из инъецированного getenv (без
    /// обращения к процессному окружению).</summary>
    public static string For(string repository, Func<string, string?> getenv)
        => For(repository, FromEnvironment(getenv(TagEnvVar)));

    /// <summary>Значение env или дефолт; непустое значение санитизируется.</summary>
    public static string FromEnvironment(string? raw)
        => string.IsNullOrWhiteSpace(raw) ? DefaultTag : Sanitize(raw);

    /// <summary>Санитизация имени ветки до допустимого docker-тега:
    /// <c>[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}</c>; пустой результат — fail-fast.</summary>
    public static string Sanitize(string branch)
    {
        ArgumentNullException.ThrowIfNull(branch);
        var sb = new StringBuilder(branch.Length);
        foreach (var c in branch)
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '_' or '.' or '-' ? c : '-');

        var tag = sb.ToString().TrimStart('-', '.');
        if (tag.Length > 128)
            tag = tag[..128].TrimEnd('-', '.');
        if (tag.Length == 0 || !(char.IsAsciiLetterOrDigit(tag[0]) || tag[0] == '_'))
            throw new InvalidOperationException(
                $"cannot derive a docker image tag from branch '{branch}'");
        return tag;
    }
}
