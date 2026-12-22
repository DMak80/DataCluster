using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.Shared.Etcd.Client;
using Xunit;

namespace DataCluster.Shared.Etcd.UnitTests.Client;

// Аутентификация gateway (10-etcd-auth.md; процесс g): токен из
// /v3/auth/authenticate передаётся заголовком «Authorization» БЕЗ Bearer (факт
// etcd v3.5.21 — план §7 п.1); без кредов поведение прежнее; refresh при
// stale-token; auth-операции идемпотентны; пароля нет в строках/исключениях.
public sealed class EtcdGatewayAuthTests
{
    // Управляемый транспорт: перехватывает path/заголовок Authorization/тело и
    // отвечает заготовленным ответом (решает responder по запросу).
    private sealed class FakeHandler(Func<HttpRequestMessage, string, (int Code, string Body)> responder) : HttpMessageHandler
    {
        public readonly List<(string Host, string Path, string? Auth, string Body)> Requests = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(ct);
            request.Headers.TryGetValues("Authorization", out var values);
            var auth = values is null ? null : string.Join(",", values);
            var host = request.RequestUri!.Host;
            var path = request.RequestUri!.AbsolutePath;
            Requests.Add((host, path, auth, body));
            var (code, respBody) = responder(request, body);
            return new HttpResponseMessage((HttpStatusCode)code)
            {
                Content = new StringContent(respBody, Encoding.UTF8, "application/json"),
            };
        }
    }

    private const string Endpoint = "http://etcd:2379";

    private static EtcdCredentialStore Store(string user = "root", string password = "s3cret")
    {
        var store = new EtcdCredentialStore();
        store.Set(user, password);
        return store;
    }

    private static EtcdGateway NewGateway(FakeHandler handler, EtcdCredentialStore? credentials = null)
        => new(new HttpClient(handler), credentials);

    [Fact]
    public async Task Credentials_Present_AuthenticateCalled_TokenSentInAuthorizationHeader()
    {
        // Arrange — authenticate отдаёт токен; range успешен.
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v3/auth/authenticate" => (200, """{"header":{},"token":"tok123"}"""),
            "/v3/kv/range" => (200, """{"kvs":[]}"""),
            _ => (404, "{}"),
        });
        var gateway = NewGateway(handler, Store());

        // Act
        var result = await gateway.RangeAsync(Endpoint, "/a/", CancellationToken.None);

        // Assert — успех; authenticate вызван с кредами; range нёс токен в Authorization.
        result.IsSuccess.Should().BeTrue();
        var authenticate = handler.Requests.Should().Contain(r => r.Path == "/v3/auth/authenticate").Subject;
        var authBody = JsonDocument.Parse(authenticate.Body).RootElement;
        authBody.GetProperty("name").GetString().Should().Be("root");
        authBody.GetProperty("password").GetString().Should().Be("s3cret");

        var range = handler.Requests.Should().Contain(r => r.Path == "/v3/kv/range").Subject;
        range.Auth.Should().Be("tok123");
    }

    [Fact]
    public async Task Credentials_Absent_NoAuthenticate_NoToken_LegacyBehaviour()
    {
        // Arrange — gateway без кредов (прежнее поведение).
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v3/kv/range" => (200, """{"kvs":[]}"""),
            _ => (404, "{}"),
        });
        var gateway = NewGateway(handler); // credentials = null

        // Act
        var result = await gateway.RangeAsync(Endpoint, "/a/", CancellationToken.None);

        // Assert — успех; authenticate НЕ вызывался; запрос без заголовка Authorization.
        result.IsSuccess.Should().BeTrue();
        handler.Requests.Should().OnlyContain(r => r.Path == "/v3/kv/range");
        handler.Requests.Should().OnlyContain(r => r.Auth == null);
    }

    [Fact]
    public async Task Credentials_Present_AuthNotEnabled_RequestProceedsWithoutToken()
    {
        // Arrange — стор заполнен, но auth на etcd выключен (окно бутстрапа seed):
        // authenticate → «authentication is not enabled»; запрос идёт без токена.
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v3/auth/authenticate" => (400, """{"error":"etcdserver: authentication is not enabled","code":9}"""),
            "/v3/kv/range" => (200, """{"kvs":[]}"""),
            _ => (404, "{}"),
        });
        var gateway = NewGateway(handler, Store());

        // Act
        var result = await gateway.RangeAsync(Endpoint, "/a/", CancellationToken.None);

        // Assert — успех; range без заголовка Authorization (auth выключен — токен не нужен).
        result.IsSuccess.Should().BeTrue();
        var range = handler.Requests.Should().Contain(r => r.Path == "/v3/kv/range").Subject;
        range.Auth.Should().BeNull();
    }

    [Fact]
    public async Task StaleToken_RefreshedOnInvalidAuthToken_RetrySucceeds()
    {
        // Arrange — первый токен «old» протух: range с ним → 401 invalid auth token;
        // повторная аутентификация отдаёт «new»; повторный range успешен.
        var authCalls = 0;
        var handler = new FakeHandler((req, _) =>
        {
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/v3/auth/authenticate")
            {
                authCalls++;
                return (200, authCalls == 1 ? """{"header":{},"token":"old"}""" : """{"header":{},"token":"new"}""");
            }

            if (path == "/v3/kv/range")
            {
                req.Headers.TryGetValues("Authorization", out var values);
                var auth = values is null ? null : string.Join(",", values);
                return auth == "old"
                    ? (401, """{"error":"etcdserver: invalid auth token","code":16}""")
                    : (200, """{"kvs":[]}""");
            }

            return (404, "{}");
        });
        var gateway = NewGateway(handler, Store());

        // Act
        var result = await gateway.RangeAsync(Endpoint, "/a/", CancellationToken.None);

        // Assert — успех после refresh; authenticate вызван дважды; финальный range с «new».
        result.IsSuccess.Should().BeTrue();
        authCalls.Should().Be(2);
        var ranges = handler.Requests.Where(r => r.Path == "/v3/kv/range").ToList();
        ranges.Should().HaveCount(2);
        ranges[0].Auth.Should().Be("old");
        ranges[1].Auth.Should().Be("new");
    }

    [Fact]
    public async Task AuthUserAdd_SendsNameAndPassword_ToCorrectPath()
    {
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v3/auth/user/add" => (200, """{"header":{}}"""),
            _ => (404, "{}"),
        });
        var gateway = NewGateway(handler);

        var result = await gateway.AuthUserAddAsync(Endpoint, "etcdnode", "s3cret", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var request = handler.Requests.Should().Contain(r => r.Path == "/v3/auth/user/add").Subject;
        var body = JsonDocument.Parse(request.Body).RootElement;
        body.GetProperty("name").GetString().Should().Be("etcdnode");
        body.GetProperty("password").GetString().Should().Be("s3cret");
    }

    [Fact]
    public async Task AuthUserAdd_DuplicateAlreadyExists_IdempotentSuccess()
    {
        // Повторное создание существующей учётки — идемпотентный успех (10 §6).
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v3/auth/user/add" => (400, """{"error":"etcdserver: user name already exists","code":9}"""),
            _ => (404, "{}"),
        });
        var gateway = NewGateway(handler);

        var result = await gateway.AuthUserAddAsync(Endpoint, "etcdnode", "s3cret", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task AuthUserGrantRole_UsesGrantPath_NotGrantRole()
    {
        // Факт etcd v3.5.21: путь /v3/auth/user/grant (плановый grant-role → 404).
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v3/auth/user/grant" => (200, """{"header":{}}"""),
            _ => (404, """{"error":"not found"}"""),
        });
        var gateway = NewGateway(handler);

        var result = await gateway.AuthUserGrantRoleAsync(Endpoint, "etcdnode", "root", CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var request = handler.Requests.Should().Contain(r => r.Path == "/v3/auth/user/grant").Subject;
        var body = JsonDocument.Parse(request.Body).RootElement;
        body.GetProperty("role").GetString().Should().Be("root");
        body.GetProperty("user").GetString().Should().Be("etcdnode");
    }

    [Fact]
    public async Task AuthEnable_Repeat_Returns200_Idempotent()
    {
        // Факт etcd v3.5.21 (зонд probe-etcd-token3.log): повторный
        // /v3/auth/enable с валидным токеном отвечает 200 — идемпотентный успех.
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v3/auth/enable" => (200, """{"header":{}}"""),
            _ => (404, "{}"),
        });
        var gateway = NewGateway(handler);

        var first = await gateway.AuthEnableAsync(Endpoint, CancellationToken.None);
        var second = await gateway.AuthEnableAsync(Endpoint, CancellationToken.None);

        first.IsSuccess.Should().BeTrue();
        second.IsSuccess.Should().BeTrue("повтор /v3/auth/enable — 200, идемпотентный успех");
        handler.Requests.Should().HaveCount(2).And.OnlyContain(r => r.Path == "/v3/auth/enable");
    }

    [Fact]
    public async Task AuthEnable_DefensiveFallback_AuthAlreadyEnabledText_IdempotentSuccess()
    {
        // Defensive-ветка: фактический etcd v3.5.21 так не отвечает (повтор → 200),
        // запасной обработчик нестандартного ответа «auth already enabled».
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v3/auth/enable" => (400, """{"error":"etcdserver: auth already enabled","code":9}"""),
            _ => (404, "{}"),
        });
        var gateway = NewGateway(handler);

        var result = await gateway.AuthEnableAsync(Endpoint, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        new EtcdHttpException(Endpoint, 400, """{"error":"etcdserver: auth already enabled","code":9}""")
            .IsAuthAlreadyEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task AuthStatus_ParsesEnabled_Flag()
    {
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v3/auth/status" => (200, """{"header":{},"enabled":true,"authRevision":"5"}"""),
            _ => (404, "{}"),
        });
        var gateway = NewGateway(handler);

        var result = await gateway.AuthStatusAsync(Endpoint, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Enabled.Should().BeTrue();
    }

    [Fact]
    public async Task AuthStatus_EnabledFieldAbsent_MapsToFalse()
    {
        // protojson пропускает default: при auth выключен поле enabled отсутствует.
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v3/auth/status" => (200, """{"header":{},"authRevision":"1"}"""),
            _ => (404, "{}"),
        });
        var gateway = NewGateway(handler);

        var result = await gateway.AuthStatusAsync(Endpoint, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.Enabled.Should().BeFalse();
    }

    [Fact]
    public void IsAuthError_MatchesActualEtcdV3521Texts()
    {
        // Фактические тексты etcd v3.5.21 (план §7 п.1 — фиксация выбора).
        new EtcdHttpException(Endpoint, 400, """{"error":"etcdserver: user name is empty","code":3}""")
            .IsAuthError.Should().BeTrue();
        new EtcdHttpException(Endpoint, 400, """{"error":"etcdserver: authentication is not enabled","code":9}""")
            .IsAuthError.Should().BeTrue();
        new EtcdHttpException(Endpoint, 400, """{"error":"etcdserver: user name already exists","code":9}""")
            .IsAuthError.Should().BeTrue();
        new EtcdHttpException(Endpoint, 400, """{"error":"etcdserver: authentication failed, invalid user ID or password","code":3}""")
            .IsAuthError.Should().BeTrue();
        new EtcdHttpException(Endpoint, 401, """{"error":"etcdserver: invalid auth token","code":16}""")
            .IsAuthError.Should().BeTrue();

        // Чужая ошибка — не auth.
        new EtcdHttpException(Endpoint, 500, """{"error":"etcdserver: mvcc: database space exceeded","code":11}""")
            .IsAuthError.Should().BeFalse();
    }

    [Fact]
    public void IsLearnerUnsupported_MatchesActualEtcdV3521Response_AndIsNotAuthError()
    {
        // Managed-член до promote — learner: клиентский KV-RPC получает 503
        // «rpc not supported for learner» (code 14); это НЕ auth-ошибка
        // (arch/etcdnode/05-membership.md §2): AUTH_PROBE не должен переходить
        // в ETCD_AUTH_ENABLED на learner-503.
        var learner = new EtcdHttpException(
            Endpoint, 503, """{"error":"etcdserver: rpc not supported for learner","code":14}""");
        learner.IsLearnerUnsupported.Should().BeTrue();
        learner.IsAuthError.Should().BeFalse();

        // Только фактический ответ learner: иной 503 или другой код — не learner.
        new EtcdHttpException(Endpoint, 503, """{"error":"etcdserver: request timed out","code":14}""")
            .IsLearnerUnsupported.Should().BeFalse();
        new EtcdHttpException(Endpoint, 500, """{"error":"etcdserver: rpc not supported for learner","code":14}""")
            .IsLearnerUnsupported.Should().BeFalse();
    }

    [Fact]
    public async Task Snapshot_WithCredentials_SendsTokenHeader()
    {
        // Слепок (/v3/maintenance/snapshot) при кредах несёт токен заголовком.
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v3/auth/authenticate" => (200, """{"header":{},"token":"snap-tok"}"""),
            "/v3/maintenance/snapshot" => (200, """{"result":{"blob":"ARosAA=="}}"""),
            _ => (404, "{}"),
        });
        var gateway = NewGateway(handler, Store());

        var result = await gateway.SnapshotSaveAsync(Endpoint, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        var snapshot = handler.Requests.Should().Contain(r => r.Path == "/v3/maintenance/snapshot").Subject;
        snapshot.Auth.Should().Be("snap-tok");
    }

    [Fact]
    public async Task PerEndpointTokens_TwoEndpoints_EachAuthenticatedOwnToken_StaleOneDoesNotResetOther()
    {
        // Токен — у члена etcd, к которому идёт запрос (простой токен v3.5.21):
        // каждый endpoint аутентифицируется своим токеном; stale-token одного
        // endpoint не сбрасывает кэш токена другого.
        const string endpointA = "http://etcd-a:2379";
        const string endpointB = "http://etcd-b:2379";
        var authCallsA = 0;
        var authCallsB = 0;
        var handler = new FakeHandler((req, _) =>
        {
            var host = req.RequestUri!.Host;
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/v3/auth/authenticate")
            {
                if (host == "etcd-a")
                {
                    authCallsA++;
                    return (200, authCallsA == 1
                        ? """{"header":{},"token":"tok-a1"}"""
                        : """{"header":{},"token":"tok-a2"}""");
                }
                if (host == "etcd-b")
                {
                    authCallsB++;
                    return (200, """{"header":{},"token":"tok-b1"}""");
                }
                return (404, "{}");
            }

            if (path == "/v3/kv/range")
            {
                req.Headers.TryGetValues("Authorization", out var values);
                var auth = values is null ? null : string.Join(",", values);
                if (host == "etcd-a")
                    return auth == "tok-a2"
                        ? (200, """{"kvs":[]}""")
                        : (401, """{"error":"etcdserver: invalid auth token","code":16}""");
                if (host == "etcd-b")
                    return auth == "tok-b1"
                        ? (200, """{"kvs":[]}""")
                        : (401, """{"error":"etcdserver: invalid auth token","code":16}""");
                return (404, "{}");
            }

            return (404, "{}");
        });
        var gateway = NewGateway(handler, Store());

        // A: первый токен tok-a1 отвергнут (401) → refresh своим токеном tok-a2 → повтор успешен.
        (await gateway.RangeAsync(endpointA, "/a/", CancellationToken.None)).IsSuccess.Should().BeTrue();
        // B: свой токен tok-b1 у своего endpoint; повтор B и повтор A берут кэш своих endpoint.
        (await gateway.RangeAsync(endpointB, "/b/", CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await gateway.RangeAsync(endpointB, "/b/", CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await gateway.RangeAsync(endpointA, "/a/", CancellationToken.None)).IsSuccess.Should().BeTrue();

        authCallsA.Should().Be(2, "A аутентифицирован своим токеном и обновлён при stale-token");
        authCallsB.Should().Be(1, "B аутентифицирован один раз своим токеном; stale-token A не сбросил токен B");
        var ranges = handler.Requests.Where(r => r.Path == "/v3/kv/range").ToList();
        ranges.Should().HaveCount(5); // A: tok-a1 (401) → tok-a2; B×2: tok-b1; A: tok-a2 из кэша
        ranges.Where(r => r.Host == "etcd-a").Select(r => r.Auth)
            .Should().Equal("tok-a1", "tok-a2", "tok-a2");
        ranges.Where(r => r.Host == "etcd-b").Select(r => r.Auth)
            .Should().Equal("tok-b1", "tok-b1");
    }

    [Fact]
    public async Task Snapshot_WithCredentials_UsesAndRefreshesTokenOfItsOwnEndpoint()
    {
        // Слепок несёт токен своего endpoint; stale-token слепка обновляет только
        // токен этого endpoint и не сбрасывает кэш другого члена.
        const string endpointA = "http://etcd-a:2379";
        const string endpointB = "http://etcd-b:2379";
        var authCallsA = 0;
        var authCallsB = 0;
        var handler = new FakeHandler((req, _) =>
        {
            var host = req.RequestUri!.Host;
            var path = req.RequestUri!.AbsolutePath;
            if (path == "/v3/auth/authenticate")
            {
                if (host == "etcd-a")
                {
                    authCallsA++;
                    return (200, """{"header":{},"token":"tok-a"}""");
                }
                if (host == "etcd-b")
                {
                    authCallsB++;
                    return (200, authCallsB == 1
                        ? """{"header":{},"token":"tok-b1"}"""
                        : """{"header":{},"token":"tok-b2"}""");
                }
                return (404, "{}");
            }
            if (path == "/v3/kv/range")
                return (200, """{"kvs":[]}""");
            if (path == "/v3/maintenance/snapshot")
            {
                req.Headers.TryGetValues("Authorization", out var values);
                var auth = values is null ? null : string.Join(",", values);
                return auth == "tok-b2"
                    ? (200, """{"result":{"blob":"ARosAA=="}}""")
                    : (401, """{"error":"etcdserver: invalid auth token","code":16}""");
            }
            return (404, "{}");
        });
        var gateway = NewGateway(handler, Store());

        (await gateway.RangeAsync(endpointA, "/a/", CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await gateway.SnapshotSaveAsync(endpointB, CancellationToken.None)).IsSuccess.Should().BeTrue();
        (await gateway.RangeAsync(endpointA, "/a/", CancellationToken.None)).IsSuccess.Should().BeTrue();

        authCallsA.Should().Be(1, "токен endpoint A не сброшен stale-token-повтором слепка endpoint B");
        authCallsB.Should().Be(2, "слепок получил токен у своего endpoint и обновил его при stale-token");
        var snapshots = handler.Requests.Where(r => r.Path == "/v3/maintenance/snapshot").ToList();
        snapshots.Should().HaveCount(2);
        snapshots[0].Host.Should().Be("etcd-b");
        snapshots[0].Auth.Should().Be("tok-b1");
        snapshots[1].Host.Should().Be("etcd-b");
        snapshots[1].Auth.Should().Be("tok-b2");
        handler.Requests.Where(r => r.Path == "/v3/kv/range")
            .Should().OnlyContain(r => r.Host == "etcd-a" && r.Auth == "tok-a");
    }

    [Fact]
    public async Task MemberList_WithCredentials_AuthenticatesAndSendsTokenHeader()
    {
        // Member list — не исключение (10 §2): при кредах токен получается
        // через /v3/auth/authenticate и передаётся заголовком Authorization.
        // Токен из кэша не попадает в maintenance status (анонимный путь).
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v3/auth/authenticate" => (200, """{"header":{},"token":"members-tok"}"""),
            "/v3/cluster/member/list" => (200, """{"members":[{"ID":"1","name":"etcd","peerURLs":["http://etcd:2380"],"clientURLs":["http://etcd:2379"]}]}"""),
            "/v3/maintenance/status" => (200, """{"header":{"revision":"7"},"version":"3.5.21","leader":"1"}"""),
            _ => (404, "{}"),
        });
        var gateway = NewGateway(handler, Store());

        var list = await gateway.MemberListAsync(Endpoint, CancellationToken.None);
        var status = await gateway.StatusAsync(Endpoint, CancellationToken.None);

        list.IsSuccess.Should().BeTrue();
        list.Value.Should().ContainSingle().Which.Id.Should().Be(1);
        status.IsSuccess.Should().BeTrue();
        handler.Requests.Where(r => r.Path == "/v3/auth/authenticate").Should().ContainSingle();
        var listRequest = handler.Requests.Should().Contain(r => r.Path == "/v3/cluster/member/list").Subject;
        listRequest.Auth.Should().Be("members-tok");
        var statusRequest = handler.Requests.Should().Contain(r => r.Path == "/v3/maintenance/status").Subject;
        statusRequest.Auth.Should().BeNull("maintenance status не несёт Authorization даже при закэшированном токене");
    }

    [Fact]
    public async Task MemberList_WithCredentials_LearnerAuthenticate503_NotBypassed()
    {
        // Обход learner-503 в authenticate удалён: аутентификация выполняется
        // только для вызовов, которым нужен токен, и к voter-endpoint'ам;
        // status идёт анонимным путём. Отказ authenticate на learner-endpoint
        // (503 rpc not supported for learner) — ошибка вызова, без запроса
        // member list без токена.
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v3/auth/authenticate" => (503, """{"error":"etcdserver: rpc not supported for learner","code":14}"""),
            "/v3/cluster/member/list" => (200, """{"members":[]}"""),
            _ => (404, "{}"),
        });
        var gateway = NewGateway(handler, Store());

        var result = await gateway.MemberListAsync(Endpoint, CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().Contain("rpc not supported for learner");
        handler.Requests.Should().ContainSingle().Which.Path.Should().Be("/v3/auth/authenticate");
    }

    [Fact]
    public async Task Status_WithCredentials_DoesNotAuthenticate_NoAuthorizationHeader()
    {
        // arch/etcdnode/10-etcd-auth.md §2: maintenance status в etcd v3.5.21 не
        // требует аутентификации (authMaintenanceServer.Status пропускает запрос
        // без проверки) — gateway для StatusAsync не запрашивает токен и не
        // отправляет Authorization даже при заданных кредах.
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v3/maintenance/status" => (200, """{"header":{"revision":"7"},"version":"3.5.21","leader":"1"}"""),
            _ => (404, "{}"),
        });
        var gateway = NewGateway(handler, Store());

        var result = await gateway.StatusAsync(Endpoint, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.LeaderMemberId.Should().Be(1);
        result.Value.Revision.Should().Be(7);
        handler.Requests.Should().ContainSingle().Which.Path.Should().Be("/v3/maintenance/status");
        handler.Requests.Should().NotContain(r => r.Path == "/v3/auth/authenticate");
        handler.Requests.Single(r => r.Path == "/v3/maintenance/status")
            .Auth.Should().BeNull("maintenance status не несёт Authorization даже при заданных кредах");
    }

    [Fact]
    public async Task Password_NotPresentInExceptionMessages()
    {
        // Пароль не попадает в тексты исключений (10 §2): ошибка etcd содержит
        // только ответ сервера, пароль — лишь в теле запроса.
        var handler = new FakeHandler((req, _) => req.RequestUri!.AbsolutePath switch
        {
            "/v3/auth/authenticate" => (400, """{"error":"etcdserver: authentication failed, invalid user ID or password","code":3}"""),
            _ => (404, "{}"),
        });
        var gateway = NewGateway(handler, Store("etcdnode", "top-secret-pw"));

        var result = await gateway.RangeAsync(Endpoint, "/a/", CancellationToken.None);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().NotContain("top-secret-pw");
    }
}
