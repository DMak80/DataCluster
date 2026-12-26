using System.Text.Json.Serialization;

namespace DataCluster.AdminPanel.Api.Operations;

/// <summary>Ответ PUT /api/workers/{type}/count.</summary>
public sealed record WorkerCountResponseDto(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("count")] long Count);

/// <summary>Элемент ответа GET /api/workers/{type}.</summary>
public sealed record WorkerAddressStatusItemDto(
    [property: JsonPropertyName("instance")] string Instance,
    [property: JsonPropertyName("address")] string Address,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("leader")] bool Leader,
    [property: JsonPropertyName("last_seen_unix")] long LastSeenUnix);

/// <summary>Ответ GET /api/workers/{type}.</summary>
public sealed record WorkerAddressesResponseDto(
    [property: JsonPropertyName("items")] IReadOnlyList<WorkerAddressStatusItemDto> Items);

/// <summary>По-контейнерный факт GET/POST /api/workers/{type}/server-cert (без ключей).</summary>
public sealed record WorkerServerCertItemDto(
    [property: JsonPropertyName("instance")] string Instance,
    [property: JsonPropertyName("generated")] bool Generated,
    [property: JsonPropertyName("updated_unix"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    long? UpdatedUnix);

/// <summary>Ответ GET/POST /api/workers/{type}/server-cert.</summary>
public sealed record WorkerServerCertResponseDto(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("generated")] bool Generated,
    [property: JsonPropertyName("items")] IReadOnlyList<WorkerServerCertItemDto> Items);

/// <summary>Активный адрес воркера для канала 2.</summary>
public sealed record ActiveWorkerAddressDto(
    [property: JsonPropertyName("instance")] string Instance,
    [property: JsonPropertyName("address")] string Address);

/// <summary>Ответ GET /api/workers/{type}/active-addresses.</summary>
public sealed record ActiveWorkerAddressesResponseDto(
    [property: JsonPropertyName("items")] IReadOnlyList<ActiveWorkerAddressDto> Items);
