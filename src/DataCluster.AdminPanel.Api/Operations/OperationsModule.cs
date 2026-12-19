using System.Text;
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

        endpoints.MapPost("/api/workers/etcdnode/{id}/restart", async (
            string id, System.Security.Claims.ClaimsPrincipal user, WorkerCommands commands, CancellationToken ct) =>
        {
            var result = await commands.RestartAsync(id, user.Identity?.Name ?? "adminpanel", ct);
            return result.IsSuccess
                ? Results.Accepted((string?)null, new { restarting = true })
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

        return endpoints;
    }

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
        _ => Results.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable,
            title: "Etcd operation failed",
            detail: error.Message),
    };
}
