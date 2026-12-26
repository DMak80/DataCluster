using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Core;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.App.Loops;

/// <summary>Лидерский процесс I выравнивания воркеров по ветке «тип + количество»
/// (arch/etcdnode/processes/i-worker-reconcile.md §1–§5): обход типов по Ordinal,
/// не более одного действия на каждый тип за тик, нескольких типов за тик;
/// списание бюджета выполняется исключительно в StartOneAsync/StopOneAsync
/// имплементера, процесс только проверяет IsConsumed. Логи без значений секретов.</summary>
public sealed class WorkerReconcileProcess(
    IReadOnlyDictionary<string, IWorkerImplementer> implementers,
    WorkerReconcileBudget budget,
    ILogger<WorkerReconcileProcess> logger)
{
    public async Task<Result> TickAsync(CancellationToken ct)
    {
        var failed = false;
        foreach (var type in implementers.Keys.OrderBy(t => t, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            var impl = implementers[type];
            var decision = await impl.CompareDesiredWithFactAsync(ct);
            if (!decision.IsSuccess)
            {
                failed = true;
                logger.LogWarning("worker reconcile failed: type={Type}, operation={State}, reason={Message}",
                    type, "COMPARE", decision.Error?.Message);
                continue;
            }
            if (decision.Value.State is not (WorkerReconcileState.StartOne or WorkerReconcileState.StopOne))
                continue;
            if (budget.IsConsumed(type))
                continue;

            var operation = decision.Value.State;
            var action = operation == WorkerReconcileState.StartOne
                ? await impl.StartOneAsync(ct)
                : await impl.StopOneAsync(ct);
            if (!action.IsSuccess)
            {
                failed = true;
                logger.LogWarning("worker reconcile failed: type={Type}, operation={State}, reason={Message}",
                    type, operation, action.Error?.Message);
            }
        }

        return failed
            ? Result.Failed(new ApplicationException("worker reconcile failed"))
            : Result.Success();
    }
}
