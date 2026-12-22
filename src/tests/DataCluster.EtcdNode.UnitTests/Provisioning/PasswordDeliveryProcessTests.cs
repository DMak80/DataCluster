using System.Net;
using DataCluster.EtcdNode.Core.Api;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Доставка пароля лидером (arch/etcdnode/processes/g-etcd-auth.md §3, задача 8):
// триггер — отсутствие своего ключа /etcd/instances/<id>; подтверждение — появление
// ключа; 409/ошибка — лог без пароля + повтор следующим тиком; пароль не логируется.
public class PasswordDeliveryProcessTests
{
    private const string Endpoint = "http://localhost:2379";
    private const string Password = "operator-secret-pw";

    private static EtcdMember Member(string name) => new(1, name, [], [], false);

    private static EtcdProvisioningOptions Options(int nodeBootSec = 100) =>
        new("Plain", "contour", "img", "local", nodeBootSec, 300, 15, new Dictionary<string, string>());

    private static EtcdCredentialStore StoreWithPassword()
    {
        var store = new EtcdCredentialStore();
        store.Set("root", Password);
        return store;
    }

    // Триггер: член без instances-ключа → PostPasswordAsync по https://<имя>:8080.
    [Fact]
    public async Task TickAsync_TriggersDelivery_WhenInstancesKeyAbsent()
    {
        var gateway = new FakeSeedGateway(); // Store пуст — instances-ключа нет
        var handler = new FakeNeighborHandler(HttpStatusCode.OK);
        using var neighbor = new EtcdNodeNeighborClient(handler);
        var process = new PasswordDeliveryProcess(
            gateway, Endpoint, neighbor, StoreWithPassword(), Options(), TimeProvider.System);

        var result = await process.TickAsync(
            [Member("etcd-node-1")], TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        handler.Calls.Should().ContainSingle("член без instances-ключа — пароль выдан");
        handler.Calls[0].Url.Should().Be("https://etcd-node-1:8080/api/etcd/password");
        handler.Calls[0].Body.Should().Be("""{"password":"operator-secret-pw"}""");
    }

    // Пропуск: член с instances-ключом (auth подтверждён) — пароль НЕ выдаётся.
    [Fact]
    public async Task TickAsync_SkipsConfirmedMember_WhenInstancesKeyPresent()
    {
        var gateway = new FakeSeedGateway();
        gateway.Store[EtcdDomainKeys.InstancesPrefix + "etcd-node-1"] = "\"running\"";
        var handler = new FakeNeighborHandler(HttpStatusCode.OK);
        using var neighbor = new EtcdNodeNeighborClient(handler);
        var process = new PasswordDeliveryProcess(
            gateway, Endpoint, neighbor, StoreWithPassword(), Options(), TimeProvider.System);

        var result = await process.TickAsync(
            [Member("etcd-node-1")], TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        handler.Calls.Should().BeEmpty("auth подтверждён (instances-ключ есть) — пропуск");
    }

    // 409 (PASSWORD_REJECTED) — лог без пароля, тик НЕ рвётся (повтор следующим тиком).
    [Fact]
    public async Task TickAsync_Rejected409_LogsWithoutPassword_TickSucceeds()
    {
        var gateway = new FakeSeedGateway();
        var handler = new FakeNeighborHandler(HttpStatusCode.Conflict); // 409
        using var neighbor = new EtcdNodeNeighborClient(handler);
        var logger = new CapturingLogger<PasswordDeliveryProcess>();
        var process = new PasswordDeliveryProcess(
            gateway, Endpoint, neighbor, StoreWithPassword(), Options(), TimeProvider.System,
            logger: logger);

        var result = await process.TickAsync(
            [Member("etcd-node-1")], TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue("409 — лог + повтор тиком, тик не рвётся");
        handler.Calls.Should().ContainSingle();
        logger.Messages.Should().Contain(m => m.Contains("rejected"));
        logger.Messages.Should().NotContain(
            m => m.Contains(Password), "пароль в лог не пишется");
    }

    // Пароль не логируется ни при каком исходе доставки (g §3).
    [Fact]
    public async Task TickAsync_NeverLogsPassword()
    {
        var gateway = new FakeSeedGateway();
        var handler = new FakeNeighborHandler(HttpStatusCode.BadRequest); // 400
        using var neighbor = new EtcdNodeNeighborClient(handler);
        var logger = new CapturingLogger<PasswordDeliveryProcess>();
        var process = new PasswordDeliveryProcess(
            gateway, Endpoint, neighbor, StoreWithPassword(), Options(), TimeProvider.System,
            logger: logger);

        await process.TickAsync([Member("etcd-node-1")], TestContext.Current.CancellationToken);

        logger.Messages.Should().NotContain(m => m.Contains(Password));
    }

    // Гейт AddAsync/ResumeAsync: член уже подтверждён (instances-ключ есть) —
    // успех немедленно, пароль не выдаётся.
    [Fact]
    public async Task DeliverAndConfirm_Success_WhenAlreadyConfirmed()
    {
        var gateway = new FakeSeedGateway();
        gateway.Store[EtcdDomainKeys.InstancesPrefix + "etcd-node-1"] = "\"running\"";
        var handler = new FakeNeighborHandler(HttpStatusCode.OK);
        using var neighbor = new EtcdNodeNeighborClient(handler);
        var process = new PasswordDeliveryProcess(
            gateway, Endpoint, neighbor, StoreWithPassword(), Options(), TimeProvider.System);

        var result = await process.DeliverAndConfirmAsync(
            1, progress: null, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        handler.Calls.Should().BeEmpty("подтверждение уже есть — пароль не выдавался");
    }

    // Гейт: подтверждение не приходит — исчерпание бюджета NodeBootSec → ошибка.
    [Fact]
    public async Task DeliverAndConfirm_BudgetExhausted_Fails()
    {
        var gateway = new FakeSeedGateway(); // instances-ключа нет и не появится
        var handler = new FakeNeighborHandler(HttpStatusCode.Conflict); // 409 — не подтверждается
        using var neighbor = new EtcdNodeNeighborClient(handler);
        var process = new PasswordDeliveryProcess(
            gateway, Endpoint, neighbor, StoreWithPassword(), Options(nodeBootSec: 1), TimeProvider.System);

        var result = await process.DeliverAndConfirmAsync(
            1, progress: null, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse("бюджет NodeBootSec исчерпан — ошибка тика");
        result.Error!.Message.Should().Contain("etcd-node-1");
        handler.Calls.Should().NotBeEmpty("пароль выдавался в бюджете");
    }

    // Лидер без пароля в сторе (ещё не аутентифицирован) — нечего выдавать, тик Success.
    [Fact]
    public async Task TickAsync_NoPasswordInStore_Success_NoDelivery()
    {
        var gateway = new FakeSeedGateway();
        var handler = new FakeNeighborHandler(HttpStatusCode.OK);
        using var neighbor = new EtcdNodeNeighborClient(handler);
        var process = new PasswordDeliveryProcess(
            gateway, Endpoint, neighbor, new EtcdCredentialStore(), Options(), TimeProvider.System);

        var result = await process.TickAsync(
            [Member("etcd-node-1")], TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        handler.Calls.Should().BeEmpty("у лидера нет пароля — выдача невозможна");
    }

    private sealed class FakeNeighborHandler(HttpStatusCode status) : HttpMessageHandler
    {
        public List<(string Url, string Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request.RequestUri!.ToString(), body));
            return new HttpResponseMessage(status);
        }
    }
}
