using System.Text;
using System.Text.Json;
using DataCluster.AdminPanel.Core;
using DataCluster.AdminPanel.Etcd.Api;
using DataCluster.AdminPanel.Etcd.Workers;
using DataCluster.Shared.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DataCluster.AdminPanel.Api.Operations;

/// <summary>Мутации панели: только прокси в API EtcdNode (панель в etcd не пишет).</summary>
public static class OperationsModule
{
    private const string ProblemContentType = "application/problem+json";

    public static IEndpointRouteBuilder MapOperationsApi(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPut("/api/etcd/config", async (
            PutEtcdConfigRequest request, EtcdConfigCommands commands, CancellationToken ct) =>
        {
            var result = await commands.ApplyNodesAsync(request.Nodes, ct);
            return result.IsSuccess
                ? Results.Ok(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapGet("/api/workers/etcdnode/effective-config", async (
            WorkerCommands commands, CancellationToken ct) =>
        {
            var result = await commands.EffectiveConfigAsync(ct);
            return result.IsSuccess
                ? Results.Ok(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapPut("/api/workers/{type}/count", async (
            string type, HttpRequest request, WorkerCommands commands, CancellationToken ct) =>
        {
            if (!WorkerTypes.Known.Contains(type))
                return UnknownType();

            JsonElement body;
            try
            {
                using var doc = await JsonDocument.ParseAsync(request.Body, cancellationToken: ct);
                body = doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                return InvalidBody();
            }

            if (body.ValueKind != JsonValueKind.Object
                || !body.TryGetProperty("count", out var countElement)
                || countElement.ValueKind != JsonValueKind.Number
                || !countElement.TryGetInt64(out var count)
                || count < 0)
                return InvalidBody();

            var result = await commands.PutCountAsync(type, count, ct);
            return result.IsSuccess
                ? Results.Ok(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapGet("/api/workers/{type}", async (
            string type, WorkerCommands commands, CancellationToken ct) =>
        {
            if (!WorkerTypes.Known.Contains(type))
                return UnknownType();
            var result = await commands.GetWorkersAsync(type, ct);
            return result.IsSuccess
                ? Results.Ok(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapPost("/api/workers/{type}/server-cert", async (
            string type, WorkerCommands commands, CancellationToken ct) =>
        {
            if (!WorkerTypes.ServerCertTypes.Contains(type))
                return UnknownType();
            var result = await commands.PostServerCertAsync(type, ct);
            return result.IsSuccess
                ? Results.Ok(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapGet("/api/workers/{type}/server-cert", async (
            string type, WorkerCommands commands, CancellationToken ct) =>
        {
            if (!WorkerTypes.ServerCertTypes.Contains(type))
                return UnknownType();
            var result = await commands.GetServerCertAsync(type, ct);
            return result.IsSuccess
                ? Results.Ok(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapGet("/api/workers/{type}/active-addresses", async (
            string type, WorkerCommands commands, CancellationToken ct) =>
        {
            if (!WorkerTypes.Known.Contains(type))
                return UnknownType();
            var result = await commands.GetActiveAddressesAsync(type, ct);
            return result.IsSuccess
                ? Results.Ok(result.Value)
                : Error(result.Error!);
        });

        return endpoints;
    }

    private static IResult UnknownType() => Results.Problem(
        statusCode: StatusCodes.Status404NotFound,
        title: "Not found");

    private static IResult InvalidBody() => Results.Problem(
        statusCode: StatusCodes.Status400BadRequest,
        title: "Invalid body");

    private static IResult Error(Exception error) => error switch
    {
        InvalidNodesException invalid => Results.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "Invalid body",
            detail: invalid.Message),
        WorkerProblemDetails problem => Results.Text(
            problem.Body, ProblemContentType, Encoding.UTF8, problem.StatusCode),
        WorkerApiUnavailableException unavailable => Results.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Worker API unavailable",
            detail: unavailable.Message),
        Channel1ResponseFormatException => Results.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Channel 1 response invalid",
            detail: "Channel 1 agent returned an invalid response"),
        _ => Results.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Etcd operation failed",
            detail: error.Message),
    };
}
