using DataCluster.EtcdNode.App.Loops;
using DataCluster.EtcdNode.Core.Membership;
using DataCluster.Shared.Core;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataCluster.EtcdNode.UnitTests.App;

// Оркестрация лидерского тика: обычные отказы накапливаются и не прерывают
// финальную цепочку; упакованная в Result отмена прерывает её до следующей фазы.
public class LeaderTickTests
{
    private static LeaderFacts Facts() => new([], [], []);

    [Fact]
    public async Task MembershipFailure_StillCallsServiceTick()
    {
        var apiTlsCalled = false;
        var serviceCalled = false;
        var tick = new LeaderTick(
            new LeaderTickPhases(
                _ => Task.FromResult(Result<LeaderFacts>.Success(Facts())),
                (_, _) => throw new InvalidOperationException("membership failed"),
                (_, _) => Task.FromResult(Result.Success()),
                (_, _) => Task.FromResult(Result.Success()),
                _ =>
                {
                    apiTlsCalled = true;
                    return Task.FromResult(Result.Success());
                },
                _ =>
                {
                    serviceCalled = true;
                    return Task.FromResult(Result.Success());
                },
                _ => Task.FromResult(Result.Success()),
                _ => Task.FromResult(Result.Success())),
            NullLogger<LeaderTick>.Instance);

        var result = await tick.RunAsync(CancellationToken.None);

        apiTlsCalled.Should().BeTrue("api-tls is called even after membership failure");
        serviceCalled.Should().BeTrue("services are called even after membership failure");
        result.IsSuccess.Should().BeFalse();
        var aggregate = Assert.IsType<AggregateException>(result.Error);
        aggregate.InnerExceptions.Should().Contain(e => e.Message == "membership failed");
    }

    [Fact]
    public async Task CancellationInResult_StopsBeforeFollowingPhases()
    {
        var apiTlsCalled = false;
        var serviceCalled = false;
        var tick = new LeaderTick(
            new LeaderTickPhases(
                _ => Task.FromResult(Result<LeaderFacts>.Failed(
                    new OperationCanceledException("tick canceled"))),
                (_, _) => Task.FromResult(Result.Success()),
                (_, _) => Task.FromResult(Result.Success()),
                (_, _) => Task.FromResult(Result.Success()),
                _ =>
                {
                    apiTlsCalled = true;
                    return Task.FromResult(Result.Success());
                },
                _ =>
                {
                    serviceCalled = true;
                    return Task.FromResult(Result.Success());
                },
                _ => Task.FromResult(Result.Success()),
                _ => Task.FromResult(Result.Success())),
            NullLogger<LeaderTick>.Instance);

        var act = async () => await tick.RunAsync(CancellationToken.None);

        var exception = (await act.Should().ThrowAsync<OperationCanceledException>()).Which;
        exception.Message.Should().Be("tick canceled");
        apiTlsCalled.Should().BeFalse();
        serviceCalled.Should().BeFalse();
    }

    [Fact]
    public async Task CancellationAfterApiTls_DoesNotCallServices()
    {
        var serviceCalled = false;
        var tick = new LeaderTick(
            new LeaderTickPhases(
                _ => Task.FromResult(Result<LeaderFacts>.Success(Facts())),
                (_, _) => Task.FromResult(Result.Success()),
                (_, _) => Task.FromResult(Result.Success()),
                (_, _) => Task.FromResult(Result.Success()),
                _ => Task.FromResult(Result.Failed(
                    new OperationCanceledException("api tls canceled"))),
                _ =>
                {
                    serviceCalled = true;
                    return Task.FromResult(Result.Success());
                },
                _ => Task.FromResult(Result.Success()),
                _ => Task.FromResult(Result.Success())),
            NullLogger<LeaderTick>.Instance);

        var act = async () => await tick.RunAsync(CancellationToken.None);

        (await act.Should().ThrowAsync<OperationCanceledException>())
            .Which.Message.Should().Be("api tls canceled");
        serviceCalled.Should().BeFalse();
    }

    // Задача 8: фаза доставки пароля вызывается лидерским тиком (после supervisor).
    [Fact]
    public async Task PasswordPhase_IsCalled_ByLeaderTick()
    {
        var passwordCalled = false;
        var tick = new LeaderTick(
            new LeaderTickPhases(
                _ => Task.FromResult(Result<LeaderFacts>.Success(Facts())),
                (_, _) => Task.FromResult(Result.Success()),
                (_, _) => Task.FromResult(Result.Success()),
                (_, _) =>
                {
                    passwordCalled = true;
                    return Task.FromResult(Result.Success());
                },
                _ => Task.FromResult(Result.Success()),
                _ => Task.FromResult(Result.Success()),
                _ => Task.FromResult(Result.Success()),
                _ => Task.FromResult(Result.Success())),
            NullLogger<LeaderTick>.Instance);

        var result = await tick.RunAsync(CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        passwordCalled.Should().BeTrue("фаза password вызывается лидером");
    }
}
