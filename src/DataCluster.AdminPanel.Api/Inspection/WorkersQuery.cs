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
    string ApplyStatus);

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
        var target = snapshot?.WorkerCerts.FirstOrDefault(e => e.Name == WorkerNames.EtcdNode)?.Cert;
        return new WorkersViewDto(
        [
            new(
                WorkerNames.EtcdNode,
                [.. (snapshot?.WorkerEndpoints ?? []).Select(e => new WorkerInstanceDto(
                    e.InstanceId,
                    e.Url,
                    e.SinceUnix,
                    (snapshot?.WorkerHealth?.FirstOrDefault(h => h.InstanceId == e.InstanceId)?.Status
                        ?? WorkerHealthStatus.Unreachable).ToString().ToLowerInvariant(),
                    e.CertThumbprint,
                    ApplyStatus(target, e.CertThumbprint)))],
                target is null ? null : new WorkerCertDto(
                    target.Thumbprint, target.Subject, target.Issuer, target.San,
                    target.NotBefore.ToUnixTimeSeconds(), target.NotAfter.ToUnixTimeSeconds(),
                    target.UpdatedUnix, target.UpdatedBy),
                [.. certs.Select(c => new CertCheckDto(c.Name, c.Valid, c.Reason, c.IsServer, c.IsOwn))],
                snapshot?.ApiClientServices ?? []),
        ]);
    }

    /// <summary>applied | pending-restart | unknown (нет целевого серта или thumbprint инстанса).</summary>
    public static string ApplyStatus(WorkerApiCert? target, string? instanceThumbprint)
    {
        if (target is null || instanceThumbprint is null)
            return "unknown";
        return target.Thumbprint == instanceThumbprint ? "applied" : "pending-restart";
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
