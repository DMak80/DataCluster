namespace DataCluster.Shared.Core.Writing;

// Ошибка валидации одного поля (ProblemDetails errors).
// Перенос из AdminPanel.Etcd.Writing.
public sealed record ValidationError(string Field, string Message);
