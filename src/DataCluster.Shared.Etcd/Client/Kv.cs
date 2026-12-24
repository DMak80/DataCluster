namespace DataCluster.Shared.Etcd.Client;

// Декодированная пара KV: gateway снял base64, парсеры работают с plain-строками.
// Version — поле version KV etcd (нужно API-операции keys панели; значение по
// умолчанию 0 сохраняет обратную совместимость существующих конструкторов).
public sealed record Kv(string Key, string Value, ulong ModRevision, ulong Version = 0);
