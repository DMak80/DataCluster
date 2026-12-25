using DataCluster.EtcdNode.App;
using DataCluster.EtcdNode.IntegrationTests.Docker;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using DataCluster.EtcdNode.Core.Docker.Drivers;
using DataCluster.Shared.Etcd.Client;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Api;

// WAF-хост EtcdNode с настоящим etcd (окружение фикстуры) и выключенными
// фоновыми циклами (порт S3ApiFactory): loops не нужны для API-мутаций.
// AllowInsecureHttp — env процесса (TestEnv), mTLS — MtlsApiTests на реальном сокете.
public class EtcdNodeApiFactory(Action<IServiceCollection>? decorate = null) : WebApplicationFactory<Program>
{
    // Endpoint фикстуры известен после старта etcd — WAF строит хост лениво
    // (первый CreateClient), поле читается в ConfigureWebHost к этому моменту.
    public string EtcdEndpoint { get; set; } = "http://localhost:1";

    // Пароль root тестового etcd (харнесс-роль seed): значение не логируется.
    public string EtcdRootPassword { get; set; } = EtcdMembershipEnvironment.TestPassword;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IHostedService>(); // циклы не стартуют
            // WAF-заглушка self-stop: не останавливать реальный контейнер; NodeStopProcess получает NoopSelfStop.
            services.RemoveAll<IContainerSelfStop>();
            services.AddSingleton<IContainerSelfStop>(new NoopSelfStop());
            services.RemoveAll<IEtcdGateway>();
            services.AddSingleton<IEtcdGateway>(_ =>
            {
                var credentials = new EtcdCredentialStore();
                credentials.Set("root", EtcdRootPassword);
                return new LocalhostRewritingGateway(
                    new EtcdGateway(new HttpClient { Timeout = TimeSpan.FromSeconds(7.5) }, credentials),
                    () => EtcdEndpoint);
            });
            decorate?.Invoke(services);
        });
    }
}

// WAF-заглушка self-stop: не останавливать реальный контейнер.
internal sealed class NoopSelfStop : IContainerSelfStop
{
    public Task<Result> StopSelfAsync(string nodeName, CancellationToken ct) => Task.FromResult(Result.Success());
}

// Декоратор: любой endpoint http://localhost:2379 перенаправляется на текущее
// значение EtcdEndpoint (например, «http://localhost:1» в кейсе 503 или
// динамический порт фикстуры), остальные endpoint'ы — без изменений.
internal sealed class LocalhostRewritingGateway(IEtcdGateway inner, Func<string> etcdEndpoint) : IEtcdGateway
{
    // Мутации (напр., txn PUT /api/etcd/config — 07-api.md §2 «Декларация
    // состава»; member-RPC — 05-membership.md §6) идут на клиентский URL
    // лидера etcd из member list: в WAF-хосте (вне docker-сети) и localhost, и
    // client URL etcd-seed рерайтятся на endpoint фикстуры.
    private string Rewrite(string endpoint)
        => endpoint.StartsWith("http://localhost:2379", StringComparison.Ordinal)
           || endpoint == "http://etcd-seed:2379"
            ? etcdEndpoint()
            : endpoint;

    public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
        => inner.RangeAsync(Rewrite(endpoint), prefix, ct);

    public Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
        => inner.GetAsync(Rewrite(endpoint), key, ct);

    public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
        => inner.PutAsync(Rewrite(endpoint), key, value, lease, ct);

    public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
        => inner.DeleteAsync(Rewrite(endpoint), keyOrPrefix, prefix, ct);

    public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
        => inner.TxnAsync(Rewrite(endpoint), req, ct);

    public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
        => inner.LeaseGrantAsync(Rewrite(endpoint), ttlSec, ct);

    public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
        => inner.LeaseRevokeAsync(Rewrite(endpoint), lease, ct);

    public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
        => inner.LeaseKeepaliveAsync(Rewrite(endpoint), lease, ct);

    public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
        => inner.SnapshotSaveAsync(Rewrite(endpoint), ct);

    public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
        => inner.StatusAsync(Rewrite(endpoint), ct);

    public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
        => inner.MemberListAsync(Rewrite(endpoint), ct);

    public Task<Result<EtcdMember>> MemberAddAsync(string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
        => inner.MemberAddAsync(Rewrite(endpoint), peerUrls, isLearner, name, ct);

    public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
        => inner.MemberRemoveAsync(Rewrite(endpoint), memberId, ct);

    public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
        => inner.MemberPromoteAsync(Rewrite(endpoint), memberId, ct);

    public Task<Result> MoveLeaderAsync(string endpoint, ulong targetMemberId, CancellationToken ct)
        => inner.MoveLeaderAsync(Rewrite(endpoint), targetMemberId, ct);

    public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
        => inner.AlarmAsync(Rewrite(endpoint), ct);

    public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
        => inner.CompactAsync(Rewrite(endpoint), revision, ct);

    public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
        => inner.DefragmentAsync(Rewrite(endpoint), ct);
}

// Collection-fixture API-тестов: один etcd + одна WAF-фабрика на Api-класс.
public sealed class EtcdApiFixture : IAsyncLifetime
{
    // EtcdMembershipEnvironment поднимает etcd с auth (харнесс-роль seed):
    // WAF-хост и его шлюз ходят с кредами root (тот же тестовый пароль).
    public EtcdMembershipEnvironment Env { get; } = new();

    public EtcdNodeApiFactory Factory { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await Env.InitializeAsync();
        Factory.EtcdEndpoint = Env.Endpoint;
    }

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        await Env.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class EtcdApiCollection : ICollectionFixture<EtcdApiFixture>
{
    public const string Name = "etcdnode-api";
}

// Гарантированный env WAF-хостов сборки (порт S3ApiFactory): Program.Main
// читает env ETCDNODE_* раньше слияния WAF-конфига — полный валидный набор
// обязан жить в env процесса.
internal static class TestEnv
{
    [System.Runtime.CompilerServices.ModuleInitializer]
    internal static void Set()
    {
        Environment.SetEnvironmentVariable("ETCDNODE_ROLE", "external");
        Environment.SetEnvironmentVariable("ETCDNODE_NODE_NAME", "waf-etcdnode");
        Environment.SetEnvironmentVariable("ETCDNODE_API_ADVERTISE_URL", "https://localhost:9997");
        Environment.SetEnvironmentVariable("ETCDNODE_API_TLS_ALLOW_INSECURE_HTTP", "true");
        Environment.SetEnvironmentVariable("ETCDNODE_DOCKER__MODE", "Plain");
        Environment.SetEnvironmentVariable("ETCDNODE_DOCKER__HOSTS__0__NAME", "local");
        Environment.SetEnvironmentVariable("ETCDNODE_DOCKER__HOSTS__0__ENDPOINT", "unix:///var/run/does-not-exist.sock");
        Environment.SetEnvironmentVariable("ETCDNODE_DOCKER__NETWORK", "pgw-contour-test");
    }
}

// Декоратор RMW-гонки (кейс PutConfig_RmwRace_503): первый Get /etcd/config
// возвращает СТАРУЮ ревизию, но перед этим тихо переписывает ключ (новая
// mod_revision) — txn ModRevisionEqual(старая) гарантированно проигрывает.
internal sealed class RacingGetGateway(IEtcdGateway inner) : IEtcdGateway
{
    private bool _fired;

    public async Task<Result<Kv?>> GetAsync(string endpoint, string key, CancellationToken ct)
    {
        var got = await inner.GetAsync(endpoint, key, ct);
        if (!_fired && got.IsSuccess && got.Value is { } kv && key == "/etcd/config")
        {
            _fired = true;
            // Подмена между чтением и txn: та же value — новая mod_revision.
            await inner.PutAsync(endpoint, key, kv.Value, lease: null, ct);
        }

        return got;
    }

    public Task<Result<IReadOnlyList<Kv>>> RangeAsync(string endpoint, string prefix, CancellationToken ct)
        => inner.RangeAsync(endpoint, prefix, ct);

    public Task<Result> PutAsync(string endpoint, string key, string value, long? lease, CancellationToken ct)
        => inner.PutAsync(endpoint, key, value, lease, ct);

    public Task<Result> DeleteAsync(string endpoint, string keyOrPrefix, bool prefix, CancellationToken ct)
        => inner.DeleteAsync(endpoint, keyOrPrefix, prefix, ct);

    public Task<Result<TxnResult>> TxnAsync(string endpoint, TxnRequest req, CancellationToken ct)
        => inner.TxnAsync(endpoint, req, ct);

    public Task<Result<long>> LeaseGrantAsync(string endpoint, int ttlSec, CancellationToken ct)
        => inner.LeaseGrantAsync(endpoint, ttlSec, ct);

    public Task<Result> LeaseRevokeAsync(string endpoint, long lease, CancellationToken ct)
        => inner.LeaseRevokeAsync(endpoint, lease, ct);

    public Task<Result> LeaseKeepaliveAsync(string endpoint, long lease, CancellationToken ct)
        => inner.LeaseKeepaliveAsync(endpoint, lease, ct);

    public Task<Result<byte[]>> SnapshotSaveAsync(string endpoint, CancellationToken ct)
        => inner.SnapshotSaveAsync(endpoint, ct);

    public Task<Result<EtcdStatusPayload>> StatusAsync(string endpoint, CancellationToken ct)
        => inner.StatusAsync(endpoint, ct);

    public Task<Result<IReadOnlyList<EtcdMember>>> MemberListAsync(string endpoint, CancellationToken ct)
        => inner.MemberListAsync(endpoint, ct);

    public Task<Result<EtcdMember>> MemberAddAsync(string endpoint, IReadOnlyList<string> peerUrls, bool isLearner, string? name, CancellationToken ct)
        => inner.MemberAddAsync(endpoint, peerUrls, isLearner, name, ct);

    public Task<Result> MemberRemoveAsync(string endpoint, ulong memberId, CancellationToken ct)
        => inner.MemberRemoveAsync(endpoint, memberId, ct);

    public Task<Result> MemberPromoteAsync(string endpoint, ulong memberId, CancellationToken ct)
        => inner.MemberPromoteAsync(endpoint, memberId, ct);

    public Task<Result> MoveLeaderAsync(string endpoint, ulong targetMemberId, CancellationToken ct)
        => inner.MoveLeaderAsync(endpoint, targetMemberId, ct);

    public Task<Result<IReadOnlyList<EtcdAlarm>>> AlarmAsync(string endpoint, CancellationToken ct)
        => inner.AlarmAsync(endpoint, ct);

    public Task<Result> CompactAsync(string endpoint, long revision, CancellationToken ct)
        => inner.CompactAsync(endpoint, revision, ct);

    public Task<Result> DefragmentAsync(string endpoint, CancellationToken ct)
        => inner.DefragmentAsync(endpoint, ct);
}
