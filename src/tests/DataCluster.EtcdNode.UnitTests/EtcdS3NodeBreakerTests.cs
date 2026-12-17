using DataCluster.EtcdNode.Core;
using DataCluster.EtcdNode.UnitTests.Fakes;
using FluentAssertions;
using Xunit;

namespace DataCluster.EtcdNode.UnitTests;

// Circuit-breaker отказавших машин etcd-backup кластера
// (arch/etcdnode/02-snapshots.md §4, §6; §2):
// отказ цели исключает её из перебора на окно 45 с; исключение снимает любой
// ответ машины (включая нормальное «объекта нет»). Состояние эфемерно (память
// процесса) и значимым состоянием цикла не является —
// arch/etcdnode/00-etcd-contract.md §2.
public sealed class EtcdS3NodeBreakerTests
{
    private static readonly DateTimeOffset Start =
        new(2026, 11, 13, 10, 0, 0, TimeSpan.Zero);

    private const string Endpoint = "10.0.0.1:9000";

    // AAA: окно исключения — ровно 45 с; 44 с машина ещё исключена, 46 с — уже нет
    [Fact]
    public void MarkFailed_Excludes_ForWindow()
    {
        // Arrange
        var clock = new FakeTimeProvider(Start);
        var breaker = new EtcdS3NodeBreaker(clock);

        // Act
        breaker.MarkFailed(Endpoint, "connect refused");
        clock.Advance(TimeSpan.FromSeconds(44));
        var excludedAt44 = breaker.IsExcluded(Endpoint, out _);

        clock.Advance(TimeSpan.FromSeconds(2)); // всего 46 с
        var excludedAt46 = breaker.IsExcluded(Endpoint, out _);

        // Assert
        excludedAt44.Should().BeTrue("окно отказа машины — 45 с");
        excludedAt46.Should().BeFalse("после окна цель возвращается в перебор");
    }

    // AAA: любой ответ машины снимает исключение сразу, не дожидаясь конца окна
    [Fact]
    public void MarkSucceeded_ClearsExclusion()
    {
        // Arrange
        var clock = new FakeTimeProvider(Start);
        var breaker = new EtcdS3NodeBreaker(clock);
        breaker.MarkFailed(Endpoint, "timeout");

        // Act
        breaker.MarkSucceeded(Endpoint);
        var excluded = breaker.IsExcluded(Endpoint, out var error);

        // Assert
        excluded.Should().BeFalse();
        error.Should().BeEmpty();
    }

    // AAA: пока окно действует, исключение отдаёт причину ПОСЛЕДНЕГО отказа
    [Fact]
    public void IsExcluded_KeepsLastError()
    {
        // Arrange
        var clock = new FakeTimeProvider(Start);
        var breaker = new EtcdS3NodeBreaker(clock);
        breaker.MarkFailed(Endpoint, "connect refused");
        clock.Advance(TimeSpan.FromSeconds(10));
        breaker.MarkFailed(Endpoint, "second failure");

        // Act
        var excluded = breaker.IsExcluded(Endpoint, out var error);

        // Assert — сохранённая причина участвует в тексте исчерпания целей
        excluded.Should().BeTrue();
        error.Should().Be("second failure");
    }

    // AAA: окно по умолчанию — число канона 45 с (не изобретается в коде пула)
    [Fact]
    public void DefaultWindow_Is45s()
    {
        // Act
        var window = EtcdS3NodeBreaker.DefaultWindow;

        // Assert
        window.Should().Be(TimeSpan.FromSeconds(45));
    }
}
