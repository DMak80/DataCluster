using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.Shared.Core;

namespace DataCluster.EtcdNode.App.Api.Operations;

public sealed record S3WorkerWriteResponse(
    [property: JsonPropertyName("written")] int Written);
public sealed record S3WorkerReadResponse(
    [property: JsonPropertyName("items")] IReadOnlyList<S3WorkerReadItem> Items);
public sealed record S3WorkerDeleteResponse(
    [property: JsonPropertyName("deleted")] int Deleted);

/// <summary>Три операции настроек секции /api/s3worker/* (arch/etcdnode/07-api.md §2,
/// spec.md §3.3): полная валидация тела до вызова store, 400 —
/// S3WorkerValidationException, 503 — прочий отказ etcd.</summary>
public sealed class S3WorkerSettingsHandler(S3WorkerSettingsStore store)
{
    public async Task<Result<S3WorkerWriteResponse>> WriteAsync(Stream body, CancellationToken ct)
    {
        var parsed = await ParseBodyAsync(body, "items", ct);
        if (!parsed.IsSuccess)
            return Result<S3WorkerWriteResponse>.Failed(parsed.Error!);

        // Все элементы проверяются до вызова store: любая невалидная запись
        // отклоняет батч целиком (07-api.md §2).
        var items = new List<(string Key, string Value)>(parsed.Value.Length);
        foreach (var element in parsed.Value)
        {
            if (element.ValueKind != JsonValueKind.Object ||
                !element.TryGetProperty("key", out var keyElement) ||
                keyElement.ValueKind != JsonValueKind.String ||
                !element.TryGetProperty("value_b64", out var valueElement) ||
                valueElement.ValueKind != JsonValueKind.String)
            {
                return Result<S3WorkerWriteResponse>.Failed(
                    new S3WorkerValidationException("невалидная запись настроек"));
            }

            var key = keyElement.GetString();
            var valueB64 = valueElement.GetString();
            if (!S3WorkerSettingsKeys.IsDomainKey(key) ||
                !S3WorkerSettingsKeys.IsValidBase64(valueB64))
            {
                return Result<S3WorkerWriteResponse>.Failed(
                    new S3WorkerValidationException("ключ или base64 вне домена/формата"));
            }

            items.Add((key!, Encoding.UTF8.GetString(Convert.FromBase64String(valueB64!))));
        }

        var written = await store.WriteBatchAsync(items, ct);
        return written.IsSuccess
            ? Result<S3WorkerWriteResponse>.Success(new S3WorkerWriteResponse(written.Value))
            : Result<S3WorkerWriteResponse>.Failed(written.Error!);
    }

    public async Task<Result<S3WorkerReadResponse>> ReadAsync(Stream body, CancellationToken ct)
    {
        var parsed = await ParseBodyAsync(body, "prefixes", ct);
        if (!parsed.IsSuccess)
            return Result<S3WorkerReadResponse>.Failed(parsed.Error!);
        var prefixes = ParsePrefixes(parsed.Value, S3WorkerSettingsKeys.IsDomainPrefix);
        if (!prefixes.IsSuccess)
            return Result<S3WorkerReadResponse>.Failed(prefixes.Error!);

        var read = await store.ReadAsync(prefixes.Value, ct);
        return read.IsSuccess
            ? Result<S3WorkerReadResponse>.Success(new S3WorkerReadResponse(read.Value))
            : Result<S3WorkerReadResponse>.Failed(read.Error!);
    }

    public async Task<Result<S3WorkerDeleteResponse>> DeleteAsync(Stream body, CancellationToken ct)
    {
        var parsed = await ParseBodyAsync(body, "prefixes", ct);
        if (!parsed.IsSuccess)
            return Result<S3WorkerDeleteResponse>.Failed(parsed.Error!);
        var prefixes = ParsePrefixes(parsed.Value, S3WorkerSettingsKeys.IsDeletePrefix);
        if (!prefixes.IsSuccess)
            return Result<S3WorkerDeleteResponse>.Failed(prefixes.Error!);

        var deleted = await store.DeleteAsync(prefixes.Value, ct);
        return deleted.IsSuccess
            ? Result<S3WorkerDeleteResponse>.Success(new S3WorkerDeleteResponse(deleted.Value))
            : Result<S3WorkerDeleteResponse>.Failed(deleted.Error!);
    }

    // Разбор общего конвейера: объект с непустым массивом field; Clone() снимает
    // зависимость элементов от времени жизни JsonDocument; проверку типов
    // элементов выполняют вызывающие методы.
    private static async Task<Result<JsonElement[]>> ParseBodyAsync(
        Stream body, string field, CancellationToken ct)
    {
        JsonDocument doc;
        try
        {
            doc = await JsonDocument.ParseAsync(body, cancellationToken: ct);
        }
        catch (JsonException)
        {
            return Result<JsonElement[]>.Failed(
                new S3WorkerValidationException("невалидный JSON тела"));
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty(field, out var array) ||
                array.ValueKind != JsonValueKind.Array ||
                array.GetArrayLength() == 0)
            {
                return Result<JsonElement[]>.Failed(
                    new S3WorkerValidationException($"невалидное поле {field}"));
            }

            return Result<JsonElement[]>.Success(
                array.EnumerateArray().Select(element => element.Clone()).ToArray());
        }
    }

    private static Result<string[]> ParsePrefixes(JsonElement[] elements, Func<string?, bool> isValid)
    {
        var prefixes = new string[elements.Length];
        for (var i = 0; i < elements.Length; i++)
        {
            if (elements[i].ValueKind != JsonValueKind.String)
                return Result<string[]>.Failed(
                    new S3WorkerValidationException("невалидный префикс настроек"));
            var prefix = elements[i].GetString();
            if (!isValid(prefix))
                return Result<string[]>.Failed(
                    new S3WorkerValidationException("префикс вне домена"));
            prefixes[i] = prefix!;
        }

        return Result<string[]>.Success(prefixes);
    }
}
