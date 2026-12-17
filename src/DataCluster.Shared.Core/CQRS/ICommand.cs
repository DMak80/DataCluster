namespace DataCluster.Shared.Core.CQRS;

// Маркер команды (мутация); в панели команда одна — создание кластера (паттерн
// Puzzle docs/01.03-cqrs.md без DB-слоя).
public interface ICommand<T>;
