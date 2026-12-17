namespace DataCluster.Shared.Etcd.Client;

// Декодированная пара KV: gateway снял base64, парсеры работают с plain-строками.
public sealed record Kv(string Key, string Value, ulong ModRevision);
