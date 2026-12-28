using System.Collections.Concurrent;
using Microsoft.AspNetCore.Http;

namespace DataCluster.AdminPanel.IntegrationTests;

/// <summary>
/// Состояние фейкового backend API EtcdNode для секции /api/admin-panel/*.
/// <see cref="Routes"/>/<see cref="KeyRequests"/> потокобезопасны: панель шлёт
/// keys/members/alarms параллельно (SnapshotRefresher). Keys и статусы между
/// тиками не меняются во время запроса.
/// <see cref="WorkerRoutes"/>/<see cref="WorkerCountBodies"/> потокобезопасны и
/// фиксируют вызовы 4 маршрутов канала 1 /api/admin-panel/workers/{type}*.
/// </summary>
public sealed class FakeAdminPanelBackend
{
    public FakeAdminPanelBackend(IReadOnlyDictionary<string, string>? keys = null)
    {
        if (keys is null)
            return;
        foreach (var (key, value) in keys)
            Keys[key] = value;
    }

    public Dictionary<string, string> Keys { get; } = new(StringComparer.Ordinal);
    public string MembersJson { get; set; } = """{"members":[{"id":"2a","name":"etcd1","peer_urls":["http://etcd1:2380"],"client_urls":["http://etcd1:2379"],"is_learner":false}]}""";
    public string AlarmsJson { get; set; } = """{"alarms":[]}""";
    public string MaintenanceJson { get; set; } = """{"members":[{"id":"2a","endpoint":"http://etcd1:2379","reachable":true,"version":"3.5.21","db_size":1024,"leader":true,"raft_term":1,"errors":[]}]}""";
    public string EffectiveConfigJson { get; set; } = """{"source":"etcd","docker":{"mode":"docker"}}""";
    public int KeysStatus { get; set; } = 200;
    public int MembersStatus { get; set; } = 200;
    public int AlarmsStatus { get; set; } = 200;
    public int MaintenanceStatus { get; set; } = 200;
    public int ConfigPutStatus { get; set; } = 200;
    public string WorkersJson { get; set; } = """{"items":[]}""";
    public int WorkersStatus { get; set; } = 200;
    public string ServerCertPostJson { get; set; } = """{"type":"s3worker","generated":false,"items":[]}""";
    public string ServerCertGetJson { get; set; } = """{"type":"s3worker","generated":true,"items":[]}""";
    public int ServerCertStatus { get; set; } = 200;
    public int CountPutStatus { get; set; } = 200;
    public int S3WorkerStatus { get; set; } = StatusCodes.Status201Created;
    public string S3WorkerBody { get; set; } = """{"status":"accepted"}""";
    public ConcurrentBag<string> S3WorkerRoutes { get; } = new();
    public ConcurrentBag<string> S3WorkerBodies { get; } = new();
    public ConcurrentBag<string[]> KeyRequests { get; } = new();
    public ConcurrentBag<string> Routes { get; } = new();
    public ConcurrentBag<string> WorkerCountBodies { get; } = new();
    public ConcurrentBag<string> WorkerRoutes { get; } = new();
    public string? LastConfigBody { get; set; }
}
