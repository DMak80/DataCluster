using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.App.Loops;

/// <summary>Факты наблюдения лидерского тика: state-листы и проблемы узлов
/// (arch/etcdnode/processes/b-node-supervisor.md §2) + состав кластера для
/// фазы доставки пароля (g §3).</summary>
internal sealed record LeaderFacts(
    IReadOnlyList<EtcdNodesParser.ManagedNodeState> Nodes,
    IReadOnlyList<ManagedDeadFact> Dead,
    IReadOnlyList<EtcdMember> Members);

/// <summary>Фазовые делегаты лидерского тика: наблюдение, состав, надзор,
/// доставка пароля членам (g §3), затем завершающая цепочка сертов и сервисов,
/// выравнивание воркеров, фаза cert-rotation (при наличии) и формирование
/// отметок воркеров процессом J
/// (arch/etcdnode/08-operability.md §1, processes/j-worker-coordination.md §1).</summary>
internal sealed record LeaderTickPhases(
    Func<CancellationToken, Task<Result<LeaderFacts>>> Facts,
    Func<LeaderFacts, CancellationToken, Task<Result>> Membership,
    Func<LeaderFacts, CancellationToken, Task<Result>> Supervisor,
    Func<LeaderFacts, CancellationToken, Task<Result>> Password,
    Func<CancellationToken, Task<Result>> ApiTls,
    Func<CancellationToken, Task<Result>> Services,
    Func<CancellationToken, Task<Result>> Workers,
    Func<CancellationToken, Task<Result>> Coordination,
    Func<CancellationToken, Task<Result>>? CertRotation = null);

/// <summary>Исполнение лидерского тика под единым клеймом. ApiTls, Services,
/// Workers, CertRotation (при наличии) и Coordination — завершающая цепочка
/// одного тика, но перед каждым её шагом работает один и тот же
/// cancellation-гейт: упакованная в Result потеря отмены прерывает цепочку.
/// Обычные отказы накапливаются; ApiTls/Services/Workers/CertRotation/
/// Coordination вызываются даже после отказа наблюдения/membership.</summary>
internal sealed class LeaderTick(LeaderTickPhases phases, ILogger<LeaderTick> logger,
    WorkerReconcileBudget? budget = null,
    Func<string?>? structuralOpProbe = null)
{
    public async Task<Result> RunAsync(CancellationToken ct)
    {
        var errors = new List<Exception>();
        budget?.Reset();
        Result<LeaderFacts>? facts = null;

        ThrowIfCancellation(ct);
        try
        {
            facts = await phases.Facts(ct);
        }
        catch (Exception e)
        {
            if (e is OperationCanceledException)
                throw;
            logger.LogWarning(e, "leader facts phase failed: {Message}", e.Message);
            errors.Add(e);
        }

        ThrowIfCancellationOrResult(facts, ct);
        if (facts is { IsSuccess: true } availableFacts)
        {
            await RunPhaseAsync(
                "membership",
                ct => phases.Membership(availableFacts.Value, ct),
                ct, errors);
            if (structuralOpProbe?.Invoke() is { } consumedType
                && budget?.TryConsume(consumedType) == true)
                logger.LogInformation(
                    "leader membership structural op consumed reconcile budget for {Type}", consumedType);
            ThrowIfCancellation(ct);
            await RunPhaseAsync("supervisor", phases.Supervisor, ct, errors, availableFacts.Value);
            ThrowIfCancellation(ct);
            await RunPhaseAsync("password", phases.Password, ct, errors, availableFacts.Value);
            ThrowIfCancellation(ct);
        }
        else if (facts is { Error: { } factsError })
        {
            logger.LogWarning(
                "leader facts phase failed: {Message} — membership/supervisor skipped", factsError.Message);
            errors.Add(factsError);
        }

        await RunPhaseAsync("api-tls", phases.ApiTls, ct, errors);
        ThrowIfCancellation(ct);
        await RunPhaseAsync("services", phases.Services, ct, errors);
        ThrowIfCancellation(ct);
        await RunPhaseAsync("workers", phases.Workers, ct, errors);
        ThrowIfCancellation(ct);
        if (phases.CertRotation is { } rotation)
        {
            await RunPhaseAsync("cert-rotation", rotation, ct, errors);
            ThrowIfCancellation(ct);
        }
        await RunPhaseAsync("coordination", phases.Coordination, ct, errors);
        ThrowIfCancellation(ct);

        return errors.Count == 0
            ? Result.Success()
            : Result.Failed(new AggregateException(errors));
    }

    private async Task RunPhaseAsync(
        string phase,
        Func<CancellationToken, Task<Result>> action,
        CancellationToken ct,
        List<Exception> errors)
    {
        ThrowIfCancellation(ct);
        try
        {
            var result = await action(ct);
            if (result.IsSuccess)
                return;
            if (result.Error is OperationCanceledException canceled)
                throw canceled;

            logger.LogWarning(
                "leader phase {Phase} failed: {Message}", phase, result.Error?.Message);
            errors.Add(result.Error!);
        }
        catch (Exception e)
        {
            if (e is OperationCanceledException)
                throw;
            logger.LogWarning(e, "leader phase {Phase} failed: {Message}", phase, e.Message);
            errors.Add(e);
        }
    }

    private async Task RunPhaseAsync(
        string phase,
        Func<LeaderFacts, CancellationToken, Task<Result>> action,
        CancellationToken ct,
        List<Exception> errors,
        LeaderFacts facts)
    {
        ThrowIfCancellation(ct);
        try
        {
            var result = await action(facts, ct);
            if (result.IsSuccess)
                return;
            if (result.Error is OperationCanceledException canceled)
                throw canceled;

            logger.LogWarning(
                "leader phase {Phase} failed: {Message}", phase, result.Error?.Message);
            errors.Add(result.Error!);
        }
        catch (Exception e)
        {
            if (e is OperationCanceledException)
                throw;
            logger.LogWarning(e, "leader phase {Phase} failed: {Message}", phase, e.Message);
            errors.Add(e);
        }
    }

    private static void ThrowIfCancellation(CancellationToken ct)
    {
        if (ct.IsCancellationRequested)
            throw new OperationCanceledException(ct);
    }

    private static void ThrowIfCancellationOrResult(Result<LeaderFacts>? result, CancellationToken ct)
    {
        if (result is { Error: OperationCanceledException canceled })
            throw canceled;
        ThrowIfCancellation(ct);
    }
}
