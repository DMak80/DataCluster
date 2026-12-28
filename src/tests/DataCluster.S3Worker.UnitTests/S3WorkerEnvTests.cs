using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.Shared.Core;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class S3WorkerEnvTests
{
    private static readonly (string CaPem, string CaKeyPem) Ca = TestPki.GenerateCa("s3worker-env-ca");
    private static readonly (string CertPem, string KeyPem) Client =
        TestPki.IssueCertificate(Ca.CaPem, Ca.CaKeyPem, "s3worker");

    private static Dictionary<string, string?> ValidEnv() => new(StringComparer.Ordinal)
    {
        ["S3WORKER_API__TLS__CLIENT_CERT"] = Client.CertPem,
        ["S3WORKER_API__TLS__CLIENT_KEY"] = Client.KeyPem,
        ["S3WORKER_API__TLS__CLIENT_CA_PEM"] = Ca.CaPem,
        ["S3W_ETCD_BACKUP_ACCESSKEY"] = "access-key",
        ["S3W_ETCD_BACKUP_SECRETKEY"] = "secret-key",
        ["S3WORKER_API__ETCD_NODES"] = "https://etcd-node-ea29-0000000000000001:8080;https://etcd-node-ea29-0000000000000002:8080",
    };

    private static Func<string, string?> Lookup(Dictionary<string, string?> env)
        => key => env.TryGetValue(key, out var value) ? value : null;

    [Fact]
    public void MissingClientCert_FailsFast()
    {
        var empty = S3WorkerEnv.Load(_ => null);
        empty.IsSuccess.Should().BeFalse();
        empty.Error!.Message.Should().Contain("S3WORKER_API__TLS__CLIENT_CERT");

        foreach (var name in new[]
        {
            "S3WORKER_API__TLS__CLIENT_CERT",
            "S3WORKER_API__TLS__CLIENT_KEY",
            "S3WORKER_API__TLS__CLIENT_CA_PEM",
        })
        {
            var env = ValidEnv();
            env.Remove(name);
            var result = S3WorkerEnv.Load(Lookup(env));
            result.IsSuccess.Should().BeFalse();
            result.Error!.Message.Should().Contain(
                "S3WORKER_API__TLS__CLIENT_CERT/KEY/CA_PEM is required or invalid PEM");
        }
    }

    [Fact]
    public void InvalidClientPem_FailsFast()
    {
        foreach (var (name, badValue) in new[]
        {
            ("S3WORKER_API__TLS__CLIENT_CERT",
                "-----BEGIN CERTIFICATE-----\nnot-a-valid-cert\n-----END CERTIFICATE-----\n"),
            ("S3WORKER_API__TLS__CLIENT_KEY",
                "-----BEGIN PRIVATE KEY-----\nnot-a-valid-key\n-----END PRIVATE KEY-----\n"),
            ("S3WORKER_API__TLS__CLIENT_CA_PEM",
                "-----BEGIN CERTIFICATE-----\nnot-a-valid-ca\n-----END CERTIFICATE-----\n"),
        })
        {
            var env = ValidEnv();
            env[name] = badValue;
            var result = S3WorkerEnv.Load(Lookup(env));
            result.IsSuccess.Should().BeFalse();
            result.Error!.Message.Should().Contain(
                "S3WORKER_API__TLS__CLIENT_CERT/KEY/CA_PEM is required or invalid PEM");
            result.Error!.Message.Should().NotContain(badValue.Trim());
        }
    }

    [Fact]
    public void HalfBackupPair_FailsFast()
    {
        foreach (var missing in new[]
        {
            "S3W_ETCD_BACKUP_ACCESSKEY",
            "S3W_ETCD_BACKUP_SECRETKEY",
        })
        {
            var env = ValidEnv();
            env.Remove(missing);
            var result = S3WorkerEnv.Load(Lookup(env));
            result.IsSuccess.Should().BeFalse();
            result.Error!.Message.Should().Contain("S3W_ETCD_BACKUP_* half pair is not allowed");
        }
    }

    [Fact]
    public void ValidEnv_LoadsOptionsWithDefaults()
    {
        var result = S3WorkerEnv.Load(Lookup(ValidEnv()));
        result.IsSuccess.Should().BeTrue();
        result.Value.ClientCertPem.Should().Be(Client.CertPem);
        result.Value.ClientKeyPem.Should().Be(Client.KeyPem);
        result.Value.ClientCaPem.Should().Be(Ca.CaPem);
        result.Value.EtcdNodes.Should().Equal([
            "https://etcd-node-ea29-0000000000000001:8080",
            "https://etcd-node-ea29-0000000000000002:8080"]);
        result.Value.Instance.Should().NotBeNullOrWhiteSpace();
        result.Value.AdvertiseUrl.Should().Be($"https://{result.Value.Instance}:8080");
    }

    [Fact]
    public void InvalidEtcdNodes_FailsFast()
    {
        var env = ValidEnv();
        foreach (var invalid in new[] { "", " ", "http://etcd-node-1:8080", "https://etcd-node-1:8080;bad" })
        {
            env["S3WORKER_API__ETCD_NODES"] = invalid;
            var result = S3WorkerEnv.Load(Lookup(env));
            result.IsSuccess.Should().BeFalse();
            result.Error!.Message.Should().Contain("S3WORKER_API__ETCD_NODES");
        }
    }

    [Fact]
    public void MissingEtcdNodes_FailsFast_WithoutSeedFallback()
    {
        var env = ValidEnv();
        env.Remove("S3WORKER_API__ETCD_NODES");
        var result = S3WorkerEnv.Load(Lookup(env));

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain("S3WORKER_API__ETCD_NODES");
    }
}
