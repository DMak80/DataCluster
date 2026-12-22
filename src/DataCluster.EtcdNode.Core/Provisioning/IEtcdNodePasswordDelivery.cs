using DataCluster.Shared.Core;
using DataCluster.Shared.Core.Hosting;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.Core.Provisioning;

/// <summary>Доставка пароля лидером членам managed/external
/// (arch/etcdnode/processes/g-etcd-auth.md §3, задача 8). Интерфейс — для
/// инъекции тест-двойка в риг membership (задача 9): реальный путь доставки
/// (лидер → API managed-агента по mTLS контура) из тест-хост-процесса
/// недостижим (прецедент — RigGateway: EtcdNodeSpec без host-портов, хост не
/// резолвит DNS docker-сети).</summary>
public interface IEtcdNodePasswordDelivery
{
    /// <summary>Гейт MembershipProcess.AddAsync/ResumeAsync — ПЕРЕД PromoteAsync:
    /// выдать пароль узлу etcd-node-&lt;k&gt; и подтвердить auth (появление
    /// /etcd/instances/etcd-node-&lt;k&gt;) в бюджете NodeBootSec. Успех → promote
    /// разрешён; исчерпание бюджета → ошибка тика (rollback-ветка AddAsync).</summary>
    Task<Result> DeliverAndConfirmAsync(int k, ILoopProgress? progress, CancellationToken ct);

    /// <summary>Фаза тика ReconcileLoop: для каждого члена без ключа
    /// /etcd/instances/&lt;id&gt; — выдать пароль (200 → подтверждение получено,
    /// ключ появится сам; 409/ошибка — лог без пароля, повтор следующим тиком,
    /// g §3). Члены с instances-ключом (лидер/seed/подтверждённые) — пропуск.</summary>
    Task<Result> TickAsync(IReadOnlyList<EtcdMember> members, CancellationToken ct);
}
