using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.IntegrationTests.Services;
using DataCluster.Shared.Etcd.Client;
using Xunit;

namespace DataCluster.EtcdNode.IntegrationTests.Services;

// T10: docker-факты e-services на живом контуре (arch/etcdnode/processes/
// e-services.md §4–§8). Полный teardown фикстуры, поcценарная own-only чистка.
[Collection(EtcdNodeServicesCollection.Name)]
public sealed class ManagedServicesLiveTests(EtcdNodeServicesEnvironment env)
{
    [Fact]
    public async Task Leader_CreatesAndStartsService()
    {
        await env.ResetScenarioAsync("create");
        var name = env.ServiceName("create");
        var containerName = env.ServiceContainerName("create");
        var hostPort = EtcdNodeServicesEnvironment.ProbeFreeTcpPort();
        try
        {
            await env.PutServiceDeclarationAsync(name, EtcdNodeServicesEnvironment.ProbeImage, hostPort, false);

            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(containerName), "service Running");
            await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
            {
                var current = await env.InspectServiceAsync(containerName);
                return current.NetworkSettings.Ports is { } ports
                       && ports.TryGetValue("2379/tcp", out var bindings)
                       && bindings?.Any(b => b?.HostPort == hostPort.ToString()) == true;
            }, "declared host port binding");

            var inspect = await env.InspectServiceAsync(containerName);

            inspect.State.Running.Should().BeTrue();
            containerName.Should().Be($"{name}-{env.InstallationIdHex}");
            inspect.Config.Hostname.Should().Be(containerName);
            var network = inspect.NetworkSettings.Networks![env.NetworkName];
            network.Aliases.Should().Contain(containerName);
            inspect.NetworkSettings.Ports!["2379/tcp"].Should().OnlyContain(b => b.HostPort == hostPort.ToString());
            inspect.Config.Env.Should().Contain($"SCENARIO={name}");
            inspect.HostConfig.RestartPolicy.Name.Should().Be("unless-stopped",
                "managed service policy is preserved (06-node-supervision.md §5)");
            inspect.Config.Labels.Should().NotBeNull();
        }
        finally
        {
            await env.CleanupScenarioAsync("create");
        }
    }

    [Fact]
    public async Task Leader_InjectsClientCertKeyAndCaIntoApiClientServiceEnv()
    {
        await env.ResetScenarioAsync("inject");
        var name = env.ServiceName("inject");
        var containerName = env.ServiceContainerName("inject");
        try
        {
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage,
                EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), true);
            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(containerName), "service Running");

            var clientKey = $"/workers/api_tls/clients/{name}";
            await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
            {
                var ct = TestContext.Current.CancellationToken;
                var read = await env.Gateway.GetAsync(env.Endpoint, clientKey, ct);
                var parsed = read.IsSuccess && read.Value is not null
                    ? ApiTlsJson.ParseClient(read.Value.Value) : null;
                var serverRead = await env.Gateway.GetAsync(
                    env.Endpoint, EtcdDomainKeys.CertKey, ct);
                var server = serverRead.IsSuccess && serverRead.Value is not null
                    ? ApiTlsJson.ParseServer(serverRead.Value.Value) : null;
                if (parsed is null || server?.ClientCaPem is null)
                    return false;
                var inspect = await env.TryInspectServiceAsync(containerName);
                var values = inspect?.Config.Env;
                return values is not null
                    && values.Contains($"{ServiceClientEnv.ClientCert(name)}={parsed.CertPem}")
                    && values.Contains($"{ServiceClientEnv.ClientKey(name)}={parsed.KeyPem}")
                    && values.Contains($"{ServiceClientEnv.ClientCa(name)}={server.ClientCaPem}");
            }, "injected client cert/key/CA env in service container");

            var inspect = await env.InspectServiceAsync(containerName);
            inspect.Config.Env.Should().Contain($"SCENARIO={name}");
            inspect.HostConfig.RestartPolicy.Name.Should().Be("unless-stopped");
        }
        finally
        {
            await env.CleanupScenarioAsync("inject");
        }
    }

    [Fact]
    public async Task Leader_StartsStoppedService()
    {
        await env.ResetScenarioAsync("stopped");
        var name = env.ServiceName("stopped");
        var containerName = env.ServiceContainerName("stopped");
        try
        {
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage, EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), false);
            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(containerName), "service Running");
            var before = await env.InspectServiceAsync(containerName);
            await DockerAsync($"stop {containerName}", okWhenMissing: false);

            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(containerName), "stopped service returned Running");
            var after = await env.InspectServiceAsync(containerName);

            after.State.Running.Should().BeTrue();
            after.Id.Should().Be(before.Id, "stopped service is started, not recreated");
        }
        finally
        {
            await env.CleanupScenarioAsync("stopped");
        }
    }

    [Fact]
    public async Task Leader_ReplacesDriftedService()
    {
        await env.ResetScenarioAsync("drift");
        var name = env.ServiceName("drift");
        var containerName = env.ServiceContainerName("drift");
        try
        {
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage, EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), false);
            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(containerName), "service Running");
            var before = await env.InspectServiceAsync(containerName);

            await env.Gateway.PutAsync(
                env.Endpoint, SettingsKeys.ServiceEnv(name, "SCENARIO"), $"drifted-{name}",
                null, TestContext.Current.CancellationToken);

            await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
            {
                var current = await env.TryInspectServiceAsync(containerName);
                return current is not null
                       && !current.Id.StartsWith(before.Id, StringComparison.Ordinal)
                       && current.Config.Env!.Contains($"SCENARIO=drifted-{name}");
            }, "replacement container with new env");
        }
        finally
        {
            await env.CleanupScenarioAsync("drift");
        }
    }

    [Fact]
    public async Task Leader_DoesNotTouchForeignContainer()
    {
        await env.ResetScenarioAsync("foreign");
        var name = env.ServiceName("foreign");
        var containerName = env.ServiceContainerName("foreign");
        try
        {
            var foreignBefore = await env.InspectServiceAsync($"{env.ObjectPrefix}-foreign");
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage, EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), false);
            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(containerName), "own service Running");

            var foreignAfter = await env.InspectServiceAsync($"{env.ObjectPrefix}-foreign");

            foreignAfter.Id.Should().Be(foreignBefore.Id, "agent touches only declared service names");
            foreignAfter.State.StartedAt.Should().Be(foreignBefore.State.StartedAt);
        }
        finally
        {
            await env.CleanupScenarioAsync("foreign");
        }
    }

    [Fact]
    public async Task LeaderTakenOver_FinishesServiceOperation()
    {
        await env.ResetScenarioAsync("takeover");
        var name = env.ServiceName("takeover");
        var containerName = env.ServiceContainerName("takeover");
        int? stoppedNodeIndex = null;
        try
        {
            var previousClaim = await env.LeaderClaimAsync();
            previousClaim.Should().Contain("\"instance\":", "the leader is one of test agents");
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage, EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), false);

            await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
            {
                var exists = await DockerAsync($"inspect {containerName}", okWhenMissing: true);
                return exists.Length > 0;
            }, "docker operation started (service container created)");

            var leaderInstance = JsonSerializer.Deserialize<LeaderClaim>(previousClaim)!.Instance;
            leaderInstance.Should().NotBeNull("leader claim identifies the current leader");
            stoppedNodeIndex = Enumerable.Range(1, 3)
                .First(i => leaderInstance!.Contains(env.NodeName(i), StringComparison.Ordinal));
            var leaderName = env.NodeName(stoppedNodeIndex.Value);
            await DockerAsync($"stop {leaderName}", okWhenMissing: false);

            await env.WaitForNewLeaderAsync(previousClaim);
            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(containerName),
                "new leader finished the service operation");
            var inspect = await env.InspectServiceAsync(containerName);
            inspect.State.Running.Should().BeTrue();
            inspect.Config.Hostname.Should().Be(containerName);
        }
        finally
        {
            if (stoppedNodeIndex is { } index)
                await env.RestartNodeAsync(index);
            await env.CleanupScenarioAsync("takeover");
        }
    }

    [Fact]
    public async Task RemovingDeclaration_KeepsServiceAndClientCert()
    {
        await env.ResetScenarioAsync("removal");
        var name = env.ServiceName("removal");
        var containerName = env.ServiceContainerName("removal");
        try
        {
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage, EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), true);
            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(containerName), "service Running");
            await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
            {
                var cert = await env.Gateway.GetAsync(
                    env.Endpoint, $"/workers/api_tls/clients/{name}", TestContext.Current.CancellationToken);
                return cert.IsSuccess && cert.Value is not null;
            }, "client certificate issued");

            await env.DeleteServiceDeclarationAsync(name);
            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(containerName), "service Running after declaration removal");
            var containerAfterDelete = await env.InspectServiceAsync(containerName);
            var certAfterDelete = await env.Gateway.GetAsync(
                env.Endpoint, $"/workers/api_tls/clients/{name}", TestContext.Current.CancellationToken);

            containerAfterDelete.State.Running.Should().BeTrue("declaration removal is not a destructive action");
            certAfterDelete.Value.Should().NotBeNull("client cert outlives its declaration");
        }
        finally
        {
            await env.CleanupScenarioAsync("removal");
        }
    }

    [Fact]
    public async Task Leader_UsesDeclaredHostPort_NoDriftAcrossTicks()
    {
        await env.ResetScenarioAsync("declared-port");
        var name = env.ServiceName("declared-port");
        var containerName = env.ServiceContainerName("declared-port");
        var hostPort = EtcdNodeServicesEnvironment.ProbeFreeTcpPort();
        try
        {
            await env.PutServiceDeclarationAsync(name, EtcdNodeServicesEnvironment.ProbeImage, hostPort, false);

            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(containerName), "service Running");
            await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
            {
                var current = await env.InspectServiceAsync(containerName);
                return current.NetworkSettings.Ports is { } ports
                       && ports.TryGetValue("2379/tcp", out var bindings)
                       && bindings?.Any(b => b?.HostPort == hostPort.ToString()) == true;
            }, "declared host port binding");

            var first = await env.InspectServiceAsync(containerName);
            var firstBindings = first.NetworkSettings.Ports!["2379/tcp"];
            firstBindings.Should().NotBeNullOrEmpty();
            firstBindings!.Any(b => b.HostPort == hostPort.ToString()).Should().BeTrue();
            firstBindings.Should().OnlyContain(b => b.HostPort == hostPort.ToString());

            var window = await ScanIntervalWindowAsync(env);
            var start = DateTimeOffset.UtcNow;
            await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
            {
                var cur = await env.InspectServiceAsync(containerName);
                cur.Id.Should().Be(first.Id, "declared host port must not trigger container recreation");
                var bindings = cur.NetworkSettings.Ports!["2379/tcp"];
                bindings.Should().NotBeNullOrEmpty();
                bindings!.Any(b => b.HostPort == hostPort.ToString()).Should().BeTrue();
                bindings.Should().OnlyContain(b => b.HostPort == hostPort.ToString(),
                    "declared host port binding must stay unchanged");
                return DateTimeOffset.UtcNow - start >= window;
            }, $"no drift during {window.TotalSeconds} s window of scanIntervalSec ticks");

            var final = await env.InspectServiceAsync(containerName);
            var finalBindings = final.NetworkSettings.Ports!["2379/tcp"];
            finalBindings.Should().NotBeNullOrEmpty();
            finalBindings!.Any(b => b.HostPort == hostPort.ToString()).Should().BeTrue();
            finalBindings.Should().OnlyContain(b => b.HostPort == hostPort.ToString());
            final.State.Running.Should().BeTrue();
            final.Id.Should().Be(first.Id);
            final.Config.Env.Should().Contain($"SCENARIO={name}");
            final.HostConfig.RestartPolicy.Name.Should().Be("unless-stopped");
        }
        finally
        {
            await env.CleanupScenarioAsync("declared-port");
        }
    }

    [Fact]
    public async Task Leader_DynamicHostPort_WritesActualOnce_NoDriftAcrossTicks()
    {
        await env.ResetScenarioAsync("dynamic-port");
        var name = env.ServiceName("dynamic-port");
        var containerName = env.ServiceContainerName("dynamic-port");
        var hostKey = SettingsKeys.ServicePortHost(name, 0);
        try
        {
            await env.PutServiceDeclarationAsync(name, EtcdNodeServicesEnvironment.ProbeImage, null, false);

            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(containerName), "service Running");

            Kv? writtenKv = null;
            await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
            {
                var ct = TestContext.Current.CancellationToken;
                var read = await env.Gateway.GetAsync(env.Endpoint, hostKey, ct);
                if (!read.IsSuccess || read.Value is null)
                    return false;
                if (!int.TryParse(read.Value.Value, out var writtenPort)
                    || writtenPort is not (> 0 and <= 65535))
                    return false;
                writtenKv = read.Value;
                return true;
            }, "declared host port key");

            writtenKv.Should().NotBeNull();
            var writtenValue = writtenKv!.Value;
            var writtenRevision = writtenKv!.ModRevision;

            var first = await env.InspectServiceAsync(containerName);
            var firstBindings = first.NetworkSettings.Ports!["2379/tcp"];
            firstBindings.Should().NotBeNullOrEmpty();
            var actual = firstBindings![0].HostPort;
            int.TryParse(actual, out var actualPort).Should().BeTrue("actual host port must be numeric");
            actualPort.Should().BeGreaterThan(0, "docker must assign a positive host port");
            firstBindings.Any(b => b.HostPort == actual).Should().BeTrue();
            firstBindings.Should().OnlyContain(b => b.HostPort == actual,
                "all published bindings must use the same actual host port");
            int.Parse(writtenValue).Should().Be(actualPort,
                "declared host port key must capture the actual docker-assigned host port");
            first.Config.Env.Should().Contain($"SCENARIO={name}");

            var window = await ScanIntervalWindowAsync(env);
            var start = DateTimeOffset.UtcNow;
            await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
            {
                var ct = TestContext.Current.CancellationToken;
                var cur = await env.InspectServiceAsync(containerName);
                cur.Id.Should().Be(first.Id, "dynamic host port must not trigger container recreation");
                var bindings = cur.NetworkSettings.Ports!["2379/tcp"];
                bindings.Should().NotBeNullOrEmpty();
                bindings!.Any(b => b.HostPort == actual).Should().BeTrue();
                bindings.Should().OnlyContain(b => b.HostPort == actual,
                    "dynamic host port binding must stay unchanged");
                var read = await env.Gateway.GetAsync(env.Endpoint, hostKey, ct);
                read.IsSuccess.Should().BeTrue(read.Error?.Message);
                read.Value.Should().NotBeNull("declared host port key must stay present");
                read.Value!.Value.Should().Be(writtenValue, "declared host port key must not be rewritten");
                read.Value!.ModRevision.Should().Be(writtenRevision,
                    "declared host port key must be written once (write-once)");
                return DateTimeOffset.UtcNow - start >= window;
            }, $"no drift during {window.TotalSeconds} s window of scanIntervalSec ticks");

            var final = await env.InspectServiceAsync(containerName);
            var finalRead = await env.Gateway.GetAsync(
                env.Endpoint, hostKey, TestContext.Current.CancellationToken);
            finalRead.IsSuccess.Should().BeTrue(finalRead.Error?.Message);
            finalRead.Value.Should().NotBeNull();
            final.State.Running.Should().BeTrue();
            final.Id.Should().Be(first.Id);
            var finalBindings = final.NetworkSettings.Ports!["2379/tcp"];
            finalBindings.Should().NotBeNullOrEmpty();
            finalBindings!.Any(b => b.HostPort == actual).Should().BeTrue();
            finalBindings.Should().OnlyContain(b => b.HostPort == actual);
            finalRead.Value!.Value.Should().Be(writtenValue);
            finalRead.Value!.ModRevision.Should().Be(writtenRevision);
            final.Config.Env.Should().Contain($"SCENARIO={name}");
            final.HostConfig.RestartPolicy.Name.Should().Be("unless-stopped");
        }
        finally
        {
            await env.CleanupScenarioAsync("dynamic-port");
        }
    }

    private static async Task<TimeSpan> ScanIntervalWindowAsync(EtcdNodeServicesEnvironment env)
    {
        var read = await env.Gateway.GetAsync(
            env.Endpoint, SettingsKeys.LoopsScanIntervalSec, TestContext.Current.CancellationToken);
        read.IsSuccess.Should().BeTrue(read.Error?.Message);
        read.Value.Should().NotBeNull("scanIntervalSec must be declared in etcd");
        int.TryParse(read.Value!.Value, out var seconds).Should().BeTrue(
            $"scanIntervalSec must be an integer, actual='{read.Value!.Value}'");
        seconds.Should().BeGreaterThan(0, "scanIntervalSec must be positive");
        return TimeSpan.FromSeconds(3 * seconds);
    }

    private static async Task<string> DockerAsync(string args, bool okWhenMissing)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("docker", args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = System.Diagnostics.Process.Start(psi)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None);
        if (process.ExitCode == 0)
            return await stdoutTask;
        if (okWhenMissing)
            return "";
        throw new ApplicationException($"docker {args} exited {process.ExitCode}: {await stderrTask}");
    }

    private sealed record LeaderClaim([property: JsonPropertyName("instance")] string? Instance, [property: JsonPropertyName("since_unix")] long SinceUnix);
}
