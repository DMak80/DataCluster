using System.Net;
using System.Diagnostics;
using DataCluster.EtcdNode.Core.Api;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.EtcdNode.Core.Provisioning.Processes;
using DataCluster.EtcdNode.UnitTests.Fakes;
using DataCluster.Shared.Core.Hosting;
using DataCluster.Shared.Etcd.Client;

namespace DataCluster.EtcdNode.UnitTests.Provisioning;

// Доставка пароля лидером (arch/etcdnode/processes/g-etcd-auth.md §3, задача 8):
// триггер — отсутствие своего ключа /etcd/instances/<id>; подтверждение доставки —
// HTTP 200 (PASSWORD_CONFIRMED), а НЕ появление instances-ключа (managed до promote
// — learner, его KV-RPC отвергаются 503; ключ появляется после promote, voter).
// 409/ошибка — лог без пароля + повтор следующим тиком; пароль не логируется.
public class PasswordDeliveryProcessTests
{
    private const string Endpoint = "http://localhost:2379";
    private const string Password = "operator-secret-pw";
    private const string Node1 = "etcd-node-00a3-7f3c9a21b4e60d58";
    private const string Node2 = "etcd-node-00a3-8f3c9a21b4e60d58";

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
            [Member(Node1)], TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        handler.Calls.Should().ContainSingle("член без instances-ключа — пароль выдан");
        handler.Calls[0].Url.Should().Be($"https://{Node1}:8080/api/etcd/password");
        handler.Calls[0].Body.Should().Be("""{"password":"operator-secret-pw"}""");
    }

    // Пропуск: член с instances-ключом (auth подтверждён) — пароль НЕ выдаётся.
    [Fact]
    public async Task TickAsync_SkipsConfirmedMember_WhenInstancesKeyPresent()
    {
        var gateway = new FakeSeedGateway();
        gateway.Store[EtcdDomainKeys.InstancesPrefix + Node1] = "\"running\"";
        var handler = new FakeNeighborHandler(HttpStatusCode.OK);
        using var neighbor = new EtcdNodeNeighborClient(handler);
        var process = new PasswordDeliveryProcess(
            gateway, Endpoint, neighbor, StoreWithPassword(), Options(), TimeProvider.System);

        var result = await process.TickAsync(
            [Member(Node1)], TestContext.Current.CancellationToken);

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
            [Member(Node1)], TestContext.Current.CancellationToken);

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

        await process.TickAsync([Member(Node1)], TestContext.Current.CancellationToken);

        logger.Messages.Should().NotContain(m => m.Contains(Password));
    }

    // Гейт AddAsync/ResumeAsync: член уже подтверждён (instances-ключ есть) —
    // успех немедленно, пароль не выдаётся.
    [Fact]
    public async Task DeliverAndConfirm_Success_WhenAlreadyConfirmed()
    {
        var gateway = new FakeSeedGateway();
        gateway.Store[EtcdDomainKeys.InstancesPrefix + Node1] = "\"running\"";
        var handler = new FakeNeighborHandler(HttpStatusCode.OK);
        using var neighbor = new EtcdNodeNeighborClient(handler);
        var process = new PasswordDeliveryProcess(
            gateway, Endpoint, neighbor, StoreWithPassword(), Options(), TimeProvider.System);

        var result = await process.DeliverAndConfirmAsync(
            Node1, progress: null, TestContext.Current.CancellationToken);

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
            Node1, progress: null, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse("бюджет NodeBootSec исчерпан — ошибка тика");
        result.Error!.Message.Should().Contain(Node1);
        handler.Calls.Should().NotBeEmpty("пароль выдавался в бюджете");
    }

    // Гейт: HTTP 200 — подтверждение доставки (PASSWORD_CONFIRMED, g §3) →
    // успех СРАЗУ, без ожидания instances-ключа (до promote его не будет: learner).
    [Fact]
    public async Task DeliverAndConfirm_200_ReturnsSuccessImmediately_WithoutWaitingForInstancesKey()
    {
        var gateway = new FakeSeedGateway(); // instances-ключа нет и не появится
        var handler = new FakeNeighborHandler(HttpStatusCode.OK);
        using var neighbor = new EtcdNodeNeighborClient(handler);
        var process = new PasswordDeliveryProcess(
            gateway, Endpoint, neighbor, StoreWithPassword(), Options(nodeBootSec: 10), TimeProvider.System);

        var sw = Stopwatch.StartNew();
        var result = await process.DeliverAndConfirmAsync(
            Node1, progress: null, TestContext.Current.CancellationToken);
        sw.Stop();

        result.IsSuccess.Should().BeTrue("HTTP 200 = PASSWORD_CONFIRMED — гейт promote пройден без instances-ключа");
        handler.Calls.Should().ContainSingle("пароль выдан один раз, ожидания ключа нет");
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5),
            "успех возвращается сразу по 200, а не по истечении бюджета NodeBootSec");
        gateway.Store.ContainsKey(EtcdDomainKeys.InstancesPrefix + Node1).Should().BeFalse(
            "instances-ключ до promote не появляется — подтверждение доставки по 200");
    }

    // Гейт: 409/ошибка — повтор в бюджете NodeBootSec; затем 200 → успех.
    [Theory]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task DeliverAndConfirm_ErrorThen200_RetriesInBudget_ThenSuccess(HttpStatusCode firstStatus)
    {
        var gateway = new FakeSeedGateway();
        var handler = new FakeNeighborHandler(firstStatus, HttpStatusCode.OK);
        using var neighbor = new EtcdNodeNeighborClient(handler);
        var process = new PasswordDeliveryProcess(
            gateway, Endpoint, neighbor, StoreWithPassword(), Options(nodeBootSec: 10), TimeProvider.System);

        var sw = Stopwatch.StartNew();
        var result = await process.DeliverAndConfirmAsync(
            Node1, progress: null, TestContext.Current.CancellationToken);
        sw.Stop();

        result.IsSuccess.Should().BeTrue("409/ошибка — повтор в бюджете; 200 на повторе подтверждает доставку");
        handler.Calls.Should().HaveCount(2, "первая попытка отвергнута, вторая принята (200)");
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(8));
    }

    // Гейт: пароль не попадает ни в лог, ни в сообщение ошибки исчерпания бюджета.
    [Fact]
    public async Task DeliverAndConfirm_Rejected_NeverLogsOrExposesPassword()
    {
        var gateway = new FakeSeedGateway();
        var handler = new FakeNeighborHandler(HttpStatusCode.Conflict);
        using var neighbor = new EtcdNodeNeighborClient(handler);
        var logger = new CapturingLogger<PasswordDeliveryProcess>();
        var process = new PasswordDeliveryProcess(
            gateway, Endpoint, neighbor, StoreWithPassword(), Options(nodeBootSec: 1), TimeProvider.System,
            logger: logger);

        var result = await process.DeliverAndConfirmAsync(
            Node1, progress: null, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Message.Should().NotContain(Password, "пароль не попадает в текст ошибки");
        logger.Messages.Should().NotContain(m => m.Contains(Password), "пароль не пишется в лог");
    }

    // Ревью N2: DeliverAndConfirmAsync отмечает прогресс (ILoopProgress.Mark) на
    // КАЖДОЙ итерации ожидания доставки — watchdog reconcile не сносит лидера в
    // законном бюджете NodeBootSec (05 §2, g §3).
    [Fact]
    public async Task DeliverAndConfirm_MarksProgressOnEveryWaitIteration()
    {
        var gateway = new FakeSeedGateway(); // instances-ключа нет
        var handler = new FakeNeighborHandler(HttpStatusCode.Conflict); // не подтверждается
        using var neighbor = new EtcdNodeNeighborClient(handler);
        var progress = new CountingProgress();
        var process = new PasswordDeliveryProcess(
            gateway, Endpoint, neighbor, StoreWithPassword(), Options(nodeBootSec: 2), TimeProvider.System,
            progress: progress);

        var result = await process.DeliverAndConfirmAsync(
            Node1, progress, TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse("бюджет NodeBootSec исчерпан — ошибка тика");
        handler.Calls.Should().NotBeEmpty("итерации ожидания исполнялись");
        progress.Marks.Should().Be(handler.Calls.Count,
            "Mark() вызывается на каждой итерации ожидания");
        progress.Marks.Should().BeGreaterThanOrEqualTo(2);
    }

    // Ревью N2: TickAsync отмечает прогресс на каждой итерации по члену —
    // последовательные POST на недоступных членов не превышают порог watchdog.
    [Fact]
    public async Task TickAsync_MarksProgressPerMember()
    {
        var gateway = new FakeSeedGateway();
        var handler = new FakeNeighborHandler(HttpStatusCode.OK);
        using var neighbor = new EtcdNodeNeighborClient(handler);
        var progress = new CountingProgress();
        var process = new PasswordDeliveryProcess(
            gateway, Endpoint, neighbor, StoreWithPassword(), Options(), TimeProvider.System,
            progress: progress);

        var result = await process.TickAsync(
            [Member(Node1), Member(Node2)], TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        handler.Calls.Should().HaveCount(2);
        progress.Marks.Should().Be(2, "Mark() вызывается на каждой итерации по члену");
    }

    private sealed class CountingProgress : ILoopProgress
    {
        public int Marks { get; private set; }

        public void Mark() => Marks++;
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
            [Member(Node1)], TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeTrue();
        handler.Calls.Should().BeEmpty("у лидера нет пароля — выдача невозможна");
    }

    [Fact]
    public async Task DeliverAndConfirmAsync_UsesMemberNameUrl()
    {
        // Arrange — доставка идёт по полному имени конкретного managed-члена
        var gateway = new FakeSeedGateway();
        var handler = new FakeNeighborHandler(HttpStatusCode.OK);
        using var neighbor = new EtcdNodeNeighborClient(handler);
        var process = new PasswordDeliveryProcess(
            gateway, Endpoint, neighbor, StoreWithPassword(), Options(), TimeProvider.System);

        // Act
        var result = await process.DeliverAndConfirmAsync(
            Node2, progress: null, TestContext.Current.CancellationToken);

        // Assert
        result.IsSuccess.Should().BeTrue();
        handler.Calls.Should().ContainSingle().Which.Url.Should().Be($"https://{Node2}:8080/api/etcd/password");
    }

    private sealed class FakeNeighborHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode[] _statuses;

        public FakeNeighborHandler(params HttpStatusCode[] statuses) => _statuses = statuses;

        public List<(string Url, string Body)> Calls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(ct);
            Calls.Add((request.RequestUri!.ToString(), body));
            var status = _statuses[Math.Min(Calls.Count - 1, _statuses.Length - 1)];
            return new HttpResponseMessage(status);
        }
    }
}
