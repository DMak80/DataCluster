using System.Text.Json.Serialization;
using DataCluster.StartupPanel.Core;
using DataCluster.StartupPanel.Core.Docker;
using DataCluster.StartupPanel.Core.Images;
using DataCluster.StartupPanel.Core.State;
using DataCluster.StartupPanel.Core.Tls;
using DataCluster.StartupPanel.Core.Zip;

// Панель старта контура DataCluster (arch/startup-panel/02-api.md): форма
// параметров, прогон старта с online-статусами 13 шагов, self-stop, ZIP
// export/import. Настройки — только в памяти; логина нет; публикация —
// 127.0.0.1:5080 (compose), в контейнере — 0.0.0.0:8080 (ASPNETCORE_URLS).

var builder = WebApplication.CreateBuilder(args);

// Енумы состояния — строками (Idle/Running/…, как в pg-шаблоне).
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

// docker доступ: движок /api/check и прогона создаётся из параметров
// подключения формы (дефолт — bind docker.sock); синглтон-фасад — ТОЛЬКО
// для self-stop (диагностика собственного контейнера, не контура).
builder.Services.AddSingleton<StartupParametersStore>();
builder.Services.AddSingleton<StartupRunState>();
builder.Services.AddSingleton<IStartupDocker>(new ContourDocker());
builder.Services.AddSingleton<StartupOrchestrator>();
builder.Services.AddSingleton<PanelSelfStop>();

var app = builder.Build();

// Локальный запуск — 127.0.0.1:5080; в контейнере порт задаёт ASPNETCORE_URLS образа.
if (Environment.GetEnvironmentVariable("ASPNETCORE_URLS") is null)
    app.Urls.Add("http://127.0.0.1:5080");

app.UseDefaultFiles();
app.UseStaticFiles();

// Текущие параметры формы + признак наличия TLS-пакета в памяти
// (arch/startup-panel/02-api.md §2): UI восстанавливает состояние Import после
// перезагрузки страницы без повторного импорта ZIP.
app.MapGet("/api/startup", (StartupParametersStore store) =>
{
    var p = store.Current;
    return Results.Ok(new StartupParametersView(
        p.Network, p.NodeCount, p.Password, p.EtcdPassword, p.TlsMode, p.Docker,
        store.Tls is not null));
});

// Сохранить параметры: валидация формы (сеть непустая, N 1..7) — 400 при ошибке.
app.MapPut("/api/startup", (StartupParametersStore store, StartupParameters parameters) =>
{
    var error = parameters.Validate();  // сеть, N, docker-подключение (02-api.md §2.1)
    if (error is not null)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["parameters"] = [error] });
    store.Update(parameters);
    return Results.Ok(store.Current);
});

// Состояние прогона + доска 13 шагов (поллинг UI); DTO — общий с 202 /api/start.
static async Task<object> StateDto(StartupRunState state, CancellationToken ct)
{
    var (run, startedAt, finishedAt, lastError, steps) = state.Snapshot();
    var contourAlive = run == StartupRunStatus.Completed
        && state.Identity is { } identity
        && await ContourAliveChecker.CheckAsync(identity, ct: ct);
    return new { run, startedAt, finishedAt, lastError, contourAlive, steps };
}

app.MapGet("/api/state", async (StartupRunState state, CancellationToken ct)
    => Results.Ok(await StateDto(state, ct)));

// Запустить прогон старта (arch/startup-panel/02-api.md §2): 202 + RunStateDto
// (прогон Running); конфликт/валидация — ProblemDetails.
app.MapPost("/api/start", async (
    StartupOrchestrator orchestrator, StartupParametersStore store,
    StartupRunState state, CancellationToken ct) =>
{
    var parameters = store.Current;
    if (parameters.Validate() is { } validationError)
        return Results.Problem(statusCode: 400, title: "Параметры старта невалидны", detail: validationError);
    if (orchestrator.IsRunning || !orchestrator.TryStart(parameters))
        return Results.Problem(statusCode: 409, title: "Конфликт прогона", detail: "Прогон старта уже выполняется");
    return Results.Accepted("/api/state", await StateDto(state, ct));
});

// Self-stop панели: ответ уходит ДО останова (OnCompleted); вне контейнера — 409.
app.MapPost("/api/stop", (HttpContext http, PanelSelfStop selfStop) =>
{
    if (!selfStop.IsAvailable)
        return Results.Problem(
            statusCode: 409, title: "Self-stop недоступен",
            detail: "Панель запущена вне docker — self-stop недоступен");
    http.Response.OnCompleted(() => selfStop.StopAsync(CancellationToken.None));
    return Results.Ok(new { stopping = true });
});

// Образы контура — узел и adminpanel, origin local
// (arch/startup-panel/02-api.md §2.2).
app.MapGet("/api/images", () => SystemImageList.Images);

// Проверка docker-соединения и образов по параметрам подключения из тела
// (arch/startup-panel/02-api.md §2.2; пустое тело — дефолтное подключение,
// локальный сокет). docker.ok=false — images пустой; 400 — параметры невалидны.
app.MapPost("/api/check", async (DockerCheckRequest? request = null, CancellationToken ct = default) =>
{
    // Пустое тело — дефолтное подключение (arch/startup-panel/02-api.md §2.2).
    var settings = request?.Docker ?? new DockerSettings();
    if (settings.Validate() is { } validationError)
        return Results.ValidationProblem(new Dictionary<string, string[]> { ["docker"] = [validationError] });

    // Ошибка создания движка (ssh-туннель, TLS-материал) — контрактная
    // docker.ok=false, не 500 (arch/startup-panel/02-api.md §2.2).
    ContourDocker? docker = null;
    try
    {
        docker = new ContourDocker(settings);
    }
    catch (Exception e)
    {
        return Results.Ok(new DockerCheckResult(
            new DockerCheckOutcome(false, $"docker-подключение: {e.Message}", null, null), []));
    }

    await using (docker)
        return Results.Ok(await DockerCheckRunner.RunAsync(docker, ct));
});

// Export: ZIP настроек + сертов текущего пакета (без TLS — только настройки).
app.MapGet("/api/export", (StartupParametersStore store) =>
{
    var payload = StartupZipCodec.Export(store.Current, store.Tls);
    return Results.File(payload, "application/zip", "datacluster-startup-settings.zip");
});

// Import: multipart ZIP (settings.json + tls/*); битый архив — 400.
app.MapPost("/api/import", async (HttpRequest request, StartupParametersStore store) =>
{
    if (!request.HasFormContentType || request.Form.Files.Count == 0)
        return Results.Problem(
            statusCode: 400, title: "Импорт не выполнен",
            detail: "Ожидается multipart-форма с файлом ZIP");
    var file = request.Form.Files[0];
    await using var stream = file.OpenReadStream();
    StartupParameters parameters;
    TlsPackage? tls;
    try
    {
        (parameters, tls) = StartupZipCodec.Import(stream);
    }
    catch (ApplicationException e)
    {
        return Results.Problem(statusCode: 400, title: "Импорт не выполнен", detail: e.Message);
    }

    store.Update(parameters);
    if (tls is not null)
        store.SetTls(tls);
    return Results.Ok(store.Current);
});

app.Run();

// Тело POST /api/check (arch/startup-panel/02-api.md §2.1): docker-подключение;
// null-секции — без TLS/SSH (дефолт endpoint — локальный сокет).
public sealed record DockerCheckRequest(DockerSettings? Docker);

/// <summary>Ответ GET /api/startup: параметры формы + tlsPresent.</summary>
public sealed record StartupParametersView(
    string Network, int NodeCount, string Password, string EtcdPassword,
    StartupTlsMode TlsMode, DockerSettings Docker, bool TlsPresent);

public partial class Program;
