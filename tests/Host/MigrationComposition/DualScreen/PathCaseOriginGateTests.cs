using System.Net;
using System.Net.Sockets;
using ALKAROS.Host.DualScreen;
using Microsoft.AspNetCore.Builder;
using IPNetwork = Microsoft.AspNetCore.HttpOverrides.IPNetwork;
using Xunit;

namespace ALKAROS.Host.Tests.DualScreen;

/// <summary>
/// Origin gates decide by path prefix. ASP.NET routing matches paths case-insensitively, so a request with
/// an uppercase prefix must not slip past a gate that compares case-sensitively.
/// </summary>
public sealed class PathCaseOriginGateTests
{
    private const string ConnectionString = "Host=127.0.0.1;Port=5432;Database=alkaros;Username=alkaros;Password=not-used";
    private const string DisplayOriginHeader = "X-Alkaros-Origin";
    private static readonly IPNetwork LoopbackRelayNetwork = new(IPAddress.Parse("127.0.0.0"), 8);

    static PathCaseOriginGateTests()
    {
        Environment.SetEnvironmentVariable(DualScreenApplication.KitchenStationEnvironmentVariable, "grill-1");
    }

    private static int FreeLoopbackPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task<WebApplication> Start(int port, IPNetwork? nfcNetwork = null, bool displayOrigin = false)
    {
        var options = new DualScreenOptions(
            ConnectionString,
            WebRoot: string.Empty,
            $"http://127.0.0.1:{port}",
            TrustedProxies: [IPAddress.Loopback],
            ApiOnly: true,
            NfcTrustedNetworks: nfcNetwork is null ? null : new List<IPNetwork> { nfcNetwork },
            CustomerDisplayOriginHeader: displayOrigin ? DisplayOriginHeader : null);
        var app = DualScreenApplication.Build(options);
        await app.StartAsync();
        return app;
    }

    private static async Task<HttpResponseMessage> GetAsync(HttpClient client, int port, string path, string? origin = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{port}{path}");
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.9");
        request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
        if (origin is not null)
            request.Headers.TryAddWithoutValidation(DisplayOriginHeader, origin);

        return await client.SendAsync(request);
    }

    [Theory]
    [InlineData("/API/V1/AUTH/SESSION/CURRENT")]
    [InlineData("/Api/v1/auth/session/current")]
    [InlineData("/API/V1/TERMINALS/00000000-0000-0000-0000-000000000001/CATALOG")]
    [InlineData("/HUBS/customer-display")]
    public async Task AnUppercaseStaffPathFromTheNfcOriginIsRefusedByTheOriginGate(string path)
    {
        var port = FreeLoopbackPort();
        await using var app = await Start(port, LoopbackRelayNetwork);
        using var client = new HttpClient();

        using var response = await GetAsync(client, port, path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("NFC/QR", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/API/V1/NFC/TABLES/00000000-0000-0000-0000-000000000001/CATALOG")]
    [InlineData("/API/V1/QR/MENU")]
    public async Task AnUppercaseNfcOrQrPathFromAMainOriginPeerIsRefusedByTheOriginGate(string path)
    {
        var port = FreeLoopbackPort();
        await using var app = await Start(port, new IPNetwork(IPAddress.Parse("10.99.0.0"), 16));
        using var client = new HttpClient();

        using var response = await GetAsync(client, port, path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("NFC/QR", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TheUppercaseReadinessProbeGetsTheSameLoopbackExemptionAsLowercase()
    {
        var port = FreeLoopbackPort();
        await using var app = await Start(port);
        using var client = new HttpClient();

        using var lower = await client.GetAsync($"http://127.0.0.1:{port}/health/ready");
        using var upper = await client.GetAsync($"http://127.0.0.1:{port}/HEALTH/READY");

        Assert.NotEqual(HttpStatusCode.BadRequest, lower.StatusCode);
        Assert.Equal(lower.StatusCode, upper.StatusCode);
    }

    [Theory]
    [InlineData("/API/V1/QR/MENU")]
    [InlineData("/API/V1/NFC/TABLES/00000000-0000-0000-0000-000000000001/CATALOG")]
    public async Task AnUppercaseQrOrNfcPathFromTheNfcOriginIsNotRefusedByTheOriginGate(string path)
    {
        var port = FreeLoopbackPort();
        await using var app = await Start(port, LoopbackRelayNetwork);
        using var client = new HttpClient();

        using var response = await GetAsync(client, port, path);

        Assert.NotEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain("NFC/QR", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/API/V1/CUSTOMER-DISPLAYS/00000000-0000-0000-0000-000000000001")]
    [InlineData("/HUBS/CUSTOMER-DISPLAY")]
    public async Task AnUppercaseDisplayPathFromTheMainOriginIsRefusedByTheDisplayGate(string path)
    {
        var port = FreeLoopbackPort();
        await using var app = await Start(port, displayOrigin: true);
        using var client = new HttpClient();

        using var response = await GetAsync(client, port, path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("sunulur", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AnUppercaseStaffPathFromTheDisplayOriginIsRefusedByTheDisplayGate()
    {
        var port = FreeLoopbackPort();
        await using var app = await Start(port, displayOrigin: true);
        using var client = new HttpClient();

        using var response = await GetAsync(client, port, "/API/V1/AUTH/SESSION/CURRENT", origin: "display");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("sunulmuyor", await response.Content.ReadAsStringAsync());
    }
}
