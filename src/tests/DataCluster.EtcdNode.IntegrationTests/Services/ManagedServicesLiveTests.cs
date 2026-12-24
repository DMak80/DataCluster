using System.Text.Json;
using System.Text.Json.Serialization;
using DataCluster.EtcdNode.Core.Etcd;
using DataCluster.EtcdNode.Core.Services;
using DataCluster.EtcdNode.Core.Tls;
using DataCluster.EtcdNode.IntegrationTests.Services;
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
        var hostPort = EtcdNodeServicesEnvironment.ProbeFreeTcpPort();
        try
        {
            await env.PutServiceDeclarationAsync(name, EtcdNodeServicesEnvironment.ProbeImage, hostPort, false);

            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(name), "service Running");
            await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
            {
                var current = await env.InspectServiceAsync(name);
                return current.NetworkSettings.Ports is { } ports
                       && ports.TryGetValue("2379/tcp", out var bindings)
                       && bindings?.Any(b => b?.HostPort == hostPort.ToString()) == true;
            }, "declared host port binding");

            var inspect = await env.InspectServiceAsync(name);

            inspect.State.Running.Should().BeTrue();
            inspect.Config.Hostname.Should().Be(name);
            var network = inspect.NetworkSettings.Networks![env.NetworkName];
            network.Aliases.Should().Contain(name);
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
        try
        {
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage,
                EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), true);
            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(name), "service Running");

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
                var inspect = await env.TryInspectServiceAsync(name);
                var values = inspect?.Config.Env;
                return values is not null
                    && values.Contains($"{ServiceClientEnv.ClientCert(name)}={parsed.CertPem}")
                    && values.Contains($"{ServiceClientEnv.ClientKey(name)}={parsed.KeyPem}")
                    && values.Contains($"{ServiceClientEnv.ClientCa(name)}={server.ClientCaPem}");
            }, "injected client cert/key/CA env in service container");

            var inspect = await env.InspectServiceAsync(name);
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
        try
        {
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage, EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), false);
            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(name), "service Running");
            var before = await env.InspectServiceAsync(name);
            await DockerAsync($"stop {name}", okWhenMissing: false);

            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(name), "stopped service returned Running");
            var after = await env.InspectServiceAsync(name);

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
        try
        {
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage, EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), false);
            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(name), "service Running");
            var before = await env.InspectServiceAsync(name);

            await env.Gateway.PutAsync(
                env.Endpoint, SettingsKeys.ServiceEnv(name, "SCENARIO"), $"drifted-{name}",
                null, TestContext.Current.CancellationToken);

            await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
            {
                var current = await env.TryInspectServiceAsync(name);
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
        try
        {
            var foreignBefore = await env.InspectServiceAsync($"{env.ObjectPrefix}-foreign");
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage, EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), false);
            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(name), "own service Running");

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
        try
        {
            var previousClaim = await env.LeaderClaimAsync();
            previousClaim.Should().Contain("\"instance\":", "the leader is one of test agents");
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage, EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), false);

            await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
            {
                var exists = await DockerAsync($"inspect {name}", okWhenMissing: true);
                return exists.Length > 0;
            }, "docker operation started (service container created)");

            var leaderInstance = JsonSerializer.Deserialize<LeaderClaim>(previousClaim)!.Instance;
            leaderInstance.Should().NotBeNull("leader claim identifies the current leader");
            var leaderName = Enumerable.Range(1, 3)
                .Select(env.NodeName)
                .First(n => leaderInstance!.Contains(n, StringComparison.Ordinal));
            await DockerAsync($"stop {leaderName}", okWhenMissing: false);

            await env.WaitForNewLeaderAsync(previousClaim);
            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(name),
                "new leader finished the service operation");
            var inspect = await env.InspectServiceAsync(name);
            inspect.State.Running.Should().BeTrue();
            inspect.Config.Hostname.Should().Be(name);
        }
        finally
        {
            await env.RestartNodeAsync(1);
            await env.CleanupScenarioAsync("takeover");
        }
    }

    [Fact]
    public async Task RemovingDeclaration_KeepsServiceAndClientCert()
    {
        await env.ResetScenarioAsync("removal");
        var name = env.ServiceName("removal");
        try
        {
            await env.PutServiceDeclarationAsync(
                name, EtcdNodeServicesEnvironment.ProbeImage, EtcdNodeServicesEnvironment.ProbeFreeTcpPort(), true);
            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(name), "service Running");
            await EtcdNodeServicesEnvironment.PollUntilAsync(async () =>
            {
                var cert = await env.Gateway.GetAsync(
                    env.Endpoint, $"/workers/api_tls/clients/{name}", TestContext.Current.CancellationToken);
                return cert.IsSuccess && cert.Value is not null;
            }, "client certificate issued");

            await env.DeleteServiceDeclarationAsync(name);
            await EtcdNodeServicesEnvironment.PollUntilAsync(
                async () => await env.ServiceRunningAsync(name), "service Running after declaration removal");
            var containerAfterDelete = await env.InspectServiceAsync(name);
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
