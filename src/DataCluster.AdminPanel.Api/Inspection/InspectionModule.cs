using DataCluster.AdminPanel.Core;
using DataCluster.Shared.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DataCluster.AdminPanel.Api.Inspection;

/// <summary>Read-only эндпоинты инспекции etcd-контура из текущего снапшота.</summary>
public static class InspectionModule
{
    private static readonly Dictionary<string, AlertSeverity> SeverityNames = new()
    {
        ["critical"] = AlertSeverity.Critical,
        ["warning"] = AlertSeverity.Warning,
        ["info"] = AlertSeverity.Info,
    };

    public static IEndpointRouteBuilder MapInspectionApi(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/overview", (OverviewQueryHandler handler) =>
            ToHttp(handler.Handle()));

        endpoints.MapGet("/api/etcd", (EtcdQueryHandler handler) =>
            ToHttp(handler.Handle()));

        endpoints.MapGet("/api/workers", (WorkersQueryHandler handler) =>
            ToHttp(handler.Handle()));

        endpoints.MapGet("/api/alerts", (string? severity, string? kind, AlertsQueryHandler handler) =>
        {
            AlertSeverity? parsed = null;
            if (severity is not null)
            {
                if (!SeverityNames.TryGetValue(severity, out var value))
                    return Results.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: "Invalid severity",
                        detail: $"severity must be critical|warning|info, got: {severity}");
                parsed = value;
            }

            return ToHttp(handler.Handle(parsed, kind));
        });

        return endpoints;
    }

    private static IResult ToHttp<T>(Result<T> result)
        => result.IsSuccess
            ? Results.Ok(result.Value)
            : Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Snapshot not ready",
                detail: result.Error!.Message);
}
