namespace DataCluster.Shared.Core;

/// <summary>Имя фиксированного etcd-слепкового bucket
/// (arch/etcdnode/02-snapshots.md): одинаково на всех установках; создаёт S3Worker на инстансах
/// etcd-backup кластера, выгружают в него агенты DataCluster.EtcdNode. НЕ конфигурируется.</summary>
public static class EtcdSnapshotBucket
{
    public const string Name = "etcd-backups";
}
