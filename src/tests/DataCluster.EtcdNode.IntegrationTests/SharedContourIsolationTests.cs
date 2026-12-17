using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests;

[Collection(EtcdNodeCollection.Name)]
public sealed class SharedContourIsolationTests(EtcdNodeEnvironment env)
{
    // N25/N27/N42: чужой контейнер и том etcd-node-* в другой сети (label etcdnode=member)
    // не сироты общего контура и не сносятся (у агентов общего контура нет docker-доступа;
    // production orphan-cleanup глобален по канону и в общем контуре не исполняется).
    // N43: sentinel — КАНОНИЧЕСКИЙ managed-объект etcd-node-<k> с большим числовым k
    // (100000 + hex(RunTag[..6])): production-парсер OrphanCleanupAsync/int.TryParse
    // признаёт его managed-узлом, но k уникален на прогон и не пересекается с реальными
    // k малого диапазона (1..7); уборка в finally — только own созданное (флаги + label).
    [Fact]
    public async Task ForeignContourObjects_InOtherNetwork_AreNotRemovedBySharedContour()
    {
        var ct = TestContext.Current.CancellationToken;
        var suffix = env.RunTag;
        var sentinelK = 100000 + Convert.ToInt32(suffix[..6], 16); // 100000..16877515, не 1..7
        var foreignNetwork = $"foreign-{suffix}";
        var sentinelName = $"etcd-node-{sentinelK}";
        var sentinelVolume = $"etcd-node-{sentinelK}-data";
        var createdNetwork = false;
        var createdContainer = false;
        var createdVolume = false;
        try
        {
            await env.DockerCliAsync($"network create {foreignNetwork}");
            createdNetwork = true;
            // Уникальные имена: если объект с таким именем уже существует (аномальный
            // остаток того же RunTag) — падаем до создания, не переиспользуем и не удаляем.
            (await env.DockerCliAsync($"volume create --label etcdnode=member {sentinelVolume}")).Trim()
                .Should().Be(sentinelVolume);
            createdVolume = true;
            await env.DockerCliAsync(
                $"create --name {sentinelName} --label etcdnode=member --network {foreignNetwork} --volume {sentinelVolume}:/data datacluster/etcdnode:dev");
            createdContainer = true;
            // Окно наблюдения ≥2 тиков ScanIntervalSec=1: агент общего контура не удаляет чужое.
            await Task.Delay(TimeSpan.FromSeconds(5), ct);

            (await env.DockerCliAsync($"ps -a --filter name=^/{sentinelName}$ --format \"{{{{.Names}}}}\"")).Trim()
                .Should().Be(sentinelName, "foreign container of another network must survive the shared contour run");
            (await env.DockerCliAsync($"volume inspect {sentinelVolume} --format \"{{{{.Name}}}}\"")).Trim()
                .Should().Be(sentinelVolume, "foreign volume must survive the shared contour run");
        }
        finally
        {
            // Own-only уборка: удаляем только созданные этим тестом объекты и только
            // после проверки, что имя/сеть/label — наши (RunTag), чужие не трогаем.
            if (createdContainer)
            {
                var labels = await env.DockerCliAsync(
                    $"inspect --format \"{{{{.Config.Labels.etcdnode}}}}\" {sentinelName}");
                if (labels.Trim() == "member")
                    await env.DockerCliAsync($"rm -f {sentinelName}");
            }
            if (createdVolume)
            {
                var labels = await env.DockerCliAsync(
                    $"volume inspect {sentinelVolume} --format \"{{{{.Labels.etcdnode}}}}\"");
                if (labels.Trim() == "member")
                    await env.DockerCliAsync($"volume rm {sentinelVolume}");
            }
            if (createdNetwork)
                await env.DockerCliAsync($"network rm {foreignNetwork}");
        }
    }
}
