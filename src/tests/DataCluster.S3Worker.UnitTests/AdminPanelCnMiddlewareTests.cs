using System.Security.Cryptography.X509Certificates;
using DataCluster.EtcdNode.IntegrationTests.Api;
using DataCluster.Shared.Tls;
using DataCluster.S3Worker.App;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace DataCluster.S3Worker.UnitTests;

public sealed class AdminPanelCnMiddlewareTests
{
    private static readonly (string CaPem, string CaKeyPem) Ca = TestPki.GenerateCa("s3worker-api-ca");
    private static readonly (string CaPem, string CaKeyPem) ForeignCa = TestPki.GenerateCa("foreign-api-ca");
    private static readonly (string CertPem, string KeyPem) AdminPanel =
        TestPki.IssueCertificate(Ca.CaPem, Ca.CaKeyPem, "adminpanel");
    private static readonly (string CertPem, string KeyPem) ForeignCaCert =
        TestPki.IssueCertificate(ForeignCa.CaPem, ForeignCa.CaKeyPem, "adminpanel");

    private static async Task<HttpContext> InvokeAsync(string path, X509Certificate2? certificate)
    {
        using var ca = TlsMaterial.LoadPem(Ca.CaPem);
        var options = new ClientCertAuthOptions(true, ca);
        RequestDelegate terminal = ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        };
        var cnMiddleware = new AdminPanelCnMiddleware(terminal);
        var pipeline = new ClientCertAuthMiddleware(cnMiddleware.InvokeAsync, options);
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Connection.ClientCertificate = certificate;
        await pipeline.InvokeAsync(context);
        return context;
    }

    [Fact]
    public async Task ApiWithoutValidClientCertificate_Returns401()
    {
        var noCert = await InvokeAsync("/api/config", null);
        noCert.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);

        using var foreignCaCert = TlsMaterial.LoadPemPair(ForeignCaCert.CertPem, ForeignCaCert.KeyPem);
        var foreignCa = await InvokeAsync("/api/config", foreignCaCert);
        foreignCa.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
    }

    [Fact]
    public async Task ApiWithAdminPanelCn_IsAllowed()
    {
        using var cert = TlsMaterial.LoadPemPair(AdminPanel.CertPem, AdminPanel.KeyPem);
        var context = await InvokeAsync("/api/config", cert);
        context.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task ApiWithForeignCn_Returns403()
    {
        foreach (var cn in new[] { "s3worker", "adminpanel-evil", "adminpanel2", "adminpanel.example" })
        {
            var (certPem, keyPem) = TestPki.IssueCertificate(Ca.CaPem, Ca.CaKeyPem, cn);
            using var cert = TlsMaterial.LoadPemPair(certPem, keyPem);
            var context = await InvokeAsync("/api/config", cert);
            context.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);
        }
    }

    [Fact]
    public async Task HealthzAndMetrics_WithoutClientCertificate_AreOpen()
    {
        var healthz = await InvokeAsync("/healthz", null);
        healthz.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        var metrics = await InvokeAsync("/metrics", null);
        metrics.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
    }
}
