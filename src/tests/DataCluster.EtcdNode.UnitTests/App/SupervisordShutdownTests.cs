using DataCluster.EtcdNode.App;
using FluentAssertions;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests.App;

public class SupervisordShutdownTests
{
    [Fact]
    public void SignalStartInfo_UsesManagedProcessStart_ShTermToPid1()
    {
        var info = SupervisordShutdown.CreateSignalStartInfo();
        info.FileName.Should().Be("/bin/sh");
        info.ArgumentList.Should().Equal("-c", "kill -TERM 1");
        info.UseShellExecute.Should().BeFalse();
    }

    [Fact]
    public async Task StopContainerFromInside_UsesInjectedSignal()
    {
        var calls = 0;
        var shutdown = new SupervisordShutdown(_ => { calls++; return Task.FromResult(DataCluster.Shared.Core.Result.Success()); });
        (await shutdown.StopContainerFromInsideAsync(CancellationToken.None)).IsSuccess.Should().BeTrue();
        calls.Should().Be(1);
    }
}
