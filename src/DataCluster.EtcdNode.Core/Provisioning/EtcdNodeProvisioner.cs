using DataCluster.EtcdNode.Core.Docker.Drivers;

namespace DataCluster.EtcdNode.Core.Provisioning;

/// <summary>Провижининг managed-узла etcd (arch/etcdnode/05-membership.md): контейнер/сервис
/// драйвером в сети контура установки поставки (сеть создаёт поставка — воркер
/// её не создаёт; контейнер/сервис — с сетью из ключа) → health-поллинг
/// клиентской грани по имени узла (http://etcd-node-<k>:2379) до бюджета NodeBootSec с прогресс-отметками
/// итераций (ILoopProgress — watchdog не сносит reconcile в законном
/// ожидании загрузки, arch/etcdnode/06-node-supervision.md §3). Идемпотентен: каждый шаг перепроверяет
/// факт (Ensure* драйвера — no-op при наличии).</summary>
public sealed class EtcdNodeProvisioner(
    IEtcdNodeDriver driver,
    DataCluster.Shared.Etcd.Client.IEtcdGateway etcd,
    Membership.EtcdProvisioningOptions provisioning,
    DataCluster.Shared.Core.Hosting.ILoopProgress? progress = null)
{
    // Бюджет готовности читается на каждой попытке: live-обновление
    // NodeBootSec (/settings/**) применяется к следующей операции.
    private int NodeBootSec => Math.Max(1, provisioning.NodeBootSec);

    public async Task<Result> EnsureNodeAsync(EtcdNodeSpec spec, CancellationToken ct)
    {
        var node = await driver.EnsureNodeAsync(spec, ct);
        if (!node.IsSuccess)
            return node;

        // Health-поллинг клиентской грани по имени узла сети контура
        // (arch/etcdnode/04-placement.md): доступ только внутри сети контура,
        // host-публикаций нет.
        var probeEndpoint = $"http://{PlainEtcdNodeDriver.NodeName(spec.K)}:{PlainEtcdNodeDriver.ClientPortConst}";
        var deadline = DateTimeOffset.UtcNow.AddSeconds(NodeBootSec);
        Result last = Result.Success();
        while (DateTimeOffset.UtcNow < deadline)
        {
            var status = await etcd.StatusAsync(probeEndpoint, ct);
            progress?.Mark(); // heartbeat: исполненная итерация health-ожидания (arch/etcdnode/06-node-supervision.md §3)
            if (status.IsSuccess)
                return Result.Success();
            last = Result.Failed(status.Error!);
            await Task.Delay(1000, ct);
        }

        return Result.Failed(new ApplicationException(
            $"etcd-node-{spec.K}: client endpoint {probeEndpoint} did not come up within {NodeBootSec} s: {last.Error?.Message}"));
    }
}
