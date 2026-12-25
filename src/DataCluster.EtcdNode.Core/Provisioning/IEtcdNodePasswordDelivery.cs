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
    /// если /etcd/instances/&lt;nodeName&gt; уже есть — успех без вызова; иначе
    /// выдать пароль узлу &lt;nodeName&gt; и подтвердить доставку (HTTP 200 =
    /// PASSWORD_CONFIRMED, g §3) в бюджете NodeBootSec. 409/ошибка — повтор в
    /// бюджете; исчерпание → ошибка тика (rollback-ветка AddAsync). Managed-член
    /// до promote — learner: instances-ключ и проверка кредов агентом — после
    /// promote (05-membership.md §2).</summary>
    Task<Result> DeliverAndConfirmAsync(string nodeName, ILoopProgress? progress, CancellationToken ct);

    /// <summary>Фаза тика ReconcileLoop: для каждого члена без ключа
    /// /etcd/instances/&lt;id&gt; — выдать пароль (200 = PASSWORD_CONFIRMED; ключ
    /// появится после promote; 409/ошибка — лог без пароля, повтор следующим
    /// тиком, g §3). Члены с instances-ключом (лидер/seed/подтверждённые) —
    /// пропуск.</summary>
    Task<Result> TickAsync(IReadOnlyList<EtcdMember> members, CancellationToken ct);
}
