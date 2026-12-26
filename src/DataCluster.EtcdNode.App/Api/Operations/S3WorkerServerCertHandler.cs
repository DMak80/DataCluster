using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Core;

namespace DataCluster.EtcdNode.App.Api.Operations;

public sealed record S3WorkerServerCertResponse(
    [property: JsonPropertyName("cert_pem")] string CertPem,
    [property: JsonPropertyName("key_pem")] string KeyPem,
    [property: JsonPropertyName("ca_pem")] string CaPem,
    [property: JsonPropertyName("updated_unix")] long UpdatedUnix);

/// <summary>POST /api/s3worker/server-cert (arch/etcdnode/07-api.md §2,
/// processes/k-worker-server-cert.md §1–§3): валидация instance, выдача серта
/// своего контейнера через ядро процесса K, ответ ровно из 4 полей без
/// закрытого материала главного CA; 400 — S3WorkerValidationException, 503 —
/// любой отказ issuer.</summary>
public sealed class S3WorkerServerCertHandler(WorkerServerCertIssuer issuer)
{
    public async Task<Result<S3WorkerServerCertResponse>> HandleAsync(
        Stream body, CancellationToken ct)
    {
        JsonDocument doc;
        try
        {
            doc = await JsonDocument.ParseAsync(body, cancellationToken: ct);
        }
        catch (JsonException)
        {
            return Result<S3WorkerServerCertResponse>.Failed(
                new S3WorkerValidationException("невалидный JSON тела server-cert"));
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("instance", out var instanceProp) ||
                instanceProp.ValueKind != JsonValueKind.String ||
                instanceProp.GetString() is not { } instance ||
                string.IsNullOrWhiteSpace(instance))
            {
                return Result<S3WorkerServerCertResponse>.Failed(
                    new S3WorkerValidationException("невалидное тело server-cert"));
            }

            var issued = await issuer.IssueForWorkerAsync("s3worker", instance, ct);
            return issued.IsSuccess
                ? Result<S3WorkerServerCertResponse>.Success(new S3WorkerServerCertResponse(
                    issued.Value.CertPem, issued.Value.KeyPem,
                    issued.Value.CaPem, issued.Value.UpdatedUnix))
                : Result<S3WorkerServerCertResponse>.Failed(issued.Error!);
        }
    }
}
