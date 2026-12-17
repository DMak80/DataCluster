namespace DataCluster.Shared.Core.CQRS;

// Хендлер команды: без GetContext/IDbContext из референса — у панели нет БД,
// роль транзакции выполняет etcd-txn клэйма.
public interface ICommandHandler<in TC, TR>
    where TC : ICommand<TR>
{
    ValueTask<Result<TR>> Handle(TC command, CancellationToken ct);
}
