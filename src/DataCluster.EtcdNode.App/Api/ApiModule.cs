using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using DataCluster.EtcdNode.App.Api.Operations;

namespace DataCluster.EtcdNode.App.Api;

// HTTP API воркера etcd-домена (arch/etcdnode/07-api.md §1, фаза 5): мутации состава
// принимает исполнитель. PUT /api/etcd/config и GET /api/config в финале
// инкрементируют etcdnode_api_operations_total фактическим кодом
// (EtcdApiMetrics.Track — успех и ошибки); POST /api/restart счётчик
// не инкрементирует (self-stop — вне диагностики операций API).
public static class ApiModule
{
    public static IEndpointRouteBuilder MapWorkerApi(this IEndpointRouteBuilder endpoints)
    {
        var metrics = endpoints.ServiceProvider.GetRequiredService<EtcdApiMetrics>();

        // PUT /api/etcd/config — 200 / 400 (N вне 0..7) / 409 (кворум-гвард) /
        // 503 (etcd-отказ/RMW-гонка — ретрай клиентом).
        endpoints.MapPut("/api/etcd/config", async (
            PutEtcdConfigRequest request, PutEtcdConfigHandler handler, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(request, ct);
            var response = result.IsSuccess
                ? Results.Ok(new { nodes = request.Nodes })
                : result.Error switch
                {
                    EtcdConfigValidationException => Results.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: "Validation failed", detail: result.Error.Message),
                    EtcdQuorumGuardException => Results.Problem(
                        statusCode: StatusCodes.Status409Conflict,
                        title: "Unsafe membership", detail: result.Error.Message),
                    _ => Results.Problem(
                        statusCode: StatusCodes.Status503ServiceUnavailable,
                        title: "Etcd unavailable", detail: result.Error!.Message),
                };
            metrics.Track("put-etcd-config", GetStatusCode(response));
            return response;
        });

        // GET /api/config — эффективный конфиг установки (arch/etcdnode/07-api.md §1):
        // read-only, mTLS-зона /api, без etcd-чтений и секретов. Источник —
        // ТЕКУЩИЙ снапшот настроек (live-обновления видны без рестарта).
        endpoints.MapGet("/api/config", (EtcdNodeOptionsProvider provider)
            => {
                var response = Results.Ok(EtcdNodeEffectiveConfig.From(provider.Current));
                metrics.Track("get-config", GetStatusCode(response));
                return response;
            });

        // POST /api/restart — 202 graceful self-stop (arch/etcdnode/07-api.md §1).
        endpoints.MapPost("/api/restart", (HttpRequest http, RestartHandler handler) =>
        {
            var dto = handler.Handle(RequestedBy(http));
            return Results.Accepted();
            // Оператор панели (fallback "api" — заголовок X-Requested-By).
            static string? RequestedBy(HttpRequest r)
                => r.Headers.TryGetValue("X-Requested-By", out var v) && v.Count > 0 ? v[0] : null;
        });

        // POST /api/etcd/password (10-etcd-auth.md §5): 200 принят / 400 пустая
        // строка / 401 нет серта / 403 CN не той фазы / 409 другой пароль. К etcd
        // НЕ обращается и 503 не даёт (решение заказчика: пароль передают до
        // инициализации etcd; канон 10 §5 — операция не зависит от etcd).
        endpoints.MapPost("/api/etcd/password", async (
            HttpRequest request, PasswordHandler handler, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(request, ct);
            var response = result.IsSuccess
                ? Results.Ok()
                : result.Error switch
                {
                    EmptyPasswordException => Results.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: "Validation failed", detail: result.Error.Message),
                    ClientCertificateRequiredException => Results.Problem(
                        statusCode: StatusCodes.Status401Unauthorized,
                        title: "Client certificate required", detail: result.Error.Message),
                    ClientCertificateForbiddenException => Results.Problem(
                        statusCode: StatusCodes.Status403Forbidden,
                        title: "Forbidden", detail: result.Error.Message),
                    PasswordConflictException => Results.Problem(
                        statusCode: StatusCodes.Status409Conflict,
                        title: "Password conflict", detail: result.Error.Message),
                    _ => Results.Problem(
                        statusCode: StatusCodes.Status500InternalServerError,
                        title: "Internal error", detail: result.Error!.Message),
                };
            metrics.Track("password", GetStatusCode(response));
            return response;
        });

        return endpoints;
    }

    private static int GetStatusCode(IResult result)
        => result switch
        {
            IStatusCodeHttpResult withCode => withCode.StatusCode ?? 500,
            _ => 500,
        };
}
