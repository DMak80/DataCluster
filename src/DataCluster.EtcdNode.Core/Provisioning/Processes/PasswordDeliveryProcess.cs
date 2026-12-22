using DataCluster.EtcdNode.Core.Api;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Core;
using DataCluster.Shared.Core.Hosting;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.Core.Provisioning.Processes;

/// <summary>Состояния доставки пароля (arch/etcdnode/processes/enums.md §7) —
/// внутренний enum процесса. Источник истины подтверждения — ключ
/// /etcd/instances/&lt;id&gt; (g §3): агент подтвердил auth — ключ появился сам.</summary>
internal enum PasswordDeliveryState
{
    /// <summary>Пароля в памяти нет.</summary>
    Unset,

    /// <summary>Лидер отправил пароль, подтверждения нет.</summary>
    Sending,

    /// <summary>Агент подтвердил аутентификацию (200 / instances-ключ).</summary>
    Confirmed,

    /// <summary>Агент отверг пароль: 409/ошибка.</summary>
    Rejected,
}

/// <summary>Доставка пароля лидером членам managed/external
/// (arch/etcdnode/processes/g-etcd-auth.md §3, задача 8). Пароль лидера — из
/// <see cref="EtcdCredentialStore"/> (после auth у лидера пароль есть).
/// Триггер — отсутствие своего ключа /etcd/instances/&lt;id&gt;; подтверждение —
/// появление ключа. Пароль НЕ логируется (только имя узла / HTTP-код / сеть).
/// Реализация <see cref="IEtcdNodePasswordDelivery"/>; интерфейс — для
/// тест-двойка в риг (задача 9).</summary>
public sealed class PasswordDeliveryProcess(
    IEtcdGateway gateway,
    string endpoint,
    EtcdNodeNeighborClient neighbor,
    EtcdCredentialStore store,
    EtcdProvisioningOptions options,
    TimeProvider clock,
    ILogger<PasswordDeliveryProcess>? logger = null) : IEtcdNodePasswordDelivery
{
    /// <summary>Гейт AddAsync/ResumeAsync — ПЕРЕД PromoteAsync: выдать пароль
    /// etcd-node-&lt;k&gt; и подтвердить auth (instances-ключ) в бюджете
    /// NodeBootSec; итерации с progress.Mark(), задержка ~1 с (паттерн
    /// EtcdNodeProvisioner.EnsureNodeAsync).</summary>
    public async Task<Result> DeliverAndConfirmAsync(int k, ILoopProgress? progress, CancellationToken ct)
    {
        if (!store.TryGet(out _, out var password))
            return Result.Failed(new InvalidOperationException(
                $"etcd-node-{k}: password is not available (leader is not authenticated yet)"));

        var nodeName = $"etcd-node-{k}";
        var nodeUrl = $"https://{nodeName}:8080/api/etcd/password";
        var instancesKey = EtcdDomainKeys.InstancesPrefix + nodeName;
        var deadline = clock.GetUtcNow().AddSeconds(options.NodeBootSec);
        Result last = Result.Success();

        while (clock.GetUtcNow() < deadline)
        {
            progress?.Mark(); // heartbeat исполненной итерации ожидания

            // Подтверждение — instances-ключ члена появился.
            var inst = await gateway.GetAsync(endpoint, instancesKey, ct);
            if (inst.IsSuccess && inst.Value is not null)
                return Result.Success();

            // Не подтверждён — выдаем пароль (200 → ждём подтверждения на
            // следующей итерации; 409/ошибка — повтор в бюджете).
            var delivered = await neighbor.PostPasswordAsync(nodeUrl, password, ct);
            last = delivered.IsSuccess
                ? Result.Success()
                : Result.Failed(delivered.Error!);
            await Task.Delay(1000, ct);
        }

        return Result.Failed(new ApplicationException(
            $"etcd-node-{k}: password delivery not confirmed within {options.NodeBootSec}s: "
            + $"{last.Error?.Message}"));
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

            var instancesKey = EtcdDomainKeys.InstancesPrefix + name;
            var inst = await gateway.GetAsync(endpoint, instancesKey, ct);
            if (inst.IsSuccess && inst.Value is not null)
                continue; // auth подтверждён (лидер/seed/подтверждённый член) — пропуск

            var nodeUrl = $"https://{name}:8080/api/etcd/password";
            var delivered = await neighbor.PostPasswordAsync(nodeUrl, password, ct);
            var state = delivered.IsSuccess
                ? PasswordDeliveryState.Sending // отправлен; подтверждение — instances-ключ следующим тиком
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
