using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.Shared.Core;
using DataCluster.Shared.Etcd.Client;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace DataCluster.EtcdNode.App.Api.Operations;

/// <summary>Тело POST /api/etcd/password (10-etcd-auth.md §5): {"password":"&lt;строка&gt;"}.</summary>
public sealed record PasswordRequest([property: JsonPropertyName("password")] string? Password);

/// <summary>400: пустая/отсутствующая строка пароля либо неразбираемое тело (10 §5).</summary>
public sealed class EmptyPasswordException(string message) : Exception(message);

/// <summary>401: нет клиентского серта — общая политика /api/* (09 §6); на
/// практике middleware отсекает раньше, проверка — защита в глубину.</summary>
public sealed class ClientCertificateRequiredException(string message) : Exception(message);

/// <summary>403: CN не той фазы — бутстрап: seed, иначе etcdnode (09 §2/§4).</summary>
public sealed class ClientCertificateForbiddenException(string message) : Exception(message);

/// <summary>409: другой пароль при уже установленном — без изменения (10 §5;
/// сброса пароля без старого пароля нет — 10 §7).</summary>
public sealed class PasswordConflictException(string message) : Exception(message);

/// <summary>POST /api/etcd/password (10-etcd-auth.md §5): операция НЕ зависит от
/// доступности etcd — обработчик принимает пароль в память и сигналит процессу
/// аутентификации, к etcd не обращаясь (решение заказчика: у seed на момент
/// вызова etcd неработающий и пустой; пароль передают ДО инициализации etcd —
/// seed принимает пароль, включает auth, создаёт учётку root и только затем идёт
/// по алгоритму старта; временный серт панели нужен именно чтобы проверить mTLS
/// БЕЗ etcd при задании пароля). Поэтому кода 503 здесь нет.
/// Порядок: тело → 400 пустая строка; серт → 401; CN фазы → 403; стор:
/// атомарная установка <see cref="EtcdCredentialStore.Set"/> — установлен/совпал
/// → 200 (повтор того же — идемпотентно, без повторного сигнала), уже
/// установлен другой → 409 без изменения; сигнал процессу — только после
/// успешного Set. Пароль не логируется и не возвращается (10 §5/§8).</summary>
public sealed class PasswordHandler(
    EtcdCredentialStore store,
    ApiTrustSlot trust,
    Action<string> offerPassword,
    ILogger<PasswordHandler>? logger = null)
{
    private const string AccountUser = "root";

    public async Task<Result> HandleAsync(HttpRequest request, CancellationToken ct)
    {
        // Тело {"password":"<строка>"}: пустая/отсутствующая строка либо
        // неразбираемое тело → 400.
        PasswordRequest? payload;
        try
        {
            payload = await JsonSerializer.DeserializeAsync<PasswordRequest>(
                request.Body, cancellationToken: ct);
        }
        catch (JsonException)
        {
            return Result.Failed(new EmptyPasswordException(
                "request body must be JSON {\"password\":\"<string>\"}"));
        }

        if (payload?.Password is not { Length: > 0 } password)
            return Result.Failed(new EmptyPasswordException(
                "password must be a non-empty string"));

        // Проверка серта (общая политика /api/*): нет серта → 401.
        var certificate = request.HttpContext.Connection.ClientCertificate;
        if (certificate is null)
            return Result.Failed(new ClientCertificateRequiredException(
                "client certificate is required on /api/*"));

        // CN из subject — точно по фазе (09 §2/§4): бутстрап — seed, иначе etcdnode.
        var cn = ClientCertificateSubject.CommonName(certificate);
        if (trust.BootstrapActive)
        {
            if (!string.Equals(cn, "seed", StringComparison.OrdinalIgnoreCase))
                return Result.Failed(new ClientCertificateForbiddenException(
                    $"bootstrap phase accepts CN 'seed' only, got '{cn}'"));
        }
        else if (!string.Equals(cn, "etcdnode", StringComparison.OrdinalIgnoreCase))
        {
            return Result.Failed(new ClientCertificateForbiddenException(
                $"section /api/etcd/* accepts CN 'etcdnode' only, got '{cn}'"));
        }

        // Стор пароля (in-memory; etcd не затрагивается): установка атомарна —
        // Set под lock возвращает false, если уже установлен другой пароль
        // (гонка двух разных паролей: 200 получает только фактически сохранённый).
        // Тот же пароль — 200 идемпотентно без повторного сигнала процессу;
        // иной — 409 без изменения (10 §5/§7: пароль задаётся один раз, сменить
        // нельзя; сигнал процессу — только после успешного Set).
        var known = store.TryGet(out _, out var current);
        if (known && current == password)
        {
            logger?.LogInformation("etcd password: идемпотентный повтор (без изменения)");
            return Result.Success();
        }

        if (!store.Set(AccountUser, password))
        {
            return Result.Failed(new PasswordConflictException(
                "different password is already set — no change (reset without the old password is not supported)"));
        }

        offerPassword(password);
        logger?.LogInformation("etcd password: принят (первая установка)");
        return Result.Success();
    }
}
