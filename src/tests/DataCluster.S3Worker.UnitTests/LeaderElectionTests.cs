using System.Net;
using System.Text;
using System.Text.Json;
using DataCluster.S3Worker.Core;
using FluentAssertions;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class LeaderElectionTests
{
    private const string BaseUrl = "https://etcd-seed:8080";

    private static string Encode(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

    private static string Claim(string instance, long sinceUnix)
        => $$"""{"instance":"{{instance}}","since_unix":{{sinceUnix}}}""";

    private sealed class LeaderStoreHandler : HttpMessageHandler
    {
        private readonly Func<int, string?, string?>? _beforeRead;
        private readonly bool _unavailable;
        private string? _claimJson;
        public int Reads { get; private set; }
        public int Writes { get; private set; }
        public string? LastWriteBody { get; private set; }

        public LeaderStoreHandler(
            string? initial = null,
            bool unavailable = false,
            Func<int, string?, string?>? beforeRead = null)
        {
            _claimJson = initial;
            _unavailable = unavailable;
            _beforeRead = beforeRead;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (_unavailable)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                { Content = new StringContent("{}", Encoding.UTF8, "application/json") };

            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            var path = request.RequestUri!.AbsolutePath;
            if (path.EndsWith("/settings/read", StringComparison.Ordinal))
            {
                Reads++;
                _claimJson = _beforeRead?.Invoke(Reads, _claimJson) ?? _claimJson;
                var items = _claimJson is null
                    ? """{"items":[]}"""
                    : $$"""{"items":[{"key":"/s3worker/leader","value_b64":"{{Encode(_claimJson)}}","mod_revision":1,"version":1}]}""";
                return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent(items, Encoding.UTF8, "application/json") };
            }

            if (path.EndsWith("/settings", StringComparison.Ordinal))
            {
                Writes++;
                LastWriteBody = body;
                using var doc = JsonDocument.Parse(body);
                var valueB64 = doc.RootElement.GetProperty("items")[0]
                    .GetProperty("value_b64").GetString()!;
                var claimed = Encoding.UTF8.GetString(Convert.FromBase64String(valueB64));
                _claimJson = claimed;
                return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent("""{"written":1}""", Encoding.UTF8, "application/json") };
            }

            throw new InvalidOperationException("unexpected path: " + path);
        }
    }

    [Fact]
    public void ParseAndIsExpired_FollowStrict15SecondBoundary()
    {
        var parsed = LeaderElection.Parse(Encode(Claim("a", 100)));
        parsed.IsSuccess.Should().BeTrue();
        parsed.Value!.Instance.Should().Be("a");
        parsed.Value!.SinceUnix.Should().Be(100);
        LeaderElection.IsExpired(parsed.Value!, 115).Should().BeFalse();
        LeaderElection.IsExpired(parsed.Value!, 116).Should().BeTrue();
        LeaderElection.Parse(Encode("{not-json")).IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void ShouldClaim_AllowsAbsentExpiredAndSelf_WithOrdinalTieBreak()
    {
        var self = LeaderElection.Parse(Encode(Claim("a", 100))).Value!;
        var fresh = LeaderElection.Parse(Encode(Claim("other", 100))).Value!;
        var upper = LeaderElection.Parse(Encode(Claim("B", 100))).Value!;
        var lower = LeaderElection.Parse(Encode(Claim("a", 100))).Value!;
        var older = LeaderElection.Parse(Encode(Claim("a", 99))).Value!;
        var newer = LeaderElection.Parse(Encode(Claim("a", 100))).Value!;

        LeaderElection.ShouldClaim("a", null, 100).Should().BeTrue();
        LeaderElection.ShouldClaim("a", self, 110).Should().BeTrue();
        LeaderElection.ShouldClaim("a", fresh, 115).Should().BeFalse();
        LeaderElection.ShouldClaim("a", fresh, 116).Should().BeTrue();
        LeaderElection.TieBreakCompare(upper, lower).Should().BeLessThan(0);
        LeaderElection.TieBreakCompare(older, newer).Should().BeLessThan(0);
        LeaderElection.ShouldClaim("a", fresh, 100, 100).Should().BeTrue();
        LeaderElection.ShouldClaim("z", fresh, 100, 100).Should().BeFalse();
        // При отставании часов претендента свежий чужой клэйм не вытесняется.
        LeaderElection.ShouldClaim("a", fresh, 100, 90).Should().BeFalse();
    }

    [Fact]
    public async Task EvaluateAsync_AcquiresAbsentKeyAndRenewsOwnKey()
    {
        var handler = new LeaderStoreHandler();
        using var http = new HttpClient(handler);

        var first = await LeaderElection.EvaluateAsync(http, BaseUrl, "a", 1000, CancellationToken.None);
        first.IsSuccess.Should().BeTrue();
        first.Value.ToString().Should().Be("Acquired", first.Error?.Message);
        handler.Writes.Should().Be(1);
        handler.LastWriteBody.Should().Contain(Encode(Claim("a", 1000)));

        var renew = await LeaderElection.EvaluateAsync(http, BaseUrl, "a", 1005, CancellationToken.None);
        renew.IsSuccess.Should().BeTrue();
        renew.Value.ToString().Should().Be("Renewed");
        handler.Writes.Should().Be(2);
    }

    [Fact]
    public async Task EvaluateAsync_LosesToFreshOtherClaimWithoutWriting()
    {
        var handler = new LeaderStoreHandler(Claim("other", 1000));
        using var http = new HttpClient(handler);

        var result = await LeaderElection.EvaluateAsync(http, BaseUrl, "a", 1005, CancellationToken.None);

        result.IsSuccess.Should().BeTrue();
        result.Value.ToString().Should().Be("Lost");
        handler.Writes.Should().Be(0);

        // При равном since_unix запасной tie-break по instance (Ordinal): "a" < "other".
        var tieWinner = new LeaderStoreHandler(Claim("other", 1000));
        using var httpTieWinner = new HttpClient(tieWinner);
        var won = await LeaderElection.EvaluateAsync(httpTieWinner, BaseUrl, "a", 1000, CancellationToken.None);
        won.IsSuccess.Should().BeTrue();
        won.Value.ToString().Should().Be("Acquired");
        tieWinner.Writes.Should().Be(1);

        var tieLoser = new LeaderStoreHandler(Claim("other", 1000));
        using var httpTieLoser = new HttpClient(tieLoser);
        var lost = await LeaderElection.EvaluateAsync(httpTieLoser, BaseUrl, "z", 1000, CancellationToken.None);
        lost.IsSuccess.Should().BeTrue();
        lost.Value.ToString().Should().Be("Lost");
        tieLoser.Writes.Should().Be(0);
    }

    [Fact]
    public async Task EvaluateAsync_TakeoverAfterExpiry_AbortsOnRaceAndUnavailable()
    {
        var expired = new LeaderStoreHandler(Claim("other", 980));
        using var httpExpired = new HttpClient(expired);
        var takeover = await LeaderElection.EvaluateAsync(httpExpired, BaseUrl, "a", 1000, CancellationToken.None);
        takeover.IsSuccess.Should().BeTrue();
        takeover.Value.ToString().Should().Be("Acquired", takeover.Error?.Message);
        expired.Writes.Should().Be(1);

        var raced = new LeaderStoreHandler(
            null, beforeRead: (readNo, current) =>
                readNo == 2 ? Claim("other", 1000) : current);
        using var httpRaced = new HttpClient(raced);
        var lost = await LeaderElection.EvaluateAsync(httpRaced, BaseUrl, "a", 1000, CancellationToken.None);
        lost.IsSuccess.Should().BeTrue();
        lost.Value.ToString().Should().Be("Lost");
        raced.Writes.Should().Be(0);

        using var httpDown = new HttpClient(new LeaderStoreHandler(unavailable: true));
        var unavailable = await LeaderElection.EvaluateAsync(httpDown, BaseUrl, "a", 1000, CancellationToken.None);
        unavailable.IsSuccess.Should().BeTrue();
        unavailable.Value.ToString().Should().Be("Unavailable");
    }
}
