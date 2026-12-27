using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.Shared.Etcd.Client;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.Core.Services;

/// <summary>Успех лидерского тика f-api-tls (arch/etcdnode/processes/f-api-tls.md).</summary>
public sealed record ApiTlsTickResult(bool ServerCertReissued, int ClientCertsWritten);

/// <summary>Лидерский процесс f-api-tls: сверяет серверный серт API и
/// клиентские серты деклараций `api-client=true`; валидные не переписывает,
/// битые/неполные заменяет. Любая отказная ветка — Result.Failed, не
/// исключение; OperationCanceledException остаётся сигналом отмены.</summary>
public sealed class ApiTlsProcess(
    IEtcdGateway etcd,
    string[] endpoints,
    Func<ServiceCatalog> services,
    TimeProvider time,
    ILogger<ApiTlsProcess> logger)
{
    public async Task<Result<ApiTlsTickResult>> TickAsync(CancellationToken ct)
    {
        var serverMaterial = await ReadServerMaterialAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (!serverMaterial.IsSuccess)
        {
            logger.LogWarning("API TLS issue impossible: {Message}", serverMaterial.Error?.Message);
            return Result<ApiTlsTickResult>.Failed(serverMaterial.Error!);
        }

        if (serverMaterial.Value is not { } material)
        {
            var noServerKey = new ApplicationException("server API TLS key is missing");
            logger.LogWarning("API TLS issue impossible: {Message}", noServerKey.Message);
            return Result<ApiTlsTickResult>.Failed(noServerKey);
        }

        if (string.IsNullOrWhiteSpace(material.ClientCaPem)
            || string.IsNullOrWhiteSpace(material.ClientCaKeyPem))
        {
            var noCa = new ApplicationException("client_ca_pem/client_ca_key_pem are not set");
            logger.LogWarning("API TLS issue impossible: {Message}", noCa.Message);
            return Result<ApiTlsTickResult>.Failed(noCa);
        }

        X509Certificate2 ca;
        try
        {
            ca = X509Certificate2.CreateFromPem(material.ClientCaPem, material.ClientCaKeyPem);
        }
        catch (Exception e)
        {
            logger.LogWarning("API TLS issue impossible: {Message}", e.Message);
            return Result<ApiTlsTickResult>.Failed(e);
        }

        using (ca)
        {
            var serverResult = await ProcessServerAsync(ca, material, ct);
            if (!serverResult.IsSuccess)
                return serverResult;

            var clients = await ProcessClientsAsync(ca, material.ClientCaKeyPem!, ct);
            if (!clients.IsSuccess)
                return Result<ApiTlsTickResult>.Failed(clients.Error!);

            return Result<ApiTlsTickResult>.Success(
                new ApiTlsTickResult(serverResult.Value!.ServerCertReissued, clients.Value));
        }
    }

    /// <summary>Выпуск или проверка серверного серта managed-узла
    /// /workers/api_tls/servers/etcdnode/&lt;name&gt; (процесс L,
    /// arch/etcdnode/processes/l-etcdnode-server-cert.md §2): ABSENT и
    /// REISSUE_PENDING перевыпускаются, VALID возвращается без записи,
    /// ISSUE_FAILED возвращает Result.Failed, не меняя существующий ключ.
    /// Отмена (потеря лидерства) пробрасывается OperationCanceledException.</summary>
    public async Task<Result<ApiTlsClientMaterial>> IssueNodeServerCertAsync(
        string nodeName, CancellationToken ct)
    {
        var serverMaterial = await ReadServerMaterialAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (!serverMaterial.IsSuccess)
            return NodeCertIssueFailed(serverMaterial.Error!);
        if (serverMaterial.Value is not { } material)
            return NodeCertIssueFailed(new ApplicationException("server API TLS key is missing"));
        if (string.IsNullOrWhiteSpace(material.ClientCaPem)
            || string.IsNullOrWhiteSpace(material.ClientCaKeyPem))
            return NodeCertIssueFailed(
                new ApplicationException("client_ca_pem/client_ca_key_pem are not set"));

        X509Certificate2 ca;
        try
        {
            ca = X509Certificate2.CreateFromPem(material.ClientCaPem, material.ClientCaKeyPem);
        }
        catch (Exception e)
        {
            return NodeCertIssueFailed(e);
        }

        using (ca)
        {
            var nodeKey = EtcdDomainKeys.NodeServerCertKey(nodeName);
            var existing = await ReadAsync(nodeKey, ct);
            ct.ThrowIfCancellationRequested();
            if (!existing.IsSuccess)
                return NodeCertIssueFailed(existing.Error!);

            var now = time.GetUtcNow();
            // Битый JSON/PEM или невалидный серт — REISSUE_PENDING, не отказ чтения.
            if (existing.Value is { } current
                && IsValidNodeServerCert(current, ca, nodeName, now))
                return Result<ApiTlsClientMaterial>.Success(current);

            string certPem;
            string keyPem;
            try
            {
                (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
                    new ApiTlsCaMaterial(material.ClientCaPem!, material.ClientCaKeyPem!),
                    nodeName,
                    [nodeName, "localhost", "host.docker.internal"],
                    [System.Net.IPAddress.Parse("127.0.0.1")],
                    now);
            }
            catch (Exception e)
            {
                return NodeCertIssueFailed(e);
            }

            var issued = new ApiTlsClientMaterial(
                certPem, keyPem, now.ToUnixTimeSeconds(), "etcdnode");
            var put = await PutAsync(nodeKey, ApiTlsJson.SerializeClient(issued), ct);
            ct.ThrowIfCancellationRequested();
            if (!put.IsSuccess)
                return NodeCertIssueFailed(put.Error!);

            return Result<ApiTlsClientMaterial>.Success(issued);
        }
    }

    private Result<ApiTlsClientMaterial> NodeCertIssueFailed(Exception error)
    {
        // Лог без значений секретов: только причина отказа выпуска.
        logger.LogWarning("выпуск серта узла невозможен: {Reason}", error.Message);
        return Result<ApiTlsClientMaterial>.Failed(error);
    }

    /// <summary>Выпуск временного серверного серта managed-узла для env
    /// (arch/etcdnode/00-etcd-contract.md §1): CN &lt;name&gt;, EKU serverAuth,
    /// SAN только &lt;name&gt;, срок 5 минут, подпись общим корневым CA из
    /// /workers/api_tls/etcdnode. Без записи в etcd; материал предназначен
    /// исключительно для POST /api/etcd/password.</summary>
    public async Task<Result<(string CertPem, string KeyPem)>> IssueTempNodeServerCertAsync(
        string nodeName, CancellationToken ct)
    {
        var serverMaterial = await ReadServerMaterialAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (!serverMaterial.IsSuccess)
            return TempCertIssueFailed(serverMaterial.Error!);
        if (serverMaterial.Value is not { } material)
            return TempCertIssueFailed(new ApplicationException("server API TLS key is missing"));
        if (string.IsNullOrWhiteSpace(material.ClientCaPem)
            || string.IsNullOrWhiteSpace(material.ClientCaKeyPem))
            return TempCertIssueFailed(
                new ApplicationException("client_ca_pem/client_ca_key_pem are not set"));

        try
        {
            return Result<(string CertPem, string KeyPem)>.Success(
                IssueTempServerCert(material.ClientCaPem!, material.ClientCaKeyPem!, nodeName,
                    time.GetUtcNow()));
        }
        catch (Exception e)
        {
            return TempCertIssueFailed(e);
        }
    }

    private Result<(string CertPem, string KeyPem)> TempCertIssueFailed(Exception error)
    {
        // Лог без значений секретов: только причина отказа выпуска.
        logger.LogWarning("выпуск серта узла невозможен: {Reason}", error.Message);
        return Result<(string CertPem, string KeyPem)>.Failed(error);
    }

    private static (string CertPem, string KeyPem) IssueTempServerCert(
        string caPem, string caKeyPem, string nodeName, DateTimeOffset now)
    {
        using var issuer = X509Certificate2.CreateFromPem(caPem, caKeyPem);
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            $"CN={nodeName}", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(
            new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(
                X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        request.CertificateExtensions.Add(
            new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], true));
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(nodeName);
        request.CertificateExtensions.Add(san.Build());
        // Время действия ровно 5 минут (решение пользователя по временному серту).
        using var cert = request.Create(
            issuer, now, now.AddMinutes(5), Guid.NewGuid().ToByteArray());
        return (NormalizePem(cert.ExportCertificatePem()),
            NormalizePem(rsa.ExportPkcs8PrivateKeyPem()));
    }

    private static string NormalizePem(string pem)
        => pem.ReplaceLineEndings("\n").TrimEnd() + "\n";

    private static bool IsValidNodeServerCert(
        ApiTlsClientMaterial material, X509Certificate2 ca, string nodeName, DateTimeOffset now)
    {
        try
        {
            using var cert = X509Certificate2.CreateFromPem(material.CertPem, material.KeyPem);
            // ApiTlsValidator.IsServer не проверяет CN: без точного сравнения серт
            // одного managed-узла был бы VALID для другого.
            return cert.NotAfter > now
                   && HasExactCommonName(cert, nodeName)
                   && ApiTlsValidator.IsServer(
                       cert, ca,
                       [nodeName, "localhost", "host.docker.internal"],
                       [System.Net.IPAddress.Parse("127.0.0.1")],
                       now);
        }
        catch (Exception)
        {
            // Битый PEM/ключ — состояние REISSUE_PENDING.
            return false;
        }
    }

    private static bool HasExactCommonName(X509Certificate2 cert, string nodeName)
        => string.Equals(cert.Subject, $"CN={nodeName}", StringComparison.Ordinal);

    private async Task<Result<ApiTlsServerMaterial?>> ReadServerMaterialAsync(CancellationToken ct)
    {
        foreach (var endpoint in endpoints)
        {
            var read = await etcd.GetAsync(endpoint, EtcdDomainKeys.CertKey, ct);
            if (!read.IsSuccess)
                return Result<ApiTlsServerMaterial?>.Failed(read.Error!);
            if (read.Value is null)
                return Result<ApiTlsServerMaterial?>.Success(null);

            ct.ThrowIfCancellationRequested();
            var parsed = ApiTlsJson.ParseServer(read.Value.Value);
            return parsed is null
                ? Result<ApiTlsServerMaterial?>.Failed(
                    new ApplicationException("server API TLS JSON is broken"))
                : Result<ApiTlsServerMaterial?>.Success(parsed);
        }

        return Result<ApiTlsServerMaterial?>.Failed(
            new ApplicationException("etcd endpoints are not set"));
    }

    private async Task<Result<ApiTlsTickResult>> ProcessServerAsync(
        X509Certificate2 ca, ApiTlsServerMaterial material, CancellationToken ct)
    {
        var (valid, reason) = await ValidateServerAsync(ca, material, ct);
        ct.ThrowIfCancellationRequested();
        if (valid)
            return Result<ApiTlsTickResult>.Success(new ApiTlsTickResult(false, 0));

        logger.LogWarning(
            "API server certificate is invalid ({Reason}) — will be reissued", reason);

        var updated = await ReissueServerAsync(ca, material, ct);
        return updated.IsSuccess
            ? Result<ApiTlsTickResult>.Success(new ApiTlsTickResult(true, 0))
            : Result<ApiTlsTickResult>.Failed(updated.Error!);
    }

    private async Task<Result<ApiTlsServerMaterial>> ReissueServerAsync(
        X509Certificate2 ca, ApiTlsServerMaterial material, CancellationToken ct)
    {
        var dns = await CanonicalDns(ct);
        ct.ThrowIfCancellationRequested();
        if (!dns.IsSuccess)
            return Result<ApiTlsServerMaterial>.Failed(dns.Error!);

        var ip = new[] { System.Net.IPAddress.Parse("127.0.0.1") };
        var (certPem, keyPem) = ApiTlsCertificateFactory.IssueServer(
            new ApiTlsCaMaterial(material.ClientCaPem!, material.ClientCaKeyPem!), dns.Value, ip,
            time.GetUtcNow());

        var updated = material with
        {
            CertPem = certPem,
            KeyPem = keyPem,
            UpdatedUnix = time.GetUtcNow().ToUnixTimeSeconds(),
            UpdatedBy = "etcdnode",
        };
        var put = await PutAsync(EtcdDomainKeys.CertKey, ApiTlsJson.SerializeServer(updated), ct);
        ct.ThrowIfCancellationRequested();
        if (!put.IsSuccess)
            return Result<ApiTlsServerMaterial>.Failed(put.Error!);
        logger.LogWarning("API server certificate reissued — node restart required");
        return Result<ApiTlsServerMaterial>.Success(updated);
    }

    private async Task<(bool Valid, string Reason)> ValidateServerAsync(
        X509Certificate2 ca, ApiTlsServerMaterial material, CancellationToken ct)
    {
        try
        {
            using var cert = X509Certificate2.CreateFromPem(material.CertPem, material.KeyPem);
            var dns = await CanonicalDns(ct);
            ct.ThrowIfCancellationRequested();
            if (!dns.IsSuccess)
                return (false, dns.Error!.Message);
            var ip = new[] { System.Net.IPAddress.Parse("127.0.0.1") };
            var valid = ApiTlsValidator.IsServer(cert, ca, dns.Value, ip, time.GetUtcNow());
            return (valid, valid ? "" : "expired, EKU, chain or SAN");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return (false, e.Message);
        }
    }

    private async Task<Result<int>> ProcessClientsAsync(X509Certificate2 ca, string caKeyPem, CancellationToken ct)
    {
        var written = 0;
        var failed = false;
        Exception? failure = null;

        async Task<Result<bool>> ProcessOneClientAsync(string name, CancellationToken ct)
        {
            var clientKey = $"/workers/api_tls/clients/{name}";
            var read = await ReadAsync(clientKey, ct);
            ct.ThrowIfCancellationRequested();
            if (!read.IsSuccess)
            {
                logger.LogWarning(
                    "service={Name} operation=client-read reason={Message}",
                    name, read.Error!.Message);
                return Result<bool>.Failed(read.Error!);
            }

            var material = read.Value;
            var needsIssue = true;
            if (material is not null)
            {
                try
                {
                    using var cert = X509Certificate2.CreateFromPem(material.CertPem, material.KeyPem);
                    needsIssue = !ApiTlsValidator.IsClient(cert, ca, time.GetUtcNow());
                }
                catch (Exception)
                {
                    needsIssue = true;
                }
            }

            if (!needsIssue)
                return Result<bool>.Success(false);

            var (certPem, keyPem) = ApiTlsCertificateFactory.IssueClient(
                new ApiTlsCaMaterial(ca.ExportCertificatePem(), caKeyPem),
                name,
                time.GetUtcNow());
            var put = await PutAsync(clientKey, ApiTlsJson.SerializeClient(
                new ApiTlsClientMaterial(
                    certPem, keyPem, time.GetUtcNow().ToUnixTimeSeconds(), "etcdnode")), ct);
            ct.ThrowIfCancellationRequested();
            if (!put.IsSuccess)
            {
                logger.LogWarning(
                    "service={Name} operation=client-write reason={Message}",
                    name, put.Error!.Message);
                return Result<bool>.Failed(put.Error!);
            }

            return Result<bool>.Success(true);
        }

        foreach (var service in services().Services.Where(s => s.ApiClient))
        {
            var one = await ProcessOneClientAsync(service.Name, ct);
            if (!one.IsSuccess)
            {
                failed = true;
                failure = one.Error!;
                continue;
            }

            if (one.Value)
                written++;
        }

        // Безусловный клиентский серт s3worker вне деклараций /settings/services/** (f-api-tls.md §4).
        var s3worker = await ProcessOneClientAsync("s3worker", ct);
        if (!s3worker.IsSuccess)
        {
            failed = true;
            failure = s3worker.Error!;
        }
        else if (s3worker.Value)
        {
            written++;
        }

        return failed
            ? Result<int>.Failed(failure!)
            : Result<int>.Success(written);
    }

    private async Task<Result<ApiTlsClientMaterial?>> ReadAsync(string key, CancellationToken ct)
    {
        foreach (var endpoint in endpoints)
        {
            var read = await etcd.GetAsync(endpoint, key, ct);
            if (!read.IsSuccess)
                return Result<ApiTlsClientMaterial?>.Failed(read.Error!);
            if (read.Value is null)
                return Result<ApiTlsClientMaterial?>.Success(null);
            ct.ThrowIfCancellationRequested();
            var parsed = ApiTlsJson.ParseClient(read.Value.Value);
            // Битый PEM/JSON — состояние для перевыпуска, а не отказ чтения ключа.
            return Result<ApiTlsClientMaterial?>.Success(parsed);
        }

        return Result<ApiTlsClientMaterial?>.Failed(
            new ApplicationException("etcd endpoints are not set"));
    }

    private async Task<Result> PutAsync(string key, string value, CancellationToken ct)
    {
        foreach (var endpoint in endpoints)
        {
            var put = await etcd.PutAsync(endpoint, key, value, null, ct);
            ct.ThrowIfCancellationRequested();
            if (put.IsSuccess)
                return Result.Success();
            return Result.Failed(put.Error!);
        }

        return Result.Failed(new ApplicationException("etcd endpoints are not set"));
    }

    /// <summary>Канонический SAN общего серта (arch/etcdnode/00-etcd-contract.md §1):
    /// ядро и DNS внешних/стендовых членов member list, без имён из реестра
    /// /etcd/nodes/used/ (managed). Отказ чтения used — Result.Failed без перевыпуска.</summary>
    private async Task<Result<string[]>> CanonicalDns(CancellationToken ct)
    {
        var members = await MemberListFailoverAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (!members.IsSuccess)
            return Result<string[]>.Failed(members.Error!);

        var used = await UsedNamesFailoverAsync(ct);
        ct.ThrowIfCancellationRequested();
        if (!used.IsSuccess)
            return Result<string[]>.Failed(used.Error!);

        var managedNames = used.Value
            .Select(u => u.Name)
            .ToHashSet(StringComparer.Ordinal);
        var names = new List<string>
        {
            "etcdnode", "etcd-seed", "localhost", "host.docker.internal",
        };
        names.AddRange(members.Value
            .Where(m => !string.IsNullOrWhiteSpace(m.Name) && !managedNames.Contains(m.Name!))
            .Select(m => m.Name!));
        return Result<string[]>.Success([.. names.Distinct(StringComparer.Ordinal)]);
    }

    private async Task<Result<IReadOnlyList<EtcdNodesParser.UsedName>>> UsedNamesFailoverAsync(
        CancellationToken ct)
    {
        Result<IReadOnlyList<Kv>>? last = null;
        foreach (var endpoint in endpoints)
        {
            var range = await etcd.RangeAsync(endpoint, EtcdDomainKeys.UsedNamesPrefix, ct);
            ct.ThrowIfCancellationRequested();
            if (range.IsSuccess)
                return Result<IReadOnlyList<EtcdNodesParser.UsedName>>.Success(
                    EtcdNodesParser.ParseUsed(range.Value));
            last = range;
        }

        return last?.Error is { } error
            ? Result<IReadOnlyList<EtcdNodesParser.UsedName>>.Failed(error)
            : Result<IReadOnlyList<EtcdNodesParser.UsedName>>.Failed(
                new ApplicationException("etcd endpoints are not set"));
    }

    private async Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(CancellationToken ct)
    {
        Result<IReadOnlyList<EtcdMember>>? last = null;
        foreach (var endpoint in endpoints)
        {
            var members = await etcd.MemberListAsync(endpoint, ct);
            if (members.IsSuccess)
                return members;
            last = members;
        }

        return last?.Error is { } error
            ? Result<IReadOnlyList<EtcdMember>>.Failed(error)
            : Result<IReadOnlyList<EtcdMember>>.Failed(
                new ApplicationException("etcd endpoints are not set"));
    }

    private async Task<Result<IReadOnlyList<EtcdMember>>> MemberListFailoverAsync(CancellationToken ct)
        => await MemberListAsync(ct);
}
