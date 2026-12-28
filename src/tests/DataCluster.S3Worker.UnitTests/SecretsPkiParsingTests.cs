using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Encodings.Web;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

// Парсеры и модели секретов/PKI и валидация имени пер-инстал бакета
// (arch/s3-clusters/02-keys.md §2–§3, arch/s3worker/08-operability.md §5).
public sealed class SecretsPkiParsingTests
{
    private const string CanonicalSecrets = """
        {"root_user":"s3w-backups-root","root_password":"RootPass0123456789RootPass012345",
         "access_keys":[
           {"name":"backups","access_key":"BackupKey0123456789BackupKey0123",
            "secret_key":"BackupSec0123456789BackupSec0123","policy":"read-write"},
           {"name":"panel","access_key":"PanelKey00123456789PanelKey00123",
            "secret_key":"PanelSec00123456789PanelSec00123","policy":"read-only"}]}
        """;

    private const string CanonicalCertJson =
        """{"name":"east1","publicKeyPem":"-----BEGIN PUBLIC KEY-----…","issuedAtUnixMs":1760156800000,"expiresAtUnixMs":0,"caName":"backups","signature":"…"}""";

    private static string B64(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

    private static SettingsReadItem Item(string key, string json)
        => new(key, B64(json), 1, 1);

    private static (string PublicPem, string PrivatePem) NewP256Pem()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (ecdsa.ExportSubjectPublicKeyInfoPem().Replace("\r\n", "\n"),
            ecdsa.ExportPkcs8PrivateKeyPem().Replace("\r\n", "\n"));
    }

    [Fact]
    public void Secrets_CanonicalExampleParses()
    {
        var parsed = DomainValidation.TryParseSecrets(CanonicalSecrets).Throw().Value;
        DomainValidation.IsCanonicalSecrets(parsed).Should().BeTrue();
        parsed.RootUser.Should().Be("s3w-backups-root");
        parsed.RootPassword.Should().HaveLength(32);
        parsed.AccessKeys.Should().HaveCount(2);
        parsed.AccessKeys![0].Name.Should().Be("backups");
        parsed.AccessKeys[0].AccessKey.Should().HaveLength(32);
        parsed.AccessKeys[0].SecretKey.Should().HaveLength(32);
        parsed.AccessKeys[0].Policy.Should().Be("read-write");
        parsed.AccessKeys[1].Name.Should().Be("panel");
        parsed.AccessKeys[1].Policy.Should().Be("read-only");

        // Неизвестные поля не ломают чтение (arch/s3-clusters/02-keys.md §3).
        var withFuture = CanonicalSecrets.TrimEnd('}') + ",\"future_field\":true}";
        var tolerant = DomainValidation.TryParseSecrets(withFuture).Throw().Value;
        tolerant.RootUser.Should().Be("s3w-backups-root");
        DomainValidation.IsCanonicalSecrets(tolerant).Should().BeTrue();
    }

    [Fact]
    public void Secrets_CanonicalCheckRequiresBackupsRwAndPanelRo()
    {
        string Secrets(string rootUser, string rootPassword, string keys)
            => $$"""{"root_user":"{{rootUser}}","root_password":"{{rootPassword}}","access_keys":{{keys}}}""";

        const string backups = """{"name":"backups","access_key":"ak","secret_key":"sk","policy":"read-write"}""";
        const string panel = """{"name":"panel","access_key":"ak","secret_key":"sk","policy":"read-only"}""";
        const string backupsRo = """{"name":"backups","access_key":"ak","secret_key":"sk","policy":"read-only"}""";
        const string panelRw = """{"name":"panel","access_key":"ak","secret_key":"sk","policy":"read-write"}""";

        DomainValidation.IsCanonicalSecrets(
            DomainValidation.TryParseSecrets(Secrets("s3w-demo-root", "pw", $"[{backups},{panel}]")).Throw().Value)
            .Should().BeTrue();

        (string RootUser, string RootPassword, string Keys)[] nonCanonical =
        [
            ("", "pw", $"[{backups},{panel}]"),
            ("s3w-demo-root", "", $"[{backups},{panel}]"),
            ("s3w-demo-root", "pw", "null"),
            ("s3w-demo-root", "pw", "[]"),
            ("s3w-demo-root", "pw", $"[{backups}]"),
            ("s3w-demo-root", "pw", $"[{panel}]"),
            ("s3w-demo-root", "pw", $"[{backupsRo},{panel}]"),
            ("s3w-demo-root", "pw", $"[{backups},{panelRw}]"),
        ];
        foreach (var (rootUser, rootPassword, keys) in nonCanonical)
        {
            // Толерантный парсер остаётся прежним (arch/s3-clusters/02-keys.md §3),
            // каноничность проверяется отдельной чистой функцией.
            var parsed = DomainValidation.TryParseSecrets(Secrets(rootUser, rootPassword, keys)).Throw().Value;
            DomainValidation.IsCanonicalSecrets(parsed).Should().BeFalse(
                $"root_user='{rootUser}', keys={keys}");
        }

        DomainValidation.IsCanonicalSecrets(null).Should().BeFalse();
    }

    [Fact]
    public void Secrets_BrokenJsonIsDiagnostic()
    {
        var broken = DomainValidation.TryParseSecrets("{not-json");
        broken.IsSuccess.Should().BeFalse();
        broken.Error!.Message.Should().NotBeNullOrWhiteSpace();

        var leaked = DomainValidation.TryParseSecrets(
            """{"root_password":"SUPER_SECRET_VALUE","access_keys":[}""");
        leaked.IsSuccess.Should().BeFalse();
        leaked.Error!.Message.Should().NotContain("SUPER_SECRET_VALUE");

        var raw = new Dictionary<string, SettingsReadItem>(StringComparer.Ordinal)
        {
            ["/s3/clusters/demo/secrets"] = new("/s3/clusters/demo/secrets", "not-base64!!!", 1, 1),
            ["/s3/clusters/demo/config"] = Item("/s3/clusters/demo/config",
                """{"platform":"owns3","nodes":1,"created_unix":1760156800}"""),
        };
        var domain = SettingsRepository.BuildDomainState("demo", raw);
        domain.Secrets.Should().BeNull();
        domain.SecretsError.Should().Be("value_b64 is invalid");
        domain.Config.Should().NotBeNull();
    }

    [Fact]
    public void Ca_MixedCaseFieldsAndKeyMatchParses()
    {
        var (publicPem, privatePem) = NewP256Pem();
        var json = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["NAME"] = "demo",
            ["publicKeyPEM"] = publicPem,
            ["PRIVATE_KEY_PEM"] = privatePem,
            ["future_field"] = 7,
        });

        var material = DomainValidation.TryParseCa(json).Throw().Value;
        material.Should().Be(new ClusterCaMaterial("demo", publicPem, privatePem));

        // Нормализация CRLF в PEM.
        var crlf = JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["name"] = "demo",
            ["publicKeyPem"] = publicPem.Replace("\n", "\r\n"),
            ["private_key_pem"] = privatePem.Replace("\n", "\r\n"),
        });
        var normalized = DomainValidation.TryParseCa(crlf).Throw().Value;
        normalized.PublicKeyPem.Should().Be(publicPem);
        normalized.CaPrivateKeyPem.Should().Be(privatePem);
    }

    [Fact]
    public void Ca_KeyMismatchIsDiagnostic()
    {
        var (publicPem, _) = NewP256Pem();
        var (_, otherPrivatePem) = NewP256Pem();
        var mismatch = JsonSerializer.Serialize(new
        {
            name = "demo", publicKeyPem = publicPem, private_key_pem = otherPrivatePem,
        });
        var result = DomainValidation.TryParseCa(mismatch);
        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().NotContain("BEGIN PRIVATE KEY");
        result.Error.Message.Should().NotContain("BEGIN PUBLIC KEY");

        string[] invalid =
        [
            "{not-json",
            """{}""",
            JsonSerializer.Serialize(new { name = "demo", publicKeyPem = publicPem }),
            JsonSerializer.Serialize(new { name = "demo", private_key_pem = otherPrivatePem }),
            JsonSerializer.Serialize(new { name = "demo", publicKeyPem = "not-a-pem", private_key_pem = otherPrivatePem }),
        ];
        foreach (var json in invalid)
            DomainValidation.TryParseCa(json).IsSuccess.Should().BeFalse(json);
    }

    [Fact]
    public void IssuedPki_EscapedCertificateJsonParses()
    {
        var (_, privatePem) = NewP256Pem();
        var json = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["certificate"] = CanonicalCertJson,
            ["private_key_pem"] = privatePem,
            ["future_field"] = "ignored",
        }, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        // certificate — экранированная JSON-строка PeerCertificate (02-keys.md §2).
        json.Should().Contain("\\\"name\\\"");
        var issued = DomainValidation.TryParseIssuedPki(json).Throw().Value;
        issued.Should().Be(new ClusterIssuedPki(CanonicalCertJson, privatePem));
    }

    [Fact]
    public void IssuedPki_MissingPrivateKeyIsDiagnostic()
    {
        string[] invalid =
        [
            "{not-json",
            """{}""",
            JsonSerializer.Serialize(new { certificate = CanonicalCertJson }),
            JsonSerializer.Serialize(new { certificate = CanonicalCertJson, private_key_pem = "" }),
            JsonSerializer.Serialize(new { certificate = "", private_key_pem = "-----BEGIN PRIVATE KEY-----" }),
            // certificate как объект вместо экранированной строки — не канон.
            """{"certificate":{"name":"east1"},"private_key_pem":"-----BEGIN PRIVATE KEY-----"}""",
        ];
        foreach (var json in invalid)
        {
            var result = DomainValidation.TryParseIssuedPki(json);
            result.IsSuccess.Should().BeFalse(json);
            result.Error!.Message.Should().NotContain("BEGIN PRIVATE KEY");
        }
    }

    [Fact]
    public void Domain_PkiCaAndOrchestratorMapped()
    {
        var (publicPem, privatePem) = NewP256Pem();
        var caJson = JsonSerializer.Serialize(new
        {
            name = "demo", publicKeyPem = publicPem, private_key_pem = privatePem,
        });
        var orchestratorJson = JsonSerializer.Serialize(new
        {
            certificate = CanonicalCertJson.Replace("\"east1\"", "\"orchestrator\""),
            private_key_pem = privatePem,
        });
        var raw = new Dictionary<string, SettingsReadItem>(StringComparer.Ordinal)
        {
            ["/s3/clusters/demo/pki/ca"] = Item("/s3/clusters/demo/pki/ca", caJson),
            ["/s3/clusters/demo/pki/orchestrator"] = Item("/s3/clusters/demo/pki/orchestrator", orchestratorJson),
        };

        var domain = SettingsRepository.BuildDomainState("demo", raw);
        domain.PkiCa.Should().Be(new ClusterCaMaterial("demo", publicPem, privatePem));
        domain.PkiCaError.Should().BeNull();
        domain.PkiOrchestrator!.CertificateJson.Should().Contain("\"orchestrator\"");
        domain.PkiOrchestrator.PrivateKeyPem.Should().Be(privatePem);
        domain.PkiOrchestratorError.Should().BeNull();
        domain.UnknownKeys.Should().BeEmpty();

        raw["/s3/clusters/demo/pki/ca"] = new("/s3/clusters/demo/pki/ca", "bad-b64!", 1, 1);
        raw["/s3/clusters/demo/pki/orchestrator"] = Item("/s3/clusters/demo/pki/orchestrator", "{bad");
        var broken = SettingsRepository.BuildDomainState("demo", raw);
        broken.PkiCa.Should().BeNull();
        broken.PkiCaError.Should().Be("value_b64 is invalid");
        broken.PkiOrchestrator.Should().BeNull();
        broken.PkiOrchestratorError.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Domain_NodePkiIssuedMapped()
    {
        var (_, privatePem) = NewP256Pem();
        var rawPki = JsonSerializer.Serialize(new
        {
            certificate = CanonicalCertJson,
            private_key_pem = privatePem,
        });
        var key = "/s3/clusters/demo/nodes/east1/pki";
        var raw = new Dictionary<string, SettingsReadItem>(StringComparer.Ordinal)
        {
            [key] = Item(key, rawPki),
        };

        var domain = SettingsRepository.BuildDomainState("demo", raw);
        var node = domain.Nodes["east1"];
        node.PkiIssued.Should().Be(new ClusterIssuedPki(CanonicalCertJson, privatePem));
        node.PkiIssuedError.Should().BeNull();
        node.Pki.Should().Be(rawPki);
        node.PkiError.Should().BeNull();

        raw[key] = Item(key, "{bad");
        var brokenNode = SettingsRepository.BuildDomainState("demo", raw).Nodes["east1"];
        brokenNode.PkiIssued.Should().BeNull();
        brokenNode.PkiIssuedError.Should().NotBeNullOrWhiteSpace();
        brokenNode.Pki.Should().BeNull();
        brokenNode.PkiError.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void Bucket_Pattern3To63LowerDigitsHyphen()
    {
        string[] valid =
        [
            "abc", "etcd-backups", "a1b2c3", "1-2", new string('a', 63),
            new string('0', 30) + "-" + new string('z', 32),
        ];
        foreach (var name in valid)
            DomainValidation.IsValidBucketName(name).Should().BeTrue($"имя «{name}» допустимо");

        string?[] invalid =
        [
            null, "", "a", "ab", new string('a', 64), "Abc", "ABC", "-abc", "abc-",
            "a_b", "a.b", "a b", "abc\n", "абв", "etcd--backups-",
        ];
        foreach (var name in invalid)
            DomainValidation.IsValidBucketName(name).Should().BeFalse($"имя «{name}» недопустимо");
    }
}
