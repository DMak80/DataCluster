using System.Text;
using DataCluster.AdminPanel.Etcd.Workers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DataCluster.AdminPanel.Api.Operations;

/// <summary>12 эндпоинтов S3-раздела панели (arch/adminpanel/03-panels.md §1).</summary>
public static class S3Module
{
    private const string ProblemContentType = "application/problem+json";

    public static IEndpointRouteBuilder MapS3Api(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/s3/clusters", (S3Commands commands) =>
        {
            var result = commands.ListAsync();
            return result.IsSuccess
                ? Results.Ok(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapGet("/api/s3/clusters/{cluster}", (string cluster, S3Commands commands) =>
        {
            var result = commands.GetAsync(cluster);
            return result.IsSuccess
                ? Results.Ok(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapPost("/api/s3/clusters", async (
            CreateS3ClusterPanelRequest request, S3Commands commands, CancellationToken ct) =>
        {
            var result = await commands.CreateAsync(request, ct);
            return result.IsSuccess
                ? Proxy(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapDelete("/api/s3/clusters/{cluster}", async (
            string cluster, S3Commands commands, CancellationToken ct) =>
        {
            var result = await commands.DeleteAsync(cluster, ct);
            return result.IsSuccess
                ? Proxy(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapPost("/api/s3/clusters/{cluster}/nodes", async (
            string cluster, AddS3NodePanelRequest request, S3Commands commands, CancellationToken ct) =>
        {
            var result = await commands.AddNodeAsync(cluster, request, ct);
            return result.IsSuccess
                ? Proxy(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapDelete("/api/s3/clusters/{cluster}/nodes/{node}", async (
            string cluster, string node, S3Commands commands, CancellationToken ct) =>
        {
            var result = await commands.RemoveNodeAsync(cluster, node, ct);
            return result.IsSuccess
                ? Proxy(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapPut("/api/s3/clusters/{cluster}/nodes/{node}/resources", async (
            string cluster, string node, UpdateS3ResourcesPanelRequest request,
            S3Commands commands, CancellationToken ct) =>
        {
            var result = await commands.UpdateResourcesAsync(cluster, node, request, ct);
            return result.IsSuccess
                ? Proxy(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapPut("/api/s3/clusters/{cluster}/links", async (
            string cluster, PutS3LinksPanelRequest request, S3Commands commands, CancellationToken ct) =>
        {
            var result = await commands.PutLinksAsync(cluster, request, ct);
            return result.IsSuccess
                ? Proxy(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapPost("/api/s3/clusters/{cluster}/nodes/{node}/deny", async (
            string cluster, string node, S3Commands commands, CancellationToken ct) =>
        {
            var result = await commands.DenyAsync(cluster, node, ct);
            return result.IsSuccess
                ? Proxy(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapPost("/api/s3/clusters/{cluster}/nodes/{node}/allow", async (
            string cluster, string node, S3Commands commands, CancellationToken ct) =>
        {
            var result = await commands.AllowAsync(cluster, node, ct);
            return result.IsSuccess
                ? Proxy(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapPost("/api/s3/clusters/{cluster}/rotations", async (
            string cluster, S3Commands commands, CancellationToken ct) =>
        {
            var result = await commands.RotationsAsync(cluster, ct);
            return result.IsSuccess
                ? Proxy(result.Value)
                : Error(result.Error!);
        });

        endpoints.MapPost("/api/s3/clusters/{cluster}/sync-probe", async (
            string cluster, S3Commands commands, CancellationToken ct) =>
        {
            var result = await commands.SyncProbeAsync(cluster, ct);
            return result.IsSuccess
                ? Proxy(result.Value)
                : Error(result.Error!);
        });

        return endpoints;
    }

    // Статус и тело воркера пробрасываются как есть, без подмены и повтора.
    private static IResult Proxy(WorkerApiResult result)
        => Results.Text(result.Body, "application/json", Encoding.UTF8, result.StatusCode);

    private static IResult Error(Exception error) => error switch
    {
        WorkerProblemDetails problem => Results.Text(
            problem.Body, ProblemContentType, Encoding.UTF8, problem.StatusCode),
        S3InvalidRequestException invalid => Results.Problem(
            statusCode: StatusCodes.Status400BadRequest, title: "Invalid body", detail: invalid.Message),
        S3ClusterNotFoundException => Results.Problem(
            statusCode: StatusCodes.Status404NotFound, title: "Not found"),
        S3SnapshotNotReadyException => Results.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable, title: "S3 snapshot unavailable"),
        WorkerApiUnavailableException => Results.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable, title: "S3Worker API unavailable"),
        _ => Results.Problem(
            statusCode: StatusCodes.Status503ServiceUnavailable, title: "S3 operation failed"),
    };
}
