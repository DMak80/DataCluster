using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd;
using DataCluster.AdminPanel.Etcd.Workers;
using DataCluster.Shared.Core;

namespace DataCluster.AdminPanel.Api.Inspection;

/// <summary>Ответ GET /api/workers: только агенты etcdnode, health, серты и проверка.</summary>
public sealed record WorkersViewDto(IReadOnlyList<WorkerViewDto> Workers);

public sealed record WorkerViewDto(
    string Worker,
    IReadOnlyList<WorkerInstanceDto> Instances,
    WorkerCertDto? TargetCert,
    IReadOnlyList<CertCheckDto> Certs,
    IReadOnlyList<string> ApiClientServices);

public sealed record WorkerInstanceDto(
    string Instance,
    string Url,
    long SinceUnix,
    string? Health,
    string? CertThumbprint,
    string ApplyStatus,
    string? TargetCertThumbprint = null);

public sealed record WorkerCertDto(
    string Thumbprint,
    string Subject,
    string Issuer,
    IReadOnlyList<string> San,
    long NotBeforeUnix,
    long NotAfterUnix,
    long UpdatedUnix,
    string? UpdatedBy);

public sealed record CertCheckDto(string Name, bool Valid, string? Reason, bool IsServer, bool IsOwn);

/// <summary>Снапшот → карточка единственного воркера etcdnode: чистая функция.</summary>
public static class WorkersMapper
{
    public static WorkersViewDto Map(EtcdSnapshot? snapshot, IReadOnlyList<CertCheck> certs)
    {
        var usedNames = snapshot?.Domain?.UsedNames;
        var commonTarget = snapshot?.WorkerCerts.FirstOrDefault(e => e.Name == WorkerNames.EtcdNode)?.Cert;

        // Целевой серт managed-инстанса берётся по имени из реестра UsedNames, иначе общий серт.
        WorkerApiCert? TargetFor(string instance)
            => usedNames?.Contains(instance) == true
                ? snapshot?.WorkerCerts.FirstOrDefault(e => e.Name == instance)?.Cert
                : commonTarget;

        return new WorkersViewDto(
        [
            new(
                WorkerNames.EtcdNode,
                [.. (snapshot?.WorkerEndpoints ?? []).Select(e =>
                {
                    var target = TargetFor(e.InstanceId);
                    return new WorkerInstanceDto(
                        e.InstanceId,
                        e.Url,
                        e.SinceUnix,
                        (snapshot?.WorkerHealth?.FirstOrDefault(h => h.InstanceId == e.InstanceId)?.Status
                            ?? WorkerHealthStatus.Unreachable).ToString().ToLowerInvariant(),
                        e.CertThumbprint,
                        ApplyStatus(target, e.CertThumbprint),
                        target?.Thumbprint);
                })],
                commonTarget is null ? null : new WorkerCertDto(
                    commonTarget.Thumbprint, commonTarget.Subject, commonTarget.Issuer, commonTarget.San,
                    commonTarget.NotBefore.ToUnixTimeSeconds(), commonTarget.NotAfter.ToUnixTimeSeconds(),
                    commonTarget.UpdatedUnix, commonTarget.UpdatedBy),
                [.. certs.Select(c => new CertCheckDto(c.Name, c.Valid, c.Reason, c.IsServer, c.IsOwn))],
                snapshot?.ApiClientServices ?? []),
        ]);
    }

    /// <summary>applied | cert-error | unknown (нет thumbprint инстанса).</summary>
    public static string ApplyStatus(WorkerApiCert? target, string? instanceThumbprint)
    {
        if (instanceThumbprint is null) return "unknown";
        return target is not null && target.Thumbprint == instanceThumbprint ? "applied" : "cert-error";
    }
}

/// <summary>Хендлер: store + checker → карточка воркера.</summary>
public sealed class WorkersQueryHandler(
    ISnapshotStore store,
    DataCluster.AdminPanel.Api.Certs.CertificateCheckService certs)
{
    public Result<WorkersViewDto> Handle()
        => Result<WorkersViewDto>.Success(WorkersMapper.Map(store.Current, certs.Check()));
}
