using DataCluster.EtcdNode.Core.Api;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Core;
using DataCluster.Shared.Core.Hosting;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.Core.Provisioning.Processes;

/// <summary>Состояния доставки пароля (arch/etcdnode/processes/enums.md §7) —
/// внутренний enum процесса. Подтверждение доставки — HTTP 200 (g §3:
/// PASSWORD_CONFIRMED); ключ /etcd/instances/&lt;id&gt; — признак подтверждённой
/// агентом аутентификации (появляется после promote, voter; 05-membership.md §2).</summary>
internal enum PasswordDeliveryState
{
    /// <summary>Пароля в памяти нет.</summary>
    Unset,

    /// <summary>Лидер отправил пароль, HTTP 200 ещё не получен.</summary>
    Sending,

    /// <summary>Доставка подтверждена: HTTP 200 на POST /api/etcd/password.</summary>
    Confirmed,

    /// <summary>Агент отверг пароль: 409/ошибка.</summary>
    Rejected,
}

/// <summary>Доставка пароля лидером членам managed/external
/// (arch/etcdnode/processes/g-etcd-auth.md §3, задача 8). Пароль лидера — из
/// <see cref="EtcdCredentialStore"/> (после auth у лидера пароль есть).
/// Триггер — отсутствие своего ключа /etcd/instances/&lt;id&gt;; подтверждение
/// доставки — HTTP 200 (PASSWORD_CONFIRMED), instances-ключ появляется после
/// promote (voter; 05-membership.md §2). Пароль НЕ логируется (только имя узла /
/// HTTP-код / сеть).
/// Реализация <see cref="IEtcdNodePasswordDelivery"/>; интерфейс — для
/// тест-двойка в риг (задача 9).</summary>
public sealed class PasswordDeliveryProcess(
    IEtcdGateway gateway,
    string endpoint,
    EtcdNodeNeighborClient neighbor,
    EtcdCredentialStore store,
    EtcdProvisioningOptions options,
    TimeProvider clock,
    ILoopProgress? progress = null,
    ILogger<PasswordDeliveryProcess>? logger = null) : IEtcdNodePasswordDelivery
{
    /// <summary>Гейт AddAsync/ResumeAsync — ПЕРЕД PromoteAsync: если instances-ключ
    /// уже есть — успех без вызова; иначе выдать пароль etcd-node-&lt;k&gt; и
    /// подтвердить доставку (HTTP 200 = PASSWORD_CONFIRMED, g §3) — успех сразу,
    /// НЕ дожидаясь instances-ключа (managed до promote — learner, KV-RPC
    /// отвергаются 503; 05-membership.md §2). 409/ошибка — повтор в бюджете
    /// NodeBootSec с progress.Mark() и задержкой ~1 с (паттерн
    /// EtcdNodeProvisioner.EnsureNodeAsync); исчерпание — ошибка.</summary>
    public async Task<Result> DeliverAndConfirmAsync(int k, ILoopProgress? progress, CancellationToken ct)
    {
        if (!store.TryGet(out _, out var password))
            return Result.Failed(new InvalidOperationException(
                $"etcd-node-{k}: password is not available (leader is not authenticated yet)"));

        var nodeName = $"etcd-node-{k}";
        var nodeUrl = $"https://{nodeName}:8080/api/etcd/password";
        var instancesKey = EtcdDomainKeys.InstancesPrefix + nodeName;
        var deadline = clock.GetUtcNow().AddSeconds(options.NodeBootSec);
        Exception? lastError = null;

        while (clock.GetUtcNow() < deadline)
        {
            progress?.Mark(); // heartbeat исполненной итерации ожидания

            // Ключ уже есть — агент подтвердил аутентификацию (после promote).
            var inst = await gateway.GetAsync(endpoint, instancesKey, ct);
            if (inst.IsSuccess && inst.Value is not null)
                return Result.Success();

            // Выдаём пароль: 200 = доставка подтверждена (PASSWORD_CONFIRMED,
            // g §3) — успех сразу, без ожидания instances-ключа; 409/ошибка —
            // повтор в бюджете.
            var delivered = await neighbor.PostPasswordAsync(nodeUrl, password, ct);
            if (delivered.IsSuccess)
                return Result.Success();
            lastError = delivered.Error;
            await Task.Delay(1000, ct);
        }

        return Result.Failed(new ApplicationException(
            $"etcd-node-{k}: password delivery not confirmed within {options.NodeBootSec}s: "
            + $"{lastError?.Message}"));
    }

    /// <summary>Фаза тика: для каждого члена без instances-ключа — выдать
    /// пароль. Индивидуальные отказы (409/сеть) — лог без пароля + повтор
    /// следующим тиком (g §3 PASSWORD_REJECTED); тик не рвётся.</summary>
    public async Task<Result> TickAsync(IReadOnlyList<EtcdMember> members, CancellationToken ct)
    {
        if (!store.TryGet(out _, out var password))
            return Result.Success(); // у лидера ещё нет пароля — нечего выдавать (повтор тиком)

        foreach (var member in members)
        {
            var name = member.Name;
            if (string.IsNullOrEmpty(name))
                continue;

            // Heartbeat итерации тика по члену (ILoopProgress → HealthState):
            // последовательные POST с таймаутом на недоступных членов не должны
            // превышать порог watchdog reconcile без отметок прогресса.
            progress?.Mark();

            var instancesKey = EtcdDomainKeys.InstancesPrefix + name;
            var inst = await gateway.GetAsync(endpoint, instancesKey, ct);
            if (inst.IsSuccess && inst.Value is not null)
                continue; // auth подтверждён (лидер/seed/подтверждённый член) — пропуск

            var nodeUrl = $"https://{name}:8080/api/etcd/password";
            var delivered = await neighbor.PostPasswordAsync(nodeUrl, password, ct);
            var state = delivered.IsSuccess
                ? PasswordDeliveryState.Confirmed // 200 = PASSWORD_CONFIRMED (g §3)
                : PasswordDeliveryState.Rejected;

            // Пароль в лог НЕ пишется — только имя узла, состояние и причина.
            if (state == PasswordDeliveryState.Rejected)
                logger?.LogWarning(
                    "password delivery to {Node} rejected: {Message} — retry next tick",
                    name, delivered.Error?.Message);
            else
                logger?.LogDebug("password delivery to {Node}: {State}", name, state);
        }

        return Result.Success();
    }
}
