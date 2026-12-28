using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using DataCluster.EtcdNode.App.Api.Operations;
using DataCluster.EtcdNode.Core.Workers;
using DataCluster.EtcdNode.Core.Provisioning.Processes;

namespace DataCluster.EtcdNode.App.Api;

// HTTP API воркера etcd-домена (arch/etcdnode/07-api.md §1–§3, фаза 5):
// маршруты PUT /api/etcd/config, GET /api/etcd/config, POST /api/etcd/stop,
// POST /api/etcd/password, GET /api/discovery/nodes (открытая зона discovery).
// Секция панели /api/admin-panel/*: GET/PUT /api/admin-panel/config,
// POST /api/admin-panel/keys, GET /api/admin-panel/cluster/members,
// GET /api/admin-panel/cluster/alarms,
// GET /api/admin-panel/cluster/maintenance,
// PUT /api/admin-panel/workers/{type}/count,
// GET /api/admin-panel/workers/{type},
// POST/GET /api/admin-panel/workers/{type}/server-cert.
// Секция /api/s3worker/*: POST settings, settings/read, settings/delete, heartbeat, server-cert.
// Метрики etcdnode_api_operations_total — метки put-etcd-config, get-config,
// admin-get-config, admin-put-config, admin-keys, admin-cluster-members,
// admin-cluster-alarms, admin-cluster-maintenance, admin-put-worker-count,
// admin-get-workers,
// admin-post-worker-server-cert, admin-get-worker-server-cert, password,
// discovery-nodes
// s3worker-settings, s3worker-settings-read, s3worker-settings-delete, s3worker-heartbeat, s3worker-server-cert
// (EtcdApiMetrics.Track — фактический код, успех и ошибки);
// POST /api/etcd/stop счётчик не инкрементирует (self-stop — вне диагностики
// операций API).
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

        // GET /api/etcd/config — эффективный конфиг (07-api.md §2):
        // read-only, mTLS-зона /api, без etcd-чтений и секретов. Источник —
        // ТЕКУЩИЙ снапшот настроек (live-обновления видны без рестарта).
        endpoints.MapGet("/api/etcd/config", (EtcdNodeOptionsProvider provider)
            => {
                var response = Results.Ok(EtcdNodeEffectiveConfig.From(provider.Current));
                metrics.Track("get-config", GetStatusCode(response));
                return response;
            });

        // GET /api/discovery/nodes — открытая зона discovery (07-api.md §3,
        // 09-api-sections.md §1): массив живых EtcdNode из lease-ключей
        // /etcd/api/* локального etcd агента; 200 / 503, без кэша; метрика —
        // операция discovery-nodes (фактический код 200/503).
        endpoints.MapGet("/api/discovery/nodes", async (
            DiscoveryHandler handler, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(ct);
            var response = result.IsSuccess
                ? Results.Ok(result.Value)
                : Results.Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "Etcd unavailable", detail: result.Error!.Message);
            metrics.Track("discovery-nodes", GetStatusCode(response));
            return response;
        });

        // GET /api/admin-panel/config — секция панели (07-api.md §2,
        // 09-api-sections.md §2): то же тело эффективного конфига, что
        // GET /api/etcd/config (read-only, из текущего снапшота, без etcd);
        // 200; метрика admin-get-config.
        endpoints.MapGet("/api/admin-panel/config", (EtcdNodeOptionsProvider provider) =>
        {
            var response = Results.Ok(EtcdNodeEffectiveConfig.From(provider.Current));
            metrics.Track("admin-get-config", GetStatusCode(response));
            return response;
        });

        // PUT /api/admin-panel/config — та же семантика, что PUT /api/etcd/config
        // (07-api.md §2 «Декларация состава»): 200 / 400 (N вне 0..7) /
        // 409 (кворум-гвард) / 503 (etcd-отказ/RMW-гонка); метрика admin-put-config.
        endpoints.MapPut("/api/admin-panel/config", async (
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
            metrics.Track("admin-put-config", GetStatusCode(response));
            return response;
        });

        // POST /api/admin-panel/keys — чтение ключей по точным префиксам
        // (07-api.md §2, 09-api-sections.md §5): 200 / 400 (валидация) /
        // 503 (отказ чтения etcd); redaction и фильтр политики — в обработчике;
        // метрика admin-keys.
        endpoints.MapPost("/api/admin-panel/keys", async (
            AdminPanelKeysRequest request, AdminPanelKeysHandler handler, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(request, ct);
            var response = result.IsSuccess
                ? Results.Ok(result.Value)
                : result.Error switch
                {
                    AdminPanelKeysValidationException => Results.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: "Validation failed", detail: result.Error.Message),
                    _ => Results.Problem(
                        statusCode: StatusCodes.Status503ServiceUnavailable,
                        title: "Etcd unavailable", detail: result.Error!.Message),
                };
            metrics.Track("admin-keys", GetStatusCode(response));
            return response;
        });

        // GET /api/admin-panel/cluster/members — список членов etcd
        // (07-api.md §2): 200 / 503; метрика admin-cluster-members.
        endpoints.MapGet("/api/admin-panel/cluster/members", async (
            AdminPanelClusterHandler handler, CancellationToken ct) =>
        {
            var result = await handler.MembersAsync(ct);
            var response = result.IsSuccess
                ? Results.Ok(result.Value)
                : Results.Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "Etcd unavailable", detail: result.Error!.Message);
            metrics.Track("admin-cluster-members", GetStatusCode(response));
            return response;
        });

        // GET /api/admin-panel/cluster/alarms — тревоги etcd (07-api.md §2):
        // 200 / 503; метрика admin-cluster-alarms.
        endpoints.MapGet("/api/admin-panel/cluster/alarms", async (
            AdminPanelClusterHandler handler, CancellationToken ct) =>
        {
            var result = await handler.AlarmsAsync(ct);
            var response = result.IsSuccess
                ? Results.Ok(result.Value)
                : Results.Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "Etcd unavailable", detail: result.Error!.Message);
            metrics.Track("admin-cluster-alarms", GetStatusCode(response));
            return response;
        });

        // GET /api/admin-panel/cluster/maintenance — статус обслуживания по
        // членам etcd (07-api.md §2): 200 (в т.ч. reachable=false отдельных
        // членов) / 503 (отказ member list); метрика admin-cluster-maintenance.
        endpoints.MapGet("/api/admin-panel/cluster/maintenance", async (
            AdminPanelClusterHandler handler, CancellationToken ct) =>
        {
            var result = await handler.MaintenanceAsync(ct);
            var response = result.IsSuccess
                ? Results.Ok(result.Value)
                : Results.Problem(
                    statusCode: StatusCodes.Status503ServiceUnavailable,
                    title: "Etcd unavailable", detail: result.Error!.Message);
            metrics.Track("admin-cluster-maintenance", GetStatusCode(response));
            return response;
        });

        // PUT /api/admin-panel/workers/{type}/count — задать желаемое число
        // воркеров типа (07-api.md §2, 00-etcd-contract.md §2/§6.2): 200 /
        // 400 / 404 / 409 / 503; метрика admin-put-worker-count.
        endpoints.MapPut("/api/admin-panel/workers/{type}/count", async (
            string type, HttpContext context, CancellationToken ct) =>
        {
            // Резолв из RequestServices: вывод метаданных всех маршрутов ApiModule
            // на .NET 11 не требует регистрации нового обработчика в чужих хостах.
            var handler = context.RequestServices.GetRequiredService<WorkerCountHandler>();
            var result = await handler.HandleAsync(type, context.Request.Body, ct);
            var response = result.IsSuccess
                ? Results.Ok(result.Value)
                : result.Error switch
                {
                    WorkerCountValidationException => Results.Problem(
                        statusCode: StatusCodes.Status400BadRequest,
                        title: "Validation failed", detail: result.Error.Message),
                    UnknownWorkerTypeException => Results.Problem(
                        statusCode: StatusCodes.Status404NotFound,
                        title: "Unknown worker type", detail: result.Error.Message),
                    EtcdQuorumGuardException => Results.Problem(
                        statusCode: StatusCodes.Status409Conflict,
                        title: "Unsafe membership", detail: result.Error.Message),
                    _ => Results.Problem(
                        statusCode: StatusCodes.Status503ServiceUnavailable,
                        title: "Etcd unavailable", detail: result.Error!.Message),
                };
            metrics.Track("admin-put-worker-count", GetStatusCode(response));
            return response;
        });

        // GET /api/admin-panel/workers/{type} — адреса, статусы и наблюдаемый
        // лидер типа (07-api.md §2, 12-worker-coordination.md §2–§3, J §3):
        // 200 / 404 (неизвестный тип) / 503 (отказ etcd); метрика admin-get-workers.
        endpoints.MapGet("/api/admin-panel/workers/{type}", async (
            string type, HttpContext context, CancellationToken ct) =>
        {
            // Резолв из RequestServices: вывод метаданных всех маршрутов ApiModule
            // на .NET 11 не требует регистрации нового обработчика в чужих хостах.
            var handler = context.RequestServices.GetRequiredService<AdminPanelWorkersHandler>();
            var result = await handler.HandleAsync(type, ct);
            var response = result.IsSuccess
                ? Results.Ok(result.Value)
                : result.Error is UnknownWorkerTypeException
                    ? Results.Problem(statusCode: StatusCodes.Status404NotFound,
                        title: "Unknown worker type", detail: result.Error.Message)
                    : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                        title: "Etcd unavailable", detail: result.Error!.Message);
            metrics.Track("admin-get-workers", GetStatusCode(response));
            return response;
        });

        // POST /api/admin-panel/workers/{type}/server-cert — идемпотентный
        // выпуск недостающих сертов для всех атрибутированных контейнеров типа
        // (07-api.md §2, k-worker-server-cert.md §1–§3): 200 / 404 (неизвестный
        // тип) / 503 (нет CA, лидер etcd не определён/недоступен, ошибка etcd/docker); метрика
        // admin-post-worker-server-cert с фактическим кодом.
        endpoints.MapPost("/api/admin-panel/workers/{type}/server-cert", async (
            string type, [FromServices] WorkerServerCertHandler handler, CancellationToken ct) =>
        {
            var result = await handler.GenerateAsync(type, ct);
            var response = result.IsSuccess
                ? Results.Ok(result.Value)
                : result.Error switch
                {
                    WorkerServerCertUnknownTypeException => Results.Problem(
                        statusCode: StatusCodes.Status404NotFound,
                        title: "Unknown worker type",
                        detail: result.Error.Message),
                    _ => Results.Problem(
                        statusCode: StatusCodes.Status503ServiceUnavailable,
                        title: "Worker server certificate unavailable",
                        detail: result.Error!.Message),
                };
            metrics.Track("admin-post-worker-server-cert", GetStatusCode(response));
            return response;
        });

        // GET /api/admin-panel/workers/{type}/server-cert — проверка наличия
        // валидных сертов по контейнерам без записи (07-api.md §2,
        // k-worker-server-cert.md §2): 200 / 404 (неизвестный тип) / 503
        // (ошибка etcd/docker); метрика admin-get-worker-server-cert с
        // фактическим кодом.
        endpoints.MapGet("/api/admin-panel/workers/{type}/server-cert", async (
            string type, [FromServices] WorkerServerCertHandler handler, CancellationToken ct) =>
        {
            var result = await handler.GetAsync(type, ct);
            var response = result.IsSuccess
                ? Results.Ok(result.Value)
                : result.Error switch
                {
                    WorkerServerCertUnknownTypeException => Results.Problem(
                        statusCode: StatusCodes.Status404NotFound,
                        title: "Unknown worker type",
                        detail: result.Error.Message),
                    _ => Results.Problem(
                        statusCode: StatusCodes.Status503ServiceUnavailable,
                        title: "Etcd unavailable",
                        detail: result.Error!.Message),
                };
            metrics.Track("admin-get-worker-server-cert", GetStatusCode(response));
            return response;
        });

        // POST /api/s3worker/settings — атомарная батч-запись настроек
        // (07-api.md §2, 09-api-sections.md §2): 200 / 400 / 503;
        // метрика s3worker-settings с фактическим кодом.
        endpoints.MapPost("/api/s3worker/settings", async (
            HttpContext context, CancellationToken ct) =>
        {
            // Резолв из RequestServices: вывод метаданных всех маршрутов ApiModule
            // на .NET 11 не требует регистрации нового обработчика в чужих хостах.
            var handler = context.RequestServices.GetRequiredService<S3WorkerSettingsHandler>();
            var result = await handler.WriteAsync(context.Request.Body, ct);
            var response = result.IsSuccess
                ? Results.Ok(result.Value)
                : result.Error is S3WorkerValidationException
                    ? Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                        title: "Validation failed", detail: result.Error.Message)
                    : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                        title: "Etcd unavailable", detail: result.Error!.Message);
            metrics.Track("s3worker-settings", GetStatusCode(response));
            return response;
        });

        // POST /api/s3worker/settings/read — чтение настроек по точным префиксам
        // (07-api.md §2, 09-api-sections.md §2): 200 / 400 / 503;
        // метрика s3worker-settings-read с фактическим кодом.
        endpoints.MapPost("/api/s3worker/settings/read", async (
            HttpContext context, CancellationToken ct) =>
        {
            var handler = context.RequestServices.GetRequiredService<S3WorkerSettingsHandler>();
            var result = await handler.ReadAsync(context.Request.Body, ct);
            var response = result.IsSuccess
                ? Results.Ok(result.Value)
                : result.Error is S3WorkerValidationException
                    ? Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                        title: "Validation failed", detail: result.Error.Message)
                    : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                        title: "Etcd unavailable", detail: result.Error!.Message);
            metrics.Track("s3worker-settings-read", GetStatusCode(response));
            return response;
        });

        // POST /api/s3worker/settings/delete — удаление настроек по точным префиксам
        // (07-api.md §2, 09-api-sections.md §2): 200 / 400 / 503;
        // метрика s3worker-settings-delete с фактическим кодом.
        endpoints.MapPost("/api/s3worker/settings/delete", async (
            HttpContext context, CancellationToken ct) =>
        {
            var handler = context.RequestServices.GetRequiredService<S3WorkerSettingsHandler>();
            var result = await handler.DeleteAsync(context.Request.Body, ct);
            var response = result.IsSuccess
                ? Results.Ok(result.Value)
                : result.Error is S3WorkerValidationException
                    ? Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                        title: "Validation failed", detail: result.Error.Message)
                    : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                        title: "Etcd unavailable", detail: result.Error!.Message);
            metrics.Track("s3worker-settings-delete", GetStatusCode(response));
            return response;
        });

        // POST /api/s3worker/heartbeat — координационная отметка воркера
        // (07-api.md §2, 09-api-sections.md §2, J §1–§2): 200 / 400 / 503;
        // метрика s3worker-heartbeat с фактическим кодом.
        endpoints.MapPost("/api/s3worker/heartbeat", async (
            HttpContext context, CancellationToken ct) =>
        {
            var handler = context.RequestServices.GetRequiredService<S3WorkerHeartbeatHandler>();
            var result = await handler.HandleAsync(context.Request.Body, ct);
            var response = result.IsSuccess
                ? Results.Ok(result.Value)
                : result.Error is S3WorkerValidationException
                    ? Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                        title: "Validation failed", detail: result.Error.Message)
                    : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                        title: "Etcd unavailable", detail: result.Error!.Message);
            metrics.Track("s3worker-heartbeat", GetStatusCode(response));
            return response;
        });

        // POST /api/s3worker/server-cert — серверный серт своего контейнера
        // (07-api.md §2, 09-api-sections.md §2, K §1–§3): 200 / 400 / 503;
        // метрика s3worker-server-cert с фактическим кодом.
        endpoints.MapPost("/api/s3worker/server-cert", async (
            HttpContext context, CancellationToken ct) =>
        {
            var handler = context.RequestServices.GetRequiredService<S3WorkerServerCertHandler>();
            var result = await handler.HandleAsync(context.Request.Body, ct);
            var response = result.IsSuccess
                ? Results.Ok(result.Value)
                : result.Error is S3WorkerValidationException
                    ? Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                        title: "Validation failed", detail: result.Error.Message)
                    : Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                        title: "Worker server certificate unavailable", detail: result.Error!.Message);
            metrics.Track("s3worker-server-cert", GetStatusCode(response));
            return response;
        });

        // POST /api/etcd/stop — 202 до останова (07-api.md §2; h-node-stop.md):
        // только переводит процесс останова в STOP_REQUESTED и отдаёт 202;
        // docker-stop выполняет тик процесса; повтор — 202 (идемпотентно).
        endpoints.MapPost("/api/etcd/stop", (NodeStopProcess stop) =>
        {
            stop.RequestStop();
            return Results.Accepted();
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
