using System.Security.Cryptography;
using DataCluster.EtcdNode.Core;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests;

// Поведенческие кейсы ЖИВОГО агента в узлах контура (arch/etcdnode/02-snapshots.md,
// процессы/c-snapshot-export.md): лидер снимает/выгружает ОДИН объект под
// каноническим именем (§4), фильтр важности
// отсекает пульсы, ключи домена /etcd/ — один лидер + живость всех узлов,
// ветка F — смерть узла-лидера: takeover ≤ TTL + тик. Свежесть слепка
// определяется по метке снятия `taken` из КАНОНИЧЕСКОГО имени, целостность —
// по полю -s того же имени (скачанные байты хешируются в него). Статус-ключ
// /etcd/snapshots и bucket общие с соседними кейсами: ассерты не требуют
// «ровно мой ключ» (пишет тот же живой агент). Все ожидания — поллинг с
// бюджетом ≤ 30 с; помехи соседних кейсов исключены последовательным
// исполнением коллекции (DisableParallelization).
[Collection(EtcdNodeCollection.Name)]
public sealed class SnapshotAgentTests(EtcdNodeEnvironment env)
{
    // Поллинг статуса DR-выгрузки до state=OK (бюджет 30 с): первый слепок
    // лидера (нет эталона — внеочередной) либо доводка после посева цели.
    private static async Task WaitStatusOkAsync(EtcdNodeEnvironment env)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var kv = await env.GetAsync(EtcdSnapshotStatusJson.Key);
            if (kv.Value is { } found
                && EtcdSnapshotStatusJson.Parse(found.Value) is { State: "OK" })
                return;
            await Task.Delay(500, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException("agent did not write OK status to /etcd/snapshots in 30 s");
    }

    // Листинг объектов слепкового bucket; endpoint — грань чтения
    // /s3/clusters/ (дефолт node1; кейс смерти лидера передаёт грань
    // ЖИВОГО узла — грань node1 умирает с лидером). Транзиент резолва
    // цели/листинга — null: в поллинг-циклах итерация ПРОПУСКАЕТСЯ
    // (единичный транзиент не роняет кейс), строгий замер —
    // ListSnapshotObjectsAsync.
    private static async Task<IReadOnlyList<EtcdS3Object>?> TryListSnapshotObjectsAsync(
        EtcdNodeEnvironment env, string? endpoint = null)
    {
        var ct = TestContext.Current.CancellationToken;
        var target = await new EtcdBackupTargetResolver(env.Gateway, [endpoint ?? env.Endpoint]).ResolveAsync(ct);
        if (!target.IsSuccess)
            return null;
        await using var s3 = new EtcdSnapshotS3(
            EtcdNodeEnvironment.HostS3Endpoint(target.Value), target.Value.Bucket,
            target.Value.AccessKey, target.Value.SecretKey);
        var objects = await s3.ListPrefixAsync(EtcdExportRetention.Prefix, ct);
        return objects.IsSuccess ? objects.Value : null;
    }

    // Строгий замер ВНЕ поллинга (отсечки известных ключей): транзиент —
    // падение кейса, а не молчаливо неполная отсечка.
    private static async Task<IReadOnlyList<EtcdS3Object>> ListSnapshotObjectsAsync(
        EtcdNodeEnvironment env, string? endpoint = null)
        => await TryListSnapshotObjectsAsync(env, endpoint)
            ?? throw new Xunit.Sdk.XunitException(
                "snapshot object listing failed (target resolve or S3 list transient)");

    // S3-клиент хостовой грани цели (скачивание байтов слепка в ассертах).
    private static async Task<EtcdSnapshotS3> S3Async(EtcdNodeEnvironment env, string? endpoint = null)
    {
        var ct = TestContext.Current.CancellationToken;
        var target = await new EtcdBackupTargetResolver(env.Gateway, [endpoint ?? env.Endpoint]).ResolveAsync(ct);
        target.IsSuccess.Should().BeTrue(target.Error?.Message);
        return new EtcdSnapshotS3(
            EtcdNodeEnvironment.HostS3Endpoint(target.Value), target.Value.Bucket,
            target.Value.AccessKey, target.Value.SecretKey);
    }

    // Множество КАНОНИЧЕСКИХ ключей листинга — ретенция-устойчивая основа
    // отсечек: при полном bucket (N=3) счётчик не видит замену (новый объект
    // маскируется сносом старейшего), множество — видит.
    private static HashSet<string> CanonicalKeysOf(IReadOnlyList<EtcdS3Object> objects)
        => [.. objects
            .Where(o => EtcdSnapshotName.TryParseKey(o.Key, out _, out _, out _))
            .Select(o => o.Key)];

    // Метка снятия `taken` из канонического ключа (первое поле имени).
    private static long TakenOf(string key)
    {
        EtcdSnapshotName.TryParseKey(key, out var taken, out _, out _).Should().BeTrue(
            $"key must be canonical: {key}");
        return taken;
    }

    // Барьер целостности канона: SHA-256 СКАЧАННЫХ байтов объекта = поле -s
    // его канонического имени (§4).
    private static async Task AssertChecksumMatchesNameAsync(
        EtcdNodeEnvironment env, string key, CancellationToken ct, string? endpoint = null)
    {
        EtcdSnapshotName.TryParseKey(key, out _, out _, out var nameSha).Should().BeTrue(
            $"key must be canonical: {key}");
        await using var s3 = await S3Async(env, endpoint);
        var bytes = await s3.GetObjectBytesAsync(key, ct);
        bytes.IsSuccess.Should().BeTrue(bytes.Error?.Message);
        Convert.ToHexString(SHA256.HashData(bytes.Value!)).ToLowerInvariant().Should().Be(
            nameSha, "sha256 of the downloaded bytes must match the -s field of the canonical name");
    }

    // Статус DR-выгрузки (state) — толерантное чтение для поллинга:
    // транзиент чтения/битый JSON — null (НЕ "FAILED").
    private static async Task<string?> ReadStatusStateAsync(EtcdNodeEnvironment env)
    {
        var kv = await env.GetAsync(EtcdSnapshotStatusJson.Key);
        return kv.Value is { } found ? EtcdSnapshotStatusJson.Parse(found.Value)?.State : null;
    }

    // Полное значение статус-ключа через заданную грань (после смерти лидера —
    // только через ЖИВОЙ узел); транзиент чтения — null.
    private static async Task<EtcdSnapshotStatus?> TryReadStatusAsync(
        EtcdNodeEnvironment env, string endpoint)
    {
        var kv = await env.Gateway.GetAsync(
            endpoint, EtcdSnapshotStatusJson.Key, TestContext.Current.CancellationToken);
        return kv.IsSuccess && kv.Value is { } found
            ? EtcdSnapshotStatusJson.Parse(found.Value)
            : null;
    }

    // «Тихая» фаза стационарности (барьер Act): два замера с интервалом
    // 2×тик скана (ScanIntervalSec=1 → 2 с) с НЕИЗМЕННЫМ множеством канонических ключей —
    // лидер установил эталон и в тишине не снимает; иначе Pulse ложно падает
    // (смена лидера/baseline-null), а ImportantChange зелёный не по своей
    // причине. Сравнение МНОЖЕСТВ, не чисел. Бюджет 30 с.
    private static async Task AwaitQuietPhaseAsync(EtcdNodeEnvironment env)
    {
        var ct = TestContext.Current.CancellationToken;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var first = await TryListSnapshotObjectsAsync(env);
            if (first is null)
            {
                await Task.Delay(1000, ct); // транзиент листинга — повтор пары замеров
                continue;
            }

            await Task.Delay(2000, ct);
            var second = await TryListSnapshotObjectsAsync(env);
            if (second is not null && CanonicalKeysOf(second).SetEquals(CanonicalKeysOf(first)))
                return;
        }

        throw new TimeoutException("agent did not reach a quiet phase (snapshot key set keeps changing) in 30 s");
    }

    // Put-хелпер с ассертом: молчаливая потеря put'а (транзиент) — падение
    // кейса, а не ghost-проход.
    private static async Task PutAssertedAsync(EtcdNodeEnvironment env, string key, string value)
    {
        var put = await env.PutAsync(key, value);
        put.IsSuccess.Should().BeTrue(put.Error?.Message);
    }

    // AAA: важное изменение (ключ вне пульсов) — внеочередной слепок
    // появляется НОВЫМ каноническим объектом с меткой снятия taken СТРОГО
    // новее точки отсчёта Act (MinIntervalSec=1 у агентов окружения);
    // не счётчиком: bucket один на коллекцию, ретенция агента (N=3) сносит
    // старейший объект при новой выгрузке — рост счётчика не детерминирован
    [Fact]
    public async Task ImportantChange_Triggers_Snapshot()
    {
        var ct = TestContext.Current.CancellationToken;
        await env.SeedEtcdBackupClusterAsync();
        await WaitStatusOkAsync(env);
        await AwaitQuietPhaseAsync(env);

        // Arrange: отсечка известных канонических ключей + точка отсчёта Act.
        // Метка снятия в имени — секунды: точка отсчёта отодвигается на секунду,
        // чтобы любой слепок, вызванный Act, имел taken СТРОГО новее неё.
        var knownKeys = CanonicalKeysOf(await ListSnapshotObjectsAsync(env));
        var actUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await Task.Delay(1100, ct);

        // Act: запись ВАЖНОГО ключа (routing-ключ HA-контура — вне PulseKeys)
        await PutAssertedAsync(env, "/clusters/shop/shards/s1/routing", """{"to":"s2"}""");

        // Assert: в бюджете 30 с появился новый слепок (тик скана 5 с + выгрузка)
        // с taken СТРОГО новее точки отсчёта; транзиент листинга — пропуск
        // итерации, бюджет продолжает работать
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        var fresh = default(EtcdS3Object);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var listed = await TryListSnapshotObjectsAsync(env);
            if (listed is { } objects)
            {
                fresh = objects.FirstOrDefault(o =>
                    EtcdSnapshotName.TryParseKey(o.Key, out var taken, out _, out _)
                    && taken > actUnix
                    && !knownKeys.Contains(o.Key));
                if (fresh is not null)
                    break;
            }

            await Task.Delay(1000, ct);
        }

        fresh.Should().NotBeNull("important change outside pulse keys must trigger an extra snapshot");
        TakenOf(fresh!.Key).Should().BeGreaterThan(actUnix,
            "the extra snapshot must be taken strictly after the important change");
    }

    // AAA: лидер избран, статус OK, свежий слепок — ОДИН канонический объект.
    // Общий bucket коллекции не валиден как «ровно мой»: свежий слепок
    // гарантирован важным изменением (routing вне пульсов), ассерты — по
    // имени (taken, sha) и по статусу живого лидера.
    [Fact]
    public async Task Leader_Elected_StatusWritten_ObjectsInS3()
    {
        var ct = TestContext.Current.CancellationToken;
        await env.SeedEtcdBackupClusterAsync();
        await WaitStatusOkAsync(env);
        await AwaitQuietPhaseAsync(env);

        // Act: отсечка канонических ключей + точка отсчёта; важный ключ
        // гарантирует свежий слепок
        var knownKeys = CanonicalKeysOf(await ListSnapshotObjectsAsync(env));
        var actUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await Task.Delay(1100, ct); // точка отсчёта строго старше Act (метки — секунды)
        await PutAssertedAsync(env, "/clusters/shop/shards/s1/routing", """{"to":"node-leader-check"}""");
        IReadOnlyList<EtcdS3Object> objects = [];
        var fresh = default(EtcdS3Object);
        EtcdSnapshotStatus? status = null;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var listed = await TryListSnapshotObjectsAsync(env);
            if (listed is { } found)
            {
                objects = found;
                fresh = found.FirstOrDefault(o =>
                    EtcdSnapshotName.TryParseKey(o.Key, out var taken, out _, out _)
                    && taken > actUnix
                    && !knownKeys.Contains(o.Key));
            }

            status = await TryReadStatusAsync(env, env.Endpoint);
            if (fresh is not null
                && status is { State: "OK" }
                && status.LastObject is { } lastObject
                && EtcdSnapshotName.TryParseKey(lastObject, out _, out _, out _))
                break;
            await Task.Delay(1000, ct);
        }

        fresh.Should().NotBeNull("a fresh snapshot object must appear after the important change");

        // Assert: свежий объект — канонический ключ, taken строго новее точки
        // отсчёта, sha256 скачанных байтов = поле -s имени
        TakenOf(fresh!.Key).Should().BeGreaterThan(actUnix,
            "the fresh snapshot must be taken strictly after the important change");
        await AssertChecksumMatchesNameAsync(env, fresh.Key, ct);

        // Assert: объекта сведений нет — пары «слепок + файл сведений» не существует
        objects.Should().NotContain(o => o.Key.Contains(".meta.json", StringComparison.Ordinal),
            "the .meta.json sidecar object does not exist (§4)");

        // Assert: /etcd/leader указывает на ЖИВОГО лидера (узел контура с
        // живым instance-ключом), чей статус OK, а last_object — канонический
        // ключ (НЕ обязательно тот же свежий: ключ общий, его пишет тот же агент)
        var leader = await env.GetAsync("/etcd/leader");
        leader.Value.Should().NotBeNull("leader claim must exist");
        var leaderNode = new[] { "node1", "node2", "node3" }
            .FirstOrDefault(n => leader.Value!.Value.Contains(n, StringComparison.Ordinal));
        leaderNode.Should().NotBeNull($"leader key must name a circuit node: '{leader.Value!.Value}'");
        (await env.GetAsync($"/etcd/instances/{leaderNode}")).Value.Should().NotBeNull(
            $"the leader {leaderNode} must be alive (instance liveness key exists)");

        status.Should().NotBeNull("status key must be readable");
        status!.State.Should().Be("OK");
        status.LastObject.Should().NotBeNull("OK-status carries the covered object");
        EtcdSnapshotName.TryParseKey(status.LastObject!, out _, out _, out _).Should().BeTrue(
            $"last_object must be a canonical key, not '{status.LastObject}'");
    }

    // AAA: ключи домена — leader-ключ существует (единственность garant
    // txn-захватом version==0 ClaimStore: второй писатель не проходит
    // compare — здесь ассертим НАЛИЧИЕ ключа и живости ВСЕХ узлов);
    // instanceId ClaimStore = имя узла (arch/etcdnode/00-etcd-contract.md §1)
    [Fact]
    public async Task LeaderKey_Single_Instance_Keys_Both()
    {
        var ct = TestContext.Current.CancellationToken;

        // Act: поллинг появления ключей (все агенты стартуют со своими
        // instance-ключами; лидер ставит leader-клэйм)
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        Kv? leaderKey = null;
        Kv? node1Key = null;
        Kv? node2Key = null;
        Kv? node3Key = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            leaderKey = (await env.GetAsync("/etcd/leader")).Value;
            node1Key = (await env.GetAsync("/etcd/instances/node1")).Value;
            node2Key = (await env.GetAsync("/etcd/instances/node2")).Value;
            node3Key = (await env.GetAsync("/etcd/instances/node3")).Value;
            if (leaderKey is not null && node1Key is not null && node2Key is not null && node3Key is not null)
                break;
            await Task.Delay(500, ct);
        }

        // Assert: leader-ключ есть, живость всех трёх узлов
        leaderKey.Should().NotBeNull("leader claim must exist");
        node1Key.Should().NotBeNull("node1 liveness key must exist");
        node2Key.Should().NotBeNull("node2 liveness key must exist");
        node3Key.Should().NotBeNull("node3 liveness key must exist");
    }

    // AAA: непрерывная перезапись пульсов (/service/*, мастер-ключ HA, домен
    // /etcd/ — статус-puts самого агента) НЕ порождает новых слепков:
    // в окне Act + запас на тик скана НЕТ канонических объектов с меткой
    // снятия taken новее точки отсчёта вне отсечки. Ассерт по известным
    // ключам И по taken, НЕ по счётчику: при полном bucket (ретенция N=3)
    // новый объект маскируется сносом старейшего в том же экспорте — счёт
    // стабилен и регрессия пульс-фильтра прошла бы ложно-зелёной.
    [Fact]
    public async Task Pulse_DoesNotTrigger_Snapshot()
    {
        var ct = TestContext.Current.CancellationToken;
        await env.SeedEtcdBackupClusterAsync();
        await WaitStatusOkAsync(env);
        await AwaitQuietPhaseAsync(env);

        // Arrange: отсечка известных канонических ключей (строгий замер)
        var knownKeys = CanonicalKeysOf(await ListSnapshotObjectsAsync(env));

        // Act: 5 с пульс-перезаписи (≥ 4 тиков скана 1 с) — каждую секунду все пульс-паттерны.
        // Точка отсчёта отодвигается на секунду: слепок, вызванный Act, обязан
        // иметь taken СТРОГО новее неё (метки в имени — секунды).
        var actUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await Task.Delay(1100, ct);
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
            await PutAssertedAsync(env, "/service/x/leader", now);
            await PutAssertedAsync(env, "/clusters/shop/shards/s1/master", now);
            await Task.Delay(1000, ct);
        }

        // Assert: до конца окна (5 с Act + 4 с запаса на тик скана 1 с
        // и выгрузку) НЕТ канонического объекта с taken новее точки отсчёта
        // вне отсечки; поллинг ловит нарушение в любой точке окна, транзиент
        // листинга — пропуск итерации (планового нет: IntervalMin=360 мин).
        var checkDeadline = DateTimeOffset.UtcNow.AddSeconds(4);
        while (DateTimeOffset.UtcNow < checkDeadline)
        {
            var listed = await TryListSnapshotObjectsAsync(env);
            if (listed is { } objects)
            {
                var fresh = objects.Where(o =>
                    EtcdSnapshotName.TryParseKey(o.Key, out var taken, out _, out _)
                    && taken > actUnix
                    && !knownKeys.Contains(o.Key)).ToList();
                fresh.Should().BeEmpty(
                    "pulse rewrites (leader/master timestamps, agent domain keys) must not trigger snapshots");
            }

            await Task.Delay(1000, ct);
        }
    }

    // AAA: ветка F (arch/etcdnode/01-agent.md §4) — смерть узла-ЛИДЕРА:
    // (0) до смерти: слепки снимает ТОЛЬКО лидер — тома /snapshots не-лидеров
    // пусты (инвариант arch/etcdnode/02-snapshots.md §2);
    // (1) пока lease лидера жив (TTL ≤ 15 с), статус-ключ НЕ переписывается
    // другими (координация localhost-only: умерший лидер не пишет FAILED,
    // новый не может захватить лидерство до истечения TTL);
    // (2) после TTL — takeover: новый лидер (baseline-null) снимает
    // внеочередной и продвигает статус-ключ (mod_revision растёт) в бюджете
    // ≤ 30 с;
    // (3) свежесть: новый КАНОНИЧЕСКИЙ объект с taken строго новее kill-времени,
    // sha256 скачанных байтов = поле -s имени, /etcd/leader указывает на
    // ЖИВОГО лидера, чей статус OK, а last_object — канонический ключ
    // (инвариант arch/etcdnode/02-snapshots.md §2).
    // Контур 3 узлов — кворум переживает остановку члена.
    [Fact]
    public async Task LeaderDown_StatusFrozenUntilTtl_ThenTakeover()
    {
        var ct = TestContext.Current.CancellationToken;
        await env.SeedEtcdBackupClusterAsync();
        await WaitStatusOkAsync(env);
        await AwaitQuietPhaseAsync(env);

        // Arrange: лидер по значению leader-ключа (instance = имя узла);
        // чтение после смерти лидера — через client-грань ЖИВОГО узла.
        var leader = (await env.GetAsync("/etcd/leader")).Value
            ?? throw new InvalidOperationException("leader key is missing");
        var leaderNode = new[] { "node1", "node2", "node3" }
            .First(n => leader.Value.Contains(n, StringComparison.Ordinal));
        var aliveNode = new[] { "node1", "node2", "node3" }.First(n => n != leaderNode);
        var aliveEndpoint = env.EndpointOf(aliveNode);

        // Чтение ревизии статус-ключа через грань ЖИВОГО узла — ТОЛЬКО
        // успешное: отказ чтения (окно raft-переизбрания после kill:
        // linearizable read 503/timeout пока новый raft-лидер не избран) —
        // НЕ «ревизия»: null от Failed-чтения, трактованный как значение,
        // даёт ложное «изменилась» (Failed null → затем успешное число).
        // Ключ статуса существует с первого слепка лидера — успешное
        // чтение без ключа в этом кейсе невозможно.
        async Task<ulong> ReadStatusRevisionCheckedAsync()
        {
            var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while (DateTimeOffset.UtcNow < deadline)
            {
                var kv = await env.Gateway.GetAsync(aliveEndpoint, EtcdSnapshotStatusJson.Key, ct);
                if (kv.IsSuccess && kv.Value is { } read)
                    return read.ModRevision;
                await Task.Delay(500, ct);
            }

            throw new TimeoutException("status key is unreadable via the alive node endpoint in 10 s");
        }

        // Assert-0: слепки снимает ТОЛЬКО лидер — тома /snapshots не-лидеров
        // не содержат файлов слепков. Единственный источник смены лидера в
        // коллекции — kill этого же кейса: на момент его Arrange лидер
        // неизменен с сотворения контура, тома не-лидеров пусты при ЛЮБОМ
        // порядке исполнения кейсов сборки.
        var nonLeaders = new[] { "node1", "node2", "node3" }.Where(n => n != leaderNode).ToArray();
        nonLeaders.Should().HaveCount(2, "the circuit has exactly two non-leader nodes");
        foreach (var name in nonLeaders)
        {
            var files = await env.SnapshotFilesOfAsync(name);
            files.Should().NotContain("snapshot-",
                $"non-leader {name} must not take snapshots (leader-only snapshotting)");
        }

        try
        {
            // Act-1: смерть узла-лидера. Замороженная мод-ревизия снимается
            // ПЕРВЫМ чтением ПОСЛЕ смерти: между пред-килл-чтением и kill
            // могла завершиться выгрузка (статус-put) — ложное «изменение».
            var killUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var knownKeys = CanonicalKeysOf(await ListSnapshotObjectsAsync(env));
            await env.KillNodeAsync(leaderNode);
            await Task.Delay(1000, ct); // осесть in-flight статус-put'ам лидера
            var frozenRevision = await ReadStatusRevisionCheckedAsync();
            var stillFrozen = true;
            var freezeDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
            while (DateTimeOffset.UtcNow < freezeDeadline)
            {
                if (await ReadStatusRevisionCheckedAsync() != frozenRevision)
                {
                    stillFrozen = false;
                    break;
                }

                await Task.Delay(500, ct);
            }

            // Assert-1: до истечения TTL ≤ 15 с статус-ключ не переписан
            // (срез 5 с после смерти — заведомо внутри TTL-окна).
            stillFrozen.Should().BeTrue(
                "a dead leader keeps its lease ≤ TTL 15 s — nobody may rewrite the status key in that window");

            // Act-2/Assert-2: takeover ≤ TTL + тик скана + выгрузка (бюджет 30 с):
            // новый лидер снимает внеочередной (baseline-null) и пишет статус.
            var takeover = false;
            var takeoverDeadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (DateTimeOffset.UtcNow < takeoverDeadline)
            {
                if (await ReadStatusRevisionCheckedAsync() != frozenRevision)
                {
                    takeover = true;
                    break;
                }

                await Task.Delay(500, ct);
            }

            takeover.Should().BeTrue("a live node must take over the leadership and rewrite the status within TTL + tick");

            // Act-3/Assert-3: смена лидера → СВЕЖИЙ слепок. Новый лидер
            // (baseline-null) снимает первым тиком: в S3 появляется НОВЫЙ
            // канонический объект вне отсечки с taken СТРОГО новее kill-времени;
            // /etcd/leader — ЖИВОЙ узел со статусом OK. Чтения после смерти
            // лидера — через client-грань ЖИВОГО узла: грань node1 (endpoint
            // окружения) могла умереть вместе с лидером.
            IReadOnlyList<EtcdS3Object> objects = [];
            var fresh = default(EtcdS3Object);
            EtcdSnapshotStatus? status = null;
            string? leaderAfter = null;
            var freshDeadline = DateTimeOffset.UtcNow.AddSeconds(30);
            while (DateTimeOffset.UtcNow < freshDeadline)
            {
                var listed = await TryListSnapshotObjectsAsync(env, aliveEndpoint);
                if (listed is { } found)
                {
                    objects = found;
                    fresh = found.FirstOrDefault(o =>
                        EtcdSnapshotName.TryParseKey(o.Key, out var taken, out _, out _)
                        && taken > killUnix
                        && !knownKeys.Contains(o.Key));
                }

                var leaderKv = await env.Gateway.GetAsync(aliveEndpoint, "/etcd/leader", ct);
                leaderAfter = leaderKv.IsSuccess && leaderKv.Value is { } claim ? claim.Value : null;
                status = await TryReadStatusAsync(env, aliveEndpoint);
                var leaderValue = leaderAfter ?? "";
                var leaderAlive = leaderValue.Length > 0
                    && new[] { "node1", "node2", "node3" }
                        .Where(n => leaderValue.Contains(n, StringComparison.Ordinal))
                        .Any(n => n != leaderNode);
                if (fresh is not null
                    && status is { State: "OK" }
                    && status.LastObject is { } lastObject
                    && EtcdSnapshotName.TryParseKey(lastObject, out _, out _, out _)
                    && leaderAlive)
                    break;
                await Task.Delay(1000, ct);
            }

            fresh.Should().NotBeNull("a new leader must export a fresh snapshot object after the takeover");

            // Assert-3 (продолжение): барьер целостности — байты свежего объекта
            // хешируются в поле -s его имени
            await AssertChecksumMatchesNameAsync(env, fresh!.Key, ct, aliveEndpoint);

            // Assert-3 (продолжение): объекта сведений нет
            objects.Should().NotContain(o => o.Key.Contains(".meta.json", StringComparison.Ordinal),
                "the .meta.json sidecar object does not exist (§4)");

            // Assert-3 (продолжение): лидер после takeover — живой узел (не
            // убитый), его статус OK, last_object — канонический ключ
            leaderAfter.Should().NotBeNull("the leader key must exist after the takeover");
            var newLeader = new[] { "node1", "node2", "node3" }
                .FirstOrDefault(n => leaderAfter!.Contains(n, StringComparison.Ordinal));
            newLeader.Should().NotBeNull($"leader key must name a circuit node: '{leaderAfter}'");
            newLeader.Should().NotBe(leaderNode, "the dead leader cannot hold the claim after the takeover");
            (await env.Gateway.GetAsync(aliveEndpoint, $"/etcd/instances/{newLeader}", ct))
                .Value.Should().NotBeNull($"the new leader {newLeader} must be alive");

            status.Should().NotBeNull("status key must be readable via the alive node");
            status!.State.Should().Be("OK");
            status.LastObject.Should().NotBeNull("OK-status carries the covered object");
            EtcdSnapshotName.TryParseKey(status.LastObject!, out _, out _, out _).Should().BeTrue(
                $"last_object must be a canonical key, not '{status.LastObject}'");
        }
        finally
        {
            // Возврат узла: контур снова полный для последующих кейсов серии.
            await env.StartNodeAsync(leaderNode);
        }
    }
}
