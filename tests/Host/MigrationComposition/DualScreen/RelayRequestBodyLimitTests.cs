using System.Globalization;
using System.Net;
using ALKAROS.Host.DualScreen;
using ALKAROS.QrOrdering.RelaySecurity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ALKAROS.Host.Tests.DualScreen;

[Collection("Host database password environment")]
public sealed class RelayRequestBodyLimitTests : IDisposable
{
    private const string QrProbePath = "/api/v1/qr/test-echo";
    private readonly string? _originalPassword = Environment.GetEnvironmentVariable("ALKAROS_DB_PASSWORD");
    private readonly string _webRoot = Path.Combine(Path.GetTempPath(), $"alkaros-body-limit-test-{Guid.NewGuid():N}");

    public RelayRequestBodyLimitTests()
    {
        Directory.CreateDirectory(_webRoot);
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), "<!doctype html><html><body>Test</body></html>");
        Environment.SetEnvironmentVariable("ALKAROS_DB_PASSWORD", "test-password");
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("ALKAROS_DB_PASSWORD", _originalPassword);
        if (Directory.Exists(_webRoot))
            Directory.Delete(_webRoot, recursive: true);
    }

    [Fact]
    public async Task ChunkedQrBodyOverTheLimitIsRejectedWithTheTurkishPayloadError()
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(QrPost(new byte[RelayAbusePolicy.MaxPayloadBytes + 1], chunked: true));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Contains("PAYLOAD_TOO_LARGE", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UppercaseChunkedQrBodyOverTheLimitIsRejectedWithTheTurkishPayloadError()
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(QrPost(new byte[RelayAbusePolicy.MaxPayloadBytes + 1], chunked: true, path: "/API/V1/QR/TEST-ECHO"));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Contains("PAYLOAD_TOO_LARGE", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ChunkedQrBodyWithinTheLimitIsNotRejectedForItsSize()
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(QrPost(new byte[RelayAbusePolicy.MaxPayloadBytes], chunked: true));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(RelayAbusePolicy.MaxPayloadBytes.ToString(CultureInfo.InvariantCulture), await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task QrBodyDeclaringExactlyTheLimitIsNotRejectedForItsSize()
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(QrPost(new byte[RelayAbusePolicy.MaxPayloadBytes], chunked: false));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(RelayAbusePolicy.MaxPayloadBytes.ToString(CultureInfo.InvariantCulture), await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task QrBodyDeclaringALengthOverTheLimitIsRejected()
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(QrPost(new byte[RelayAbusePolicy.MaxPayloadBytes + 1], chunked: false));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    private static HttpRequestMessage QrPost(byte[] body, bool chunked, string path = QrProbePath)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new ByteArrayContent(body) };
        request.Headers.TransferEncodingChunked = chunked;
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", "198.51.100.70");
        request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
        return request;
    }

    private async Task<WebApplication> StartAsync()
    {
        var app = DualScreenApplication.Build(new DualScreenOptions(
            "Host=localhost;Database=unused;Username=unused;Password=unused",
            _webRoot,
            "http://127.0.0.1:0",
            [System.Net.IPAddress.Loopback]));
        app.MapPost(QrProbePath, async context =>
        {
            using var buffer = new MemoryStream();
            await context.Request.Body.CopyToAsync(buffer);
            await context.Response.WriteAsync(buffer.Length.ToString(CultureInfo.InvariantCulture));
        });
        await app.StartAsync();
        return app;
    }

    private static HttpClient CreateClient(WebApplication app)
    {
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new HttpClient { BaseAddress = new Uri(address) };
    }
}
