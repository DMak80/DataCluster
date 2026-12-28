using System.Text.Encodings.Web;
using System.Text.Json;
using DataCluster.Shared.Core;

namespace DataCluster.S3Worker.Core;

// Пер-кластерное репликационное PKI поверх канала 3
// (arch/s3worker/04-security.md §2, arch/s3-clusters/02-keys.md §1–§2, 06-secrets.md §2).
// CA (pki/ca), оркестратор (pki/orchestrator) и инстансы (nodes/<I>/pki) выпускаются
// лениво, put-if-absent; материал переживает provision и пересоздание контейнера.
// Диагностика не содержит PEM, подписей и закрытых ключей.
public sealed class PkiStore
{
    private const string OrchestratorName = "orchestrator";

    // Канонические значения ключей (arch/s3-clusters/02-keys.md §2):
    // экранирование кавычек как \" и без \u002B в PEM.
    private static readonly JsonSerializerOptions CanonicalJson = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly SettingsRepository _repository;
    private readonly TimeProvider _time;

    public PkiStore(SettingsRepository repository, TimeProvider? time = null)
    {
        _repository = repository ?? throw new ArgumentNullException(nameof(repository));
        _time = time ?? TimeProvider.System;
    }

    // Оба ключа есть и проходят проверку целостности → Existing CA;
    // оркестратор без CA → отказ (перевыпуск разорвал бы trust-домен);
    // CA без оркестратора → выпуск оркестратора существующим CA;
    // обоих нет → одна батч-запись CA + оркестратор с послезаписной сверкой.
    public async ValueTask<Result<ClusterCaMaterial>> EnsureClusterPkiAsync(
        string cluster, CancellationToken ct)
    {
        if (!DomainValidation.IsValidName(cluster))
            return Failed<ClusterCaMaterial>("invalid cluster name");

        var (caKey, orchKey) = Keys(cluster);
        var read = await _repository.ReadRawAsync([caKey, orchKey], ct);
        if (!read.IsSuccess)
            return Result<ClusterCaMaterial>.Failed(read.Error!);

        read.Value.TryGetValue(caKey, out var caItem);
        read.Value.TryGetValue(orchKey, out var orchItem);
        var now = _time.GetUtcNow();

        if (caItem is not null && orchItem is not null)
        {
            var existingCa = ParseCaValue(caItem.ValueB64, cluster);
            if (!existingCa.IsSuccess)
                return Result<ClusterCaMaterial>.Failed(existingCa.Error!);
            var checkOrch = ParseIssuedValue(orchItem.ValueB64, OrchestratorName, existingCa.Value, now);
            return checkOrch.IsSuccess
                ? Result<ClusterCaMaterial>.Success(existingCa.Value)
                : Result<ClusterCaMaterial>.Failed(checkOrch.Error!);
        }

        if (orchItem is not null)
            return Failed<ClusterCaMaterial>("pki/ca is missing for existing pki/orchestrator");

        ClusterCaMaterial caToUse;
        bool createCa;
        if (caItem is null)
        {
            createCa = true;
            var (caJson, caPrivatePem) = OwnS3PeerPki.CreateCa(cluster);
            var trust = OwnS3PeerPki.PeerTrustAnchor.FromJson(caJson);
            caToUse = new ClusterCaMaterial(cluster, trust.PublicKeyPem, caPrivatePem);
        }
        else
        {
            createCa = false;
            var parsedCa = ParseCaValue(caItem.ValueB64, cluster);
            if (!parsedCa.IsSuccess)
                return Result<ClusterCaMaterial>.Failed(parsedCa.Error!);
            caToUse = parsedCa.Value;
        }

        var trustAnchor = new OwnS3PeerPki.PeerTrustAnchor(caToUse.Name, caToUse.PublicKeyPem);
        var (cert, privatePem) = OwnS3PeerPki.IssueServer(
            OrchestratorName, trustAnchor, caToUse.CaPrivateKeyPem, now);
        var orchValue = IssuedValue(cert.ToJson(), privatePem);

        var items = createCa
            ? new (string Key, string Value)[]
            {
                (caKey, CaValue(caToUse.Name, caToUse.PublicKeyPem, caToUse.CaPrivateKeyPem)),
                (orchKey, orchValue),
            }
            : [(orchKey, orchValue)];

        var written = await _repository.WriteBatchAsync(items, ct);
        if (!written.IsSuccess)
            return Result<ClusterCaMaterial>.Failed(written.Error!);

        // Послезаписная сверка: проигрыш гонки → re-read, первый записавший — истина.
        var after = await _repository.ReadRawAsync([caKey, orchKey], ct);
        if (!after.IsSuccess)
            return Result<ClusterCaMaterial>.Failed(after.Error!);
        if (!after.Value.TryGetValue(caKey, out var afterCa)
            || !after.Value.TryGetValue(orchKey, out var afterOrch))
            return Failed<ClusterCaMaterial>("cluster pki write did not persist; retry next tick");

        var winnerCa = ParseCaValue(afterCa.ValueB64, cluster);
        if (!winnerCa.IsSuccess)
            return Result<ClusterCaMaterial>.Failed(winnerCa.Error!);
        var winnerOrch = ParseIssuedValue(afterOrch.ValueB64, OrchestratorName, winnerCa.Value, _time.GetUtcNow());
        return winnerOrch.IsSuccess
            ? Result<ClusterCaMaterial>.Success(winnerCa.Value)
            : Result<ClusterCaMaterial>.Failed(winnerOrch.Error!);
    }

    // Ленивый put-if-absent по nodes/<I>/pki; имя инстанса = <I>, бессрочный сертификат.
    public async ValueTask<Result<ClusterIssuedPki>> EnsureNodePkiAsync(
        string cluster, string instance, ClusterCaMaterial ca, CancellationToken ct)
    {
        if (!DomainValidation.IsValidName(cluster) || !DomainValidation.IsValidName(instance)
            || string.Equals(instance, OrchestratorName, StringComparison.Ordinal))
            return Failed<ClusterIssuedPki>("invalid or reserved pki instance name");
        if (!string.Equals(ca.Name, cluster, StringComparison.Ordinal)
            || !OwnS3PeerPki.KeyPairsMatch(ca.PublicKeyPem, ca.CaPrivateKeyPem))
            return Failed<ClusterIssuedPki>("pki/ca material is invalid");

        var key = NodeKey(cluster, instance);
        var read = await _repository.ReadModRevisionAsync(key, ct);
        if (!read.IsSuccess)
            return Result<ClusterIssuedPki>.Failed(read.Error!);
        if (read.Value is not null)
            return ParseIssuedValue(read.Value.ValueB64, instance, ca, _time.GetUtcNow());

        var trust = new OwnS3PeerPki.PeerTrustAnchor(ca.Name, ca.PublicKeyPem);
        var (cert, privatePem) = OwnS3PeerPki.IssueServer(instance, trust, ca.CaPrivateKeyPem, _time.GetUtcNow());
        var written = await _repository.WriteBatchAsync([(key, IssuedValue(cert.ToJson(), privatePem))], ct);
        if (!written.IsSuccess)
            return Result<ClusterIssuedPki>.Failed(written.Error!);

        // Послезаписная сверка: проигрыш гонки → re-read, первый записавший — истина.
        var after = await _repository.ReadModRevisionAsync(key, ct);
        if (!after.IsSuccess)
            return Result<ClusterIssuedPki>.Failed(after.Error!);
        if (after.Value is null)
            return Failed<ClusterIssuedPki>("node pki write did not persist; retry next tick");

        return ParseIssuedValue(after.Value.ValueB64, instance, ca, _time.GetUtcNow());
    }

    public async ValueTask<Result<ClusterCaMaterial?>> TryReadCaAsync(string cluster, CancellationToken ct)
    {
        if (!DomainValidation.IsValidName(cluster))
            return Result<ClusterCaMaterial?>.Failed(new ApplicationException("invalid cluster name"));

        var (caKey, _) = Keys(cluster);
        var read = await _repository.ReadModRevisionAsync(caKey, ct);
        if (!read.IsSuccess)
            return Result<ClusterCaMaterial?>.Failed(read.Error!);
        if (read.Value is null)
            return Result<ClusterCaMaterial?>.Success(null);

        var parsed = ParseCaValue(read.Value.ValueB64, cluster);
        return parsed.IsSuccess
            ? Result<ClusterCaMaterial?>.Success(parsed.Value)
            : Result<ClusterCaMaterial?>.Failed(parsed.Error!);
    }

    public async ValueTask<Result<ClusterIssuedPki?>> TryReadNodePkiAsync(
        string cluster, string instance, CancellationToken ct)
    {
        if (!DomainValidation.IsValidName(cluster) || !DomainValidation.IsValidName(instance))
            return Result<ClusterIssuedPki?>.Failed(new ApplicationException("invalid pki name"));

        return await TryReadIssuedAsync(cluster, NodeKey(cluster, instance), instance, ct);
    }

    public async ValueTask<Result<ClusterIssuedPki?>> TryReadOrchestratorPkiAsync(
        string cluster, CancellationToken ct)
    {
        if (!DomainValidation.IsValidName(cluster))
            return Result<ClusterIssuedPki?>.Failed(new ApplicationException("invalid cluster name"));

        var (_, orchKey) = Keys(cluster);
        return await TryReadIssuedAsync(cluster, orchKey, OrchestratorName, ct);
    }

    private async ValueTask<Result<ClusterIssuedPki?>> TryReadIssuedAsync(
        string cluster, string issuedKey, string expectedName, CancellationToken ct)
    {
        var (caKey, _) = Keys(cluster);
        var read = await _repository.ReadRawAsync([caKey, issuedKey], ct);
        if (!read.IsSuccess)
            return Result<ClusterIssuedPki?>.Failed(read.Error!);
        if (!read.Value.TryGetValue(issuedKey, out var issuedItem))
            return Result<ClusterIssuedPki?>.Success(null);
        if (!read.Value.TryGetValue(caKey, out var caItem))
            return Result<ClusterIssuedPki?>.Failed(new ApplicationException("pki/ca is missing"));

        var ca = ParseCaValue(caItem.ValueB64, cluster);
        if (!ca.IsSuccess)
            return Result<ClusterIssuedPki?>.Failed(ca.Error!);
        var parsed = ParseIssuedValue(issuedItem.ValueB64, expectedName, ca.Value, _time.GetUtcNow());
        return parsed.IsSuccess
            ? Result<ClusterIssuedPki?>.Success(parsed.Value)
            : Result<ClusterIssuedPki?>.Failed(parsed.Error!);
    }

    // Разбор и проверка целостности: CA-ключ ↔ публичный, подпись ↔ trust-anchor,
    // имя сертификата, бессрочность и соответствие приватного ключа сертификату.
    private static Result<ClusterCaMaterial> ParseCaValue(string valueB64, string cluster)
    {
        var json = DecodeValue(valueB64);
        if (json is null)
            return Failed<ClusterCaMaterial>("pki/ca value_b64 is invalid");
        var parsed = DomainValidation.TryParseCa(json);
        if (!parsed.IsSuccess)
            return Failed<ClusterCaMaterial>("pki/ca is invalid");
        var ca = parsed.Value;
        if (!string.Equals(ca.Name, cluster, StringComparison.Ordinal))
            return Failed<ClusterCaMaterial>("pki/ca name does not match cluster");
        return Result<ClusterCaMaterial>.Success(ca);
    }

    private static Result<ClusterIssuedPki> ParseIssuedValue(
        string valueB64, string expectedName, ClusterCaMaterial ca, DateTimeOffset now)
    {
        var json = DecodeValue(valueB64);
        if (json is null)
            return Failed<ClusterIssuedPki>("issued pki value_b64 is invalid");
        var parsed = DomainValidation.TryParseIssuedPki(json);
        if (!parsed.IsSuccess)
            return Failed<ClusterIssuedPki>("issued pki is invalid");
        var issued = parsed.Value;

        OwnS3PeerPki.PeerCertificate cert;
        try
        {
            cert = OwnS3PeerPki.PeerCertificate.FromJson(issued.CertificateJson);
        }
        catch (Exception)
        {
            return Failed<ClusterIssuedPki>("issued pki certificate JSON is invalid");
        }

        if (!string.Equals(cert.Name, expectedName, StringComparison.Ordinal))
            return Failed<ClusterIssuedPki>("issued pki certificate name does not match");
        var trust = new OwnS3PeerPki.PeerTrustAnchor(ca.Name, ca.PublicKeyPem);
        if (!OwnS3PeerPki.Verify(cert, trust, now))
            return Failed<ClusterIssuedPki>("issued pki certificate signature or trust anchor is invalid");
        if (!OwnS3PeerPki.KeyPairsMatch(cert.PublicKeyPem, issued.PrivateKeyPem))
            return Failed<ClusterIssuedPki>("issued pki private key does not match certificate");

        return Result<ClusterIssuedPki>.Success(issued);
    }

    private static string? DecodeValue(string valueB64)
    {
        try
        {
            return DomainJson.Decode(valueB64);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static string CaValue(string name, string publicKeyPem, string privateKeyPem)
        => JsonSerializer.Serialize(new
        {
            name,
            publicKeyPem,
            private_key_pem = OwnS3PeerPki.NormalizePem(privateKeyPem),
        }, CanonicalJson);

    private static string IssuedValue(string certificateJson, string privateKeyPem)
        => JsonSerializer.Serialize(new
        {
            certificate = certificateJson,
            private_key_pem = OwnS3PeerPki.NormalizePem(privateKeyPem),
        }, CanonicalJson);

    private static (string CaKey, string OrchestratorKey) Keys(string cluster)
        => ($"/s3/clusters/{cluster}/pki/ca", $"/s3/clusters/{cluster}/pki/orchestrator");

    private static string NodeKey(string cluster, string instance)
        => $"/s3/clusters/{cluster}/nodes/{instance}/pki";

    private static Result<T> Failed<T>(string message)
        => Result<T>.Failed(new ApplicationException(message));
}
