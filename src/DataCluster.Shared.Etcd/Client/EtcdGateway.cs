using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.Shared.Core;

namespace DataCluster.Shared.Etcd.Client;

// HTTP-ошибка gateway: не-2xx от /v3/*.
public sealed class EtcdHttpException(string endpoint, int statusCode, string body)
    : Exception($"etcd {endpoint} responded {statusCode}: {body}")
{
    public int StatusCode { get; } = statusCode;

    public string Body { get; } = body;

    // Классификация auth-ошибок (arch/etcdnode/processes/g-etcd-auth.md AUTH_PROBE;
    // план задачи 1 п.4). ТЕКСТЫ — фактические для etcd v3.5.21 (сверено пробой
    // против образа 192.168.0.1:5000/quay.io/coreos/etcd:v3.5.21 и исходником
    // release-3.5 server/auth/store.go; план §7 п.1 — фиксация выбора):
    //   «etcdserver: user name is empty» — запрос без токена при включённом auth
    //     (СИГНАЛ AUTH_PROBE: etcd ответил auth-ошибкой → auth включён);
    //   «etcdserver: authentication is not enabled» — authenticate при выключенном auth;
    //   «etcdserver: user name already exists» — повторный user/add (идемпотентность);
    //   «etcdserver: authentication failed, invalid user ID or password» — неверный пароль;
    //   «etcdserver: invalid auth token» — невалидный/просроченный токен (HTTP 401).
    public bool IsAuthError =>
        Body.Contains("user name is empty", StringComparison.OrdinalIgnoreCase)
        || Body.Contains("authentication is not enabled", StringComparison.OrdinalIgnoreCase)
        || Body.Contains("user name already exists", StringComparison.OrdinalIgnoreCase)
        || Body.Contains("authentication failed", StringComparison.OrdinalIgnoreCase)
        || Body.Contains("invalid auth token", StringComparison.OrdinalIgnoreCase);

    // Токен устарел/не принят — повод пересоздать его и повторить запрос один раз.
    public bool IsStaleTokenError =>
        Body.Contains("invalid auth token", StringComparison.OrdinalIgnoreCase)
        || Body.Contains("user name is empty", StringComparison.OrdinalIgnoreCase);

    // etcd v3.5.21: learner отвергает клиентские KV-RPC (range/запись) с HTTP 503
    // «etcdserver: rpc not supported for learner» (code 14). Это НЕ auth-ошибка:
    // managed-член до promote — learner (arch/etcdnode/05-membership.md §2).
    public bool IsLearnerUnsupported =>
        StatusCode == 503
        && Body.Contains("rpc not supported for learner", StringComparison.OrdinalIgnoreCase);

    // auth на etcd выключен: токен не нужен, запросы идут без него.
    public bool IsAuthNotEnabled =>
        Body.Contains("authentication is not enabled", StringComparison.OrdinalIgnoreCase);

    // Идемпотентные «уже существует/включено» (10 §6): успешный исход повторной операции.
    public bool IsUserAlreadyExists =>
        Body.Contains("user name already exists", StringComparison.OrdinalIgnoreCase);

    public bool IsRoleAlreadyExists =>
        Body.Contains("role already exists", StringComparison.OrdinalIgnoreCase);

    // Defensive: etcd v3.5.21 на повторный /v3/auth/enable с валидным токеном
    // отвечает 200 (идемпотентный успех, 10 §6); ветка по тексту — запасной
    // обработчик нестандартного ответа, на практике не достигается.
    public bool IsAuthAlreadyEnabled =>
        Body.Contains("auth already enabled", StringComparison.OrdinalIgnoreCase);
}

// Все живые endpoints не ответили (после failover).
public sealed class EtcdUnreachableException(string message) : Exception(message);

// Реализация IEtcdGateway: HttpClient (именованный клиент DI / IHttpClientFactory),
// base64-кодирование ключей. Таймаут задаётся конфигурацией клиента, не здесь.
//
// Аутентификация (arch/etcdnode/10-etcd-auth.md; процесс g-etcd-auth.md):
// необязательный EtcdCredentialStore. При установленных кредах /v3/*-запросы
// несут токен из /v3/auth/authenticate (кэш; обновление при auth-ошибке ответа);
// исключение — maintenance status (StatusAsync): всегда без аутентификации
// (10 §2), токен не запрашивается и Authorization не отправляется даже при
// заданных кредах. Снимок БД (/v3/maintenance/snapshot) требует auth (10 §2) —
// идёт с токеном. Без кредов поведение прежнее (обратная совместимость:
// AdminPanel, фикстуры, WorkerApiCertReader). РАСХОЖДЕНИЯ гипотез плана с
// фактом etcd v3.5.21 (сверено пробой; план §7 п.1 / задача 1 п.2 — фиксация
// выбора здесь):
//   (а) токен передаётся заголовком «Authorization: <token>» БЕЗ префикса Bearer
//       (план гипотезировал поле «token» в телах /v3/*-запросов — etcd его не
//       распознаёт («user name is empty»); «Authorization: Bearer <token>» → 401);
//   (б) путь выдачи роли — /v3/auth/user/grant (плановый /v3/auth/user/grant-role → 404);
//   (в) классификация auth-ошибок (EtcdHttpException.IsAuthError) — по фактическим
//       текстам etcd v3.5.21 (см. комментарий у EtcdHttpException).
public sealed class EtcdGateway(HttpClient httpClient, EtcdCredentialStore? credentials = null) : IEtcdGateway
{
    public const string HttpClientName = "etcd";
    // etcd gateway сериализует int64 decimal-строками и не приводит proto-имена к camelCase.
    private static readonly JsonSerializerOptions Json = new()
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    // Токен аутентификации — на каждый endpoint свой (словарь endpoint→token):
    // простой токен etcd v3.5.21 выдаёт член, к которому идёт запрос, и другой
    // член его не принимает; запрос к лидеру etcd (мутирующие member-RPC —
    // arch/etcdnode/05-membership.md §6) получает токен у лидера
    // (arch/etcdnode/10-etcd-auth.md §2). Отсутствие записи — нет токена:
    // без кредов либо auth выключен.
    private readonly ConcurrentDictionary<string, string> _tokens = new(StringComparer.Ordinal);

    // Доступ к токену endpoint сериализуется: один поток аутентифицирует, остальные ждут.
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _authGates = new(StringComparer.Ordinal);

    private string? TokenFor(string endpoint)
        => _tokens.TryGetValue(endpoint, out var token) ? token : null;

    public async Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
    {
        var body = new { key = ToB64(prefix), range_end = ToB64(PrefixEnd(prefix)) };
        var result = await Result<RangeResponse>.FromAsync(
            async () => await PostAsync<RangeResponse>(endpoint, "/v3/kv/range", body, ct));
        return result.Map(r => (IReadOnlyList<Kv>)(r.Kvs ?? [])
            .Select(k => new Kv(FromB64(k.Key), FromB64(k.Value), k.ModRevision, k.Version))
            .ToList());
    }

    public async Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
    {
        // Точечный range: range_end = ключ с инкрементированным последним байтом.
        var body = new { key = ToB64(key), range_end = ToB64(PrefixEnd(key)) };
        var result = await Result<RangeResponse>.FromAsync(
            async () => await PostAsync<RangeResponse>(endpoint, "/v3/kv/range", body, ct));
        return result.Map(r => (r.Kvs ?? [])
            .Select(k => new Kv(FromB64(k.Key), FromB64(k.Value), k.ModRevision, k.Version))
            .FirstOrDefault());
    }

    public async Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
    {
        object body = lease is { } l
            ? new { key = ToB64(key), value = ToB64(value), lease = l }
            : new { key = ToB64(key), value = ToB64(value) };
        return await Result.FromAsync(
            async () => await PostAsync<PutResponse>(endpoint, "/v3/kv/put", body, ct));
    }

    public async Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
    {
        object body = prefix
            ? new { key = ToB64(keyOrPrefix), range_end = ToB64(PrefixEnd(keyOrPrefix)) }
            : new { key = ToB64(keyOrPrefix) };
        return await Result.FromAsync(
            async () => await PostAsync<DeleteResponse>(endpoint, "/v3/kv/deleterange", body, ct));
    }

    public async Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
    {
        var body = new
        {
            compare = req.Compare.Select(CompareToDto).ToList(),
            success = req.Success.Select(OpToDto).ToList(),
            failure = req.Failure.Select(OpToDto).ToList(),
        };
        var result = await Result<TxnResponse>.FromAsync(
            async () => await PostAsync<TxnResponse>(endpoint, "/v3/kv/txn", body, ct));
        return result.Map(r => new TxnResult(r.Succeeded));
    }

    public async Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
    {
        var body = new { TTL = ttlSec };
        var result = await Result<LeaseGrantResponse>.FromAsync(
            async () => await PostAsync<LeaseGrantResponse>(endpoint, "/v3/lease/grant", body, ct));
        return result.Map(r => r.Id);
    }

    public async Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
    {
        var body = new { ID = lease };
        return await Result.FromAsync(
            async () => await PostAsync<LeaseRevokeResponse>(endpoint, "/v3/lease/revoke", body, ct));
    }

    public async Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
    {
        var body = new { ID = lease };
        var result = await Result<LeaseKeepaliveResponse>.FromAsync(
            async () => await PostAsync<LeaseKeepaliveResponse>(endpoint, "/v3/lease/keepalive", body, ct));
        // Один цикл продления: TTL<=0 в ответе — lease истёк (например, после разрыва).
        // TTL — protojson int64-decimal-СТРОКА; битое/отсутствующее значение — «не продлён».
        return result.Bind(r => r.Result?.Ttl is { } raw && long.TryParse(raw, out var ttl) && ttl > 0
            ? Result.Success()
            : Result.Failed(new EtcdHttpException(endpoint, 404, $"lease {lease} not renewed (TTL=0)")));
    }

    public async Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
    {
        var result = await Result<byte[]>.FromAsync(async () => await SnapshotAsync(endpoint, ct, retryOnStaleToken: true));
        return result;
    }

    // Слепок БД: аутентифицированный POST (токен заголовком, как в PostAsync;
    // 10 §2 — maintenance snapshot требует auth); stale-token — один повтор с
    // пересозданием токена. Снятие слепка — только к localhost своего узла
    // (SnapshotLoop C3 передаёт [Localhost]).
    private async Task<byte[]> SnapshotAsync(string endpoint, CancellationToken ct, bool retryOnStaleToken)
    {
        if (credentials is { HasValue: true })
            await EnsureAuthenticatedAsync(endpoint, ct);

        using var response = await SendSnapshotOnceAsync(endpoint, ct);
        if (!response.IsSuccessStatusCode)
        {
            var errorBody = response.Content is null
                ? string.Empty
                : await response.Content.ReadAsStringAsync(ct);
            var error = new EtcdHttpException(endpoint, (int)response.StatusCode, errorBody);
            if (retryOnStaleToken && error.IsStaleTokenError)
            {
                _tokens.TryRemove(endpoint, out _);
                return await SnapshotAsync(endpoint, ct, retryOnStaleToken: false);
            }

            throw error;
        }

        // grpc-gateway отдаёт поток JSON-фреймов {"result":{"blob":"<base64>"}}\n
        // (по чанку на Send) — декодируем в бинарный слепок БД; сырой бинарный
        // поток (если endpoint отдаёт его напрямую) возвращаем как есть.
        var body = await response.Content.ReadAsByteArrayAsync(ct);
        return DecodeSnapshotBody(body);
    }

    private async Task<HttpResponseMessage> SendSnapshotOnceAsync(string endpoint, CancellationToken ct)
    {
        // etcd 3.5.x: путь /v3/maintenance/snapshot (путь /v3/snapshot/save появился в 3.6+).
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint + "/v3/maintenance/snapshot")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { }, Json),
                Encoding.UTF8,
                "application/json"),
        };
        if (TokenFor(endpoint) is { } token)
            request.Headers.TryAddWithoutValidation("Authorization", token);

        return await httpClient.SendAsync(request, ct);
    }

    // Декодирование тела /v3/maintenance/snapshot: конверт grpc-gateway → байты
    // слепка. bbolt-файл начинается не с '{' — сырой поток отличим от JSON.
    private static byte[] DecodeSnapshotBody(byte[] body)
    {
        if (body.Length == 0 || body[0] != (byte)'{')
            return body;
        using var output = new MemoryStream();
        // Фреймов в потоке несколько (по чанку на Send) — топ-уровень не один.
        var reader = new Utf8JsonReader(body, new JsonReaderOptions { AllowMultipleValues = true });
        while (reader.Read())
        {
            if (reader.TokenType != JsonTokenType.StartObject)
                continue;
            using var frame = JsonDocument.ParseValue(ref reader);
            var blob = frame.RootElement.GetProperty("result").GetProperty("blob").GetString();
            output.Write(Convert.FromBase64String(blob!));
        }

        return output.ToArray();
    }

    // maintenance status — всегда без аутентификации (arch/etcdnode/10-etcd-auth.md
    // §2): etcd v3.5.21 не требует auth для /v3/maintenance/status; токен не
    // запрашивается (/v3/auth/authenticate не вызывается) и Authorization не
    // отправляется даже при заданных кредах.
    public async Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
    {
        var result = await Result<StatusResponse>.FromAsync(
            async () => await SendAnonymousAsync<StatusResponse>(
                endpoint, "/v3/maintenance/status", new { }, ct));
        return result.Map(r => new EtcdStatusPayload(
            r.Version, r.DbSize, r.Leader, r.RaftIndex, r.RaftTerm, r.Header?.Revision));
    }

    public async Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
    {
        var result = await Result<MemberListResponse>.FromAsync(
            async () => await PostAsync<MemberListResponse>(endpoint, "/v3/cluster/member/list", new { }, ct));
        return result.Map(r => (IReadOnlyList<EtcdMember>)(r.Members ?? [])
            .Select(m => new EtcdMember(m.Id, m.Name, m.PeerUrls ?? [], m.ClientUrls ?? [], m.IsLearner))
            .ToList());
    }

    public async Task<Result<EtcdMember>> MemberAddAsync(
        string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
    {
        // Имя managed-узла передаётся полем name только при непустом значении
        // (arch/etcdnode/04-placement.md §2.1, 05-membership.md §2).
        object body = name is { Length: > 0 }
            ? new { peerURLs = peerUrls, isLearner, name }
            : new { peerURLs = peerUrls, isLearner };
        var result = await Result<MemberAddResponse>.FromAsync(
            async () => await PostAsync<MemberAddResponse>(endpoint, "/v3/cluster/member/add", body, ct));
        // Добавленный член — поле "member" (порядок "members" в ответе
        // недетерминирован: etcd может вернуть его и не первым).
        return result.Bind(r =>
        {
            var added = r.Member ?? (r.Members ?? []).FirstOrDefault();
            return added is { }
                ? Result<EtcdMember>.Success(new EtcdMember(
                    added.Id, added.Name, added.PeerUrls ?? [], added.ClientUrls ?? [], added.IsLearner))
                : Result<EtcdMember>.Failed(new EtcdHttpException(
                    endpoint, 500, "member/add response has no added member"));
        });
    }

    public async Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
    {
        var body = new { ID = memberId };
        return await Result.FromAsync(
            async () => await PostAsync<RemoveMemberResponse>(endpoint, "/v3/cluster/member/remove", body, ct));
    }

    public async Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
    {
        var body = new { ID = memberId };
        return await Result.FromAsync(
            async () => await PostAsync<PromoteMemberResponse>(endpoint, "/v3/cluster/member/promote", body, ct));
    }

    public async Task<Result> MoveLeaderAsync(string endpoint, ulong targetMemberId, CancellationToken ct)
    {
        // etcd 3.5 protojson: targetID — uint64 строкой; путь grpc-gateway —
        // /v3/maintenance/transfer-leadership (тот же maintenance-сервис, что status/snapshot).
        var body = new { targetID = targetMemberId.ToString(System.Globalization.CultureInfo.InvariantCulture) };
        return await Result.FromAsync(
            async () => await PostAsync<TransferLeaderResponse>(
                endpoint, "/v3/maintenance/transfer-leadership", body, ct));
    }

    public async Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
    {
        var result = await Result<AlarmResponse>.FromAsync(
            async () => await PostAsync<AlarmResponse>(endpoint, "/v3/maintenance/alarm", new { }, ct));
        return result.Map(r => (IReadOnlyList<EtcdAlarm>)(r.Alarms ?? [])
            .Select(a => new EtcdAlarm(a.MemberId, a.Type))
            .ToList());
    }

    public async Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
    {
        var body = new { revision };
        return await Result.FromAsync(
            async () => await PostAsync<CompactionResponse>(endpoint, "/v3/kv/compaction", body, ct));
    }

    public async Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
    {
        return await Result.FromAsync(
            async () => await PostAsync<DefragmentResponse>(endpoint, "/v3/maintenance/defragment", new { }, ct));
    }

    // --- Auth-операции etcd (10-etcd-auth.md §6; процесс g BOOTSTRAP_AUTH) ---
    // Пароль не логируется и не возвращается: в исключениях EtcdHttpException
    // содержит только ответ etcd (пароль в ответе не присутствует).

    // POST /v3/auth/user/add — создание учётной записи. Повторное создание
    // существующей — идемпотентный успех («user name already exists», 10 §6).
    public async Task<Result> AuthUserAddAsync(string endpoint, string user, string password, CancellationToken ct)
    {
        return await Result.FromAsync(async () =>
        {
            try
            {
                await PostAsync<AuthOperationResponse>(
                    endpoint, "/v3/auth/user/add", new { name = user, password }, ct);
            }
            catch (EtcdHttpException e) when (e.IsUserAlreadyExists)
            {
                // Учётка уже создана — идемпотентный успех.
            }
        });
    }

    // POST /v3/auth/user/grant — выдача роли (роль root предопределена etcd).
    // Повторная выдача etcd игнорирует (успех); «role already exists» — на всякий
    // случай — идемпотентный успех. Путь — /v3/auth/user/grant (факт v3.5.21).
    public async Task<Result> AuthUserGrantRoleAsync(string endpoint, string user, string role, CancellationToken ct)
    {
        return await Result.FromAsync(async () =>
        {
            try
            {
                await PostAsync<AuthOperationResponse>(
                    endpoint, "/v3/auth/user/grant", new { role, user }, ct);
            }
            catch (EtcdHttpException e) when (e.IsRoleAlreadyExists)
            {
                // Роль уже выдана — идемпотентный успех.
            }
        });
    }

    // POST /v3/auth/enable — включение аутентификации. Повторное включение при
    // уже включённом auth — идемпотентный успех (10 §6): etcd v3.5.21 отвечает
    // 200; запасная ветка «auth already enabled» — defensive (IsAuthAlreadyEnabled).
    public async Task<Result> AuthEnableAsync(string endpoint, CancellationToken ct)
    {
        return await Result.FromAsync(async () =>
        {
            try
            {
                await PostAsync<AuthOperationResponse>(endpoint, "/v3/auth/enable", new { }, ct);
            }
            catch (EtcdHttpException e) when (e.IsAuthAlreadyEnabled)
            {
                // auth уже включён — идемпотентный успех.
            }
        });
    }

    // POST /v3/auth/status — состояние аутентификации. Поле enabled отсутствует
    // при false (protojson пропускает default) → false.
    public async Task<Result<EtcdAuthStatus>> AuthStatusAsync(string endpoint, CancellationToken ct)
    {
        var result = await Result<AuthStatusResponse>.FromAsync(
            async () => await PostAsync<AuthStatusResponse>(endpoint, "/v3/auth/status", new { }, ct));
        return result.Map(r => new EtcdAuthStatus(r.Enabled));
    }

    // Compare → protojson: target (enum: VERSION=0, MOD=2, VALUE=3), result (EQUAL=0/GREATER=1),
    // поле сравнения = цели (version/mod_revision/value).
    private static Dictionary<string, object> CompareToDto(TxnCompare c)
    {
        var dto = new Dictionary<string, object>
        {
            ["key"] = ToB64(c.Key),
            ["target"] = c.Target switch
            {
                TxnTarget.Version => 0,
                TxnTarget.ModRevision => 2,
                TxnTarget.Value => 3,
                _ => throw new InvalidOperationException($"unsupported txn-compare target: {c.Target}"),
            },
            ["result"] = c.Pred == TxnPredicate.Greater ? 1 : 0,
        };
        switch (c.Target)
        {
            case TxnTarget.Version:
                dto["version"] = c.Num;
                break;
            case TxnTarget.ModRevision:
                dto["mod_revision"] = c.Num;
                break;
            case TxnTarget.Value:
                dto["value"] = ToB64(c.Arg);
                break;
            default:
                throw new InvalidOperationException($"unsupported txn-compare target: {c.Target}");
        }

        return dto;
    }

    // Операция ветки txn → request_put / request_delete_range.
    private static Dictionary<string, object> OpToDto(TxnOp op) => op switch
    {
        TxnOp.Put p => new Dictionary<string, object>
        {
            ["request_put"] = p.Lease is { } lease
                ? new Dictionary<string, object>
                {
                    ["key"] = ToB64(p.Key), ["value"] = ToB64(p.Value), ["lease"] = lease,
                }
                : new Dictionary<string, object> { ["key"] = ToB64(p.Key), ["value"] = ToB64(p.Value) },
        },
        TxnOp.Delete d => new Dictionary<string, object>
        {
            ["request_delete_range"] = d.Prefix
                ? new Dictionary<string, object> { ["key"] = ToB64(d.Key), ["range_end"] = ToB64(PrefixEnd(d.Key)) }
                : new Dictionary<string, object> { ["key"] = ToB64(d.Key) },
        },
        _ => throw new InvalidOperationException($"unknown txn operation: {op}"),
    };

    // POST с аутентификацией: при установленных кредах — токен (кэш; обновление при
    // stale-token-ошибке ответа и один повтор). Без кредов — прежнее поведение.
    private async Task<T> PostAsync<T>(string endpoint, string path, object body, CancellationToken ct)
    {
        if (credentials is not { HasValue: true })
            return await SendOnceAsync<T>(endpoint, path, body, ct);

        await EnsureAuthenticatedAsync(endpoint, ct);
        try
        {
            return await SendOnceAsync<T>(endpoint, path, body, ct);
        }
        catch (EtcdHttpException e) when (e.IsStaleTokenError)
        {
            // Токен устарел (перезапуск etcd / истечение): пересоздать и повторить один раз.
            _tokens.TryRemove(endpoint, out _);
            await EnsureAuthenticatedAsync(endpoint, ct);
            return await SendOnceAsync<T>(endpoint, path, body, ct);
        }
    }

    // Единичный POST /v3/*: тело — JSON (runtime-тип body), токен — заголовком
    // «Authorization» (БЕЗ Bearer — факт etcd v3.5.21, см. комментарий класса).
    private async Task<T> SendOnceAsync<T>(string endpoint, string path, object body, CancellationToken ct)
        => await SendCoreAsync<T>(endpoint, path, body, TokenFor(endpoint), ct);

    // Анонимный POST /v3/* (maintenance status, 10 §2): заголовок Authorization
    // не добавляется никогда — даже если для endpoint уже закэширован токен.
    private async Task<T> SendAnonymousAsync<T>(string endpoint, string path, object body, CancellationToken ct)
        => await SendCoreAsync<T>(endpoint, path, body, null, ct);

    private async Task<T> SendCoreAsync<T>(
        string endpoint, string path, object body, string? token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint + path)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(body, body.GetType(), Json),
                Encoding.UTF8,
                "application/json"),
        };
        if (token is not null)
            request.Headers.TryAddWithoutValidation("Authorization", token);

        using var response = await httpClient.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
        {
            // null-safe: отдельные серверы/заглушки присылают ответ без тела (Content = null)
            var errorBody = response.Content is null
                ? string.Empty
                : await response.Content.ReadAsStringAsync(ct);
            throw new EtcdHttpException(endpoint, (int)response.StatusCode, errorBody);
        }

        return await response.Content.ReadFromJsonAsync<T>(Json, ct)
            ?? throw new EtcdHttpException(endpoint, (int)response.StatusCode, "empty response");
    }

    // Токен под замком: при кредах и отсутствующем токене — аутентификация.
    private async Task EnsureAuthenticatedAsync(string endpoint, CancellationToken ct)
    {
        if (credentials is not { HasValue: true })
            return;
        if (_tokens.ContainsKey(endpoint))
            return;

        var gate = _authGates.GetOrAdd(endpoint, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            if (_tokens.ContainsKey(endpoint))
                return; // другой поток уже аутентифицировал
            await AuthenticateAsync(endpoint, ct);
        }
        finally
        {
            gate.Release();
        }
    }

    // POST /v3/auth/authenticate → токен в кэш. Пароль — только в теле запроса,
    // в исключениях/строках не появляется (ответ его не содержит). При выключенном
    // auth etcd («authentication is not enabled») — токен не нужен: запросы идут
    // без него (auth могут включить позже — повторная аутентификация на следующем
    // запросе; окно короткое: бутстрап seed). Аутентификация выполняется только
    // для вызовов, которым нужен токен, и только к voter-endpoint'ам; maintenance
    // status идёт анонимным путём (10 §2). Отказ learner-endpoint'а (503 «rpc not
    // supported for learner») здесь не обходится — ошибка возвращается вызывающему.
    private async Task AuthenticateAsync(string endpoint, CancellationToken ct)
    {
        if (!credentials!.TryGet(out var user, out var password))
            return;

        AuthenticateResponse response;
        try
        {
            response = await SendOnceAsync<AuthenticateResponse>(
                endpoint, "/v3/auth/authenticate", new { name = user, password }, ct);
        }
        catch (EtcdHttpException e) when (e.IsAuthNotEnabled)
        {
            return;
        }

        if (response.Token is not { Length: > 0 } token)
            throw new EtcdHttpException(endpoint, 500, "authenticate response has no token");
        _tokens[endpoint] = token;
    }

    private static string ToB64(string value)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    private static string FromB64(string value)
        => Encoding.UTF8.GetString(Convert.FromBase64String(value));

    // range_end по префиксу: последний байт +1; переполнение 0xFF переносится влево.
    private static string PrefixEnd(string prefix)
    {
        var bytes = Encoding.UTF8.GetBytes(prefix);
        for (var i = bytes.Length - 1; i >= 0; i--)
        {
            if (bytes[i] != 0xFF)
            {
                bytes[i]++;
                return Encoding.UTF8.GetString(bytes[..(i + 1)]);
            }
        }

        return string.Empty; // префикс целиком из 0xFF: пустой range_end = «до конца»
    }

    // DTO ответов: имена полей по фактическим proto-именам etcd 3.5.
    private sealed class RangeResponse
    {
        [JsonPropertyName("kvs")]
        public List<RangeKv>? Kvs { get; set; }
    }

    private sealed class RangeKv
    {
        [JsonPropertyName("key")]
        public string Key { get; set; } = "";

        [JsonPropertyName("value")]
        public string Value { get; set; } = "";

        [JsonPropertyName("mod_revision")]
        public ulong ModRevision { get; set; }

        [JsonPropertyName("version")]
        public ulong Version { get; set; }
    }

    private sealed class PutResponse
    {
        [JsonPropertyName("header")]
        public object? Header { get; set; }
    }

    private sealed class DeleteResponse
    {
        [JsonPropertyName("deleted")]
        public long Deleted { get; set; }
    }

    private sealed class TxnResponse
    {
        [JsonPropertyName("succeeded")]
        public bool Succeeded { get; set; }
    }

    private sealed class LeaseGrantResponse
    {
        [JsonPropertyName("ID")]
        public long Id { get; set; }
    }

    private sealed class LeaseRevokeResponse
    {
        [JsonPropertyName("header")]
        public object? Header { get; set; }
    }

    private sealed class LeaseKeepaliveResponse
    {
        [JsonPropertyName("result")]
        public LeaseKeepaliveResult? Result { get; set; }
    }

    private sealed class LeaseKeepaliveResult
    {
        // protojson int64 — decimal-строка ("15"); числовой long не парсится.
        [JsonPropertyName("TTL")]
        public string? Ttl { get; set; }
    }

    private sealed class StatusResponse
    {
        [JsonPropertyName("header")]
        public StatusHeader? Header { get; set; }

        [JsonPropertyName("version")]
        public string? Version { get; set; }

        [JsonPropertyName("dbSize")]
        public long? DbSize { get; set; }

        [JsonPropertyName("leader")]
        public ulong? Leader { get; set; }

        [JsonPropertyName("raftIndex")]
        public ulong? RaftIndex { get; set; }

        [JsonPropertyName("raftTerm")]
        public ulong? RaftTerm { get; set; }
    }

    private sealed class MemberListResponse
    {
        [JsonPropertyName("members")]
        public List<MemberDto>? Members { get; set; }
    }

    private sealed class MemberAddResponse
    {
        // Добавленный член — авторитетное поле ответа member/add.
        [JsonPropertyName("member")]
        public MemberDto? Member { get; set; }

        [JsonPropertyName("members")]
        public List<MemberDto>? Members { get; set; }
    }

    private sealed class RemoveMemberResponse
    {
        [JsonPropertyName("header")]
        public object? Header { get; set; }
    }

    private sealed class PromoteMemberResponse
    {
        [JsonPropertyName("header")]
        public object? Header { get; set; }
    }

    private sealed class MemberDto
    {
        [JsonPropertyName("ID")]
        public ulong Id { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("peerURLs")]
        public List<string>? PeerUrls { get; set; }

        [JsonPropertyName("clientURLs")]
        public List<string>? ClientUrls { get; set; }

        [JsonPropertyName("isLearner")]
        public bool IsLearner { get; set; }
    }

    private sealed class AlarmResponse
    {
        [JsonPropertyName("alarms")]
        public List<AlarmDto>? Alarms { get; set; }
    }

    private sealed class AlarmDto
    {
        [JsonPropertyName("memberID")]
        public ulong MemberId { get; set; }

        [JsonPropertyName("alarm")]
        public EtcdAlarmType Type { get; set; }
    }

    private sealed class StatusHeader
    {
        // int64 в protojson → decimal-строка; AllowReadingFromString читает как long.
        [JsonPropertyName("revision")]
        public ulong Revision { get; set; }
    }

    private sealed class CompactionResponse
    {
        [JsonPropertyName("header")]
        public object? Header { get; set; }
    }

    private sealed class DefragmentResponse
    {
        [JsonPropertyName("header")]
        public object? Header { get; set; }
    }

    private sealed class TransferLeaderResponse
    {
        [JsonPropertyName("header")]
        public object? Header { get; set; }
    }

    // Ответ /v3/auth/authenticate: токен (simple-token etcd 3.5).
    private sealed class AuthenticateResponse
    {
        [JsonPropertyName("token")]
        public string? Token { get; set; }
    }

    // Ответ /v3/auth/status: enabled отсутствует при false (protojson default).
    private sealed class AuthStatusResponse
    {
        [JsonPropertyName("enabled")]
        public bool Enabled { get; set; }
    }

    // Ответ auth-операций (user/add, user/grant, enable): только header.
    private sealed class AuthOperationResponse
    {
        [JsonPropertyName("header")]
        public object? Header { get; set; }
    }
}
