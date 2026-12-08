using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ALKAROS.Host.Composition;
using ALKAROS.Host.DualScreen;
using ALKAROS.Host.Tests.Fixtures;
using ALKAROS.Identity.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace ALKAROS.Host.Tests.DualScreen;

[Collection("Host database password environment")]
public sealed class DualScreenLockTests : IAsyncLifetime
{
    private const string Password = "Test-password-42";
    private const string Pin = "4829";
    private readonly TestDatabase _database = new();
    private readonly string _webRoot = Path.Combine(Path.GetTempPath(), $"alkaros-lock-{Guid.NewGuid():N}");
    private NpgsqlDataSource? _dataSource;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_webRoot);
        await File.WriteAllTextAsync(Path.Combine(_webRoot, "index.html"), "<!doctype html>");
        await _database.InitializeAsync();
        var root = FindRepositoryRoot();
        var exit = HostComposition.Run(
            new HostCompositionOptions(
                Path.Combine(root, "database", "MigrationComposition", "order.json"),
                Path.Combine(root, "database", "migrations"),
                _database.PsqlOptions),
            TextWriter.Null);
        Assert.Equal(HostExitCode.Success, exit);
        _dataSource = NpgsqlDataSource.Create(CreateConnectionString());
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
            await _dataSource.DisposeAsync();
        await _database.DisposeAsync();
        Directory.Delete(_webRoot, recursive: true);
    }

    [Fact]
    public async Task ALockedSessionAnswers423ToItsOwnCookieUntilTheCorrectPinUnlocksIt()
    {
        const string ip = "198.51.100.61";
        var terminalId = Guid.NewGuid();
        await SeedUserAsync(Guid.NewGuid());
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var cookie = await LoginAsync(client, terminalId, ip);
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, $"/api/v1/auth/pin?terminalId={terminalId:D}", cookie, ip, new { currentPassword = Password, pin = Pin })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, $"/api/v1/auth/lock?terminalId={terminalId:D}", cookie, ip, new { })).StatusCode);

        using var session = CreateForwardedRequest(HttpMethod.Get, $"/api/v1/auth/session?terminalId={terminalId:D}", ip, cookie);
        using var sessionResponse = await client.SendAsync(session);
        Assert.Equal(HttpStatusCode.Locked, sessionResponse.StatusCode);
        Assert.Equal("SESSION_LOCKED", await ErrorCodeAsync(sessionResponse));
    }

    [Fact]
    public async Task LockStatusReportsTheLockAndLogoutStillWorksWhileLocked()
    {
        const string ip = "198.51.100.62";
        var terminalId = Guid.NewGuid();
        await SeedUserAsync(Guid.NewGuid());
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var cookie = await LoginAsync(client, terminalId, ip);
        await SendJsonAsync(client, $"/api/v1/auth/pin?terminalId={terminalId:D}", cookie, ip, new { currentPassword = Password, pin = Pin });
        await SendJsonAsync(client, $"/api/v1/auth/lock?terminalId={terminalId:D}", cookie, ip, new { });

        using var status = CreateForwardedRequest(HttpMethod.Get, $"/api/v1/auth/lock-status?terminalId={terminalId:D}", ip, cookie);
        using var statusResponse = await client.SendAsync(status);
        Assert.Equal(HttpStatusCode.OK, statusResponse.StatusCode);
        Assert.True((await statusResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("locked").GetBoolean());

        Assert.Equal(HttpStatusCode.NoContent, (await SendJsonAsync(client, $"/api/v1/auth/logout?terminalId={terminalId:D}", cookie, ip, new { })).StatusCode);
    }

    [Fact]
    public async Task RemovingTheCookieDoesNotGiveAnotherWayIntoALockedDevice()
    {
        const string ip = "198.51.100.63";
        var terminalId = Guid.NewGuid();
        await SeedUserAsync(Guid.NewGuid());
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var cookie = await LoginAsync(client, terminalId, ip);
        await SendJsonAsync(client, $"/api/v1/auth/pin?terminalId={terminalId:D}", cookie, ip, new { currentPassword = Password, pin = Pin });
        await SendJsonAsync(client, $"/api/v1/auth/lock?terminalId={terminalId:D}", cookie, ip, new { });

        using var withoutCookie = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/terminals/{terminalId:D}/catalog");
        AddTrustedForwarding(withoutCookie, ip);
        using var withoutCookieResponse = await client.SendAsync(withoutCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, withoutCookieResponse.StatusCode);

        using var withCookie = CreateForwardedRequest(HttpMethod.Get, $"/api/v1/terminals/{terminalId:D}/catalog", ip, cookie);
        using var withCookieResponse = await client.SendAsync(withCookie);
        Assert.Equal(HttpStatusCode.Locked, withCookieResponse.StatusCode);
    }

    [Fact]
    public async Task TheLockSurvivesAHostRestart()
    {
        const string ip = "198.51.100.64";
        var terminalId = Guid.NewGuid();
        await SeedUserAsync(Guid.NewGuid());
        var cookie = string.Empty;
        await using (var first = await StartAsync())
        {
            using var client = CreateClient(first);
            cookie = await LoginAsync(client, terminalId, ip);
            await SendJsonAsync(client, $"/api/v1/auth/pin?terminalId={terminalId:D}", cookie, ip, new { currentPassword = Password, pin = Pin });
            await SendJsonAsync(client, $"/api/v1/auth/lock?terminalId={terminalId:D}", cookie, ip, new { });
        }

        await using var restarted = await StartAsync();
        using var restartedClient = CreateClient(restarted);
        using var session = CreateForwardedRequest(HttpMethod.Get, $"/api/v1/auth/session?terminalId={terminalId:D}", ip, cookie);
        using var sessionResponse = await restartedClient.SendAsync(session);
        Assert.Equal(HttpStatusCode.Locked, sessionResponse.StatusCode);
    }

    [Fact]
    public async Task AWrongPinKeepsTheLockAndFiveWrongPinsStillEndTheSession()
    {
        const string ip = "198.51.100.65";
        var terminalId = Guid.NewGuid();
        await SeedUserAsync(Guid.NewGuid());
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var cookie = await LoginAsync(client, terminalId, ip);
        await SendJsonAsync(client, $"/api/v1/auth/pin?terminalId={terminalId:D}", cookie, ip, new { currentPassword = Password, pin = Pin });
        await SendJsonAsync(client, $"/api/v1/auth/lock?terminalId={terminalId:D}", cookie, ip, new { });

        using var wrong = await SendJsonAsync(client, $"/api/v1/auth/unlock?terminalId={terminalId:D}", cookie, ip, new { pin = "7351" });
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Equal("INVALID_PIN", await ErrorCodeAsync(wrong));
        using var stillLocked = CreateForwardedRequest(HttpMethod.Get, $"/api/v1/auth/session?terminalId={terminalId:D}", ip, cookie);
        using var stillLockedResponse = await client.SendAsync(stillLocked);
        Assert.Equal(HttpStatusCode.Locked, stillLockedResponse.StatusCode);

        // Five wrong PINs answer INVALID_PIN; the sixth call is the one refused by the PIN lock.
        for (var attempt = 0; attempt < 4; attempt++)
            await SendJsonAsync(client, $"/api/v1/auth/unlock?terminalId={terminalId:D}", cookie, ip, new { pin = "7351" });
        using var lockedOut = await SendJsonAsync(client, $"/api/v1/auth/unlock?terminalId={terminalId:D}", cookie, ip, new { pin = "7351" });
        Assert.Equal(HttpStatusCode.Locked, lockedOut.StatusCode);
        Assert.Equal("PIN_LOCKED", await ErrorCodeAsync(lockedOut));
        using var revoked = CreateForwardedRequest(HttpMethod.Get, $"/api/v1/auth/session?terminalId={terminalId:D}", ip, cookie);
        using var revokedResponse = await client.SendAsync(revoked);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedResponse.StatusCode);
    }

    [Fact]
    public async Task TheCorrectPinUnlocksAndTheSameUserContinuesWithARotatedCookie()
    {
        const string ip = "198.51.100.66";
        var terminalId = Guid.NewGuid();
        await SeedUserAsync(Guid.NewGuid());
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var cookie = await LoginAsync(client, terminalId, ip);
        await SendJsonAsync(client, $"/api/v1/auth/pin?terminalId={terminalId:D}", cookie, ip, new { currentPassword = Password, pin = Pin });
        Assert.Equal(HttpStatusCode.OK, (await SendJsonAsync(client, $"/api/v1/auth/lock?terminalId={terminalId:D}", cookie, ip, new { })).StatusCode);
        using (var locked = CreateForwardedRequest(HttpMethod.Get, $"/api/v1/auth/session?terminalId={terminalId:D}", ip, cookie))
        using (var lockedResponse = await client.SendAsync(locked))
            Assert.Equal(HttpStatusCode.Locked, lockedResponse.StatusCode);

        using var unlock = await SendJsonAsync(client, $"/api/v1/auth/unlock?terminalId={terminalId:D}", cookie, ip, new { pin = Pin });
        Assert.Equal(HttpStatusCode.OK, unlock.StatusCode);
        var rotated = unlock.Headers.GetValues("Set-Cookie")
            .Single(value => value.StartsWith(DualScreenApplication.CashierCookieName + "=", StringComparison.Ordinal))
            .Split(';', 2)[0];

        using var session = CreateForwardedRequest(HttpMethod.Get, $"/api/v1/auth/session?terminalId={terminalId:D}", ip, rotated);
        using var sessionResponse = await client.SendAsync(session);
        Assert.Equal(HttpStatusCode.OK, sessionResponse.StatusCode);

        using var old = CreateForwardedRequest(HttpMethod.Get, $"/api/v1/auth/session?terminalId={terminalId:D}", ip, cookie);
        using var oldResponse = await client.SendAsync(old);
        Assert.Equal(HttpStatusCode.Unauthorized, oldResponse.StatusCode);
    }

    [Fact]
    public async Task LockingWithoutAPinIsRefused()
    {
        const string ip = "198.51.100.67";
        var terminalId = Guid.NewGuid();
        await SeedUserAsync(Guid.NewGuid());
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var cookie = await LoginAsync(client, terminalId, ip);

        using var response = await SendJsonAsync(client, $"/api/v1/auth/lock?terminalId={terminalId:D}", cookie, ip, new { });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("PIN_NOT_SET", await ErrorCodeAsync(response));
    }

    [Fact]
    public async Task ALoginByAnotherUserRevokesTheLockedSessionInTheSameBrowser()
    {
        const string ip = "198.51.100.68";
        var terminalId = Guid.NewGuid();
        await SeedUserAsync(Guid.NewGuid());
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var cookie = await LoginAsync(client, terminalId, ip);
        await SendJsonAsync(client, $"/api/v1/auth/pin?terminalId={terminalId:D}", cookie, ip, new { currentPassword = Password, pin = Pin });
        await SendJsonAsync(client, $"/api/v1/auth/lock?terminalId={terminalId:D}", cookie, ip, new { });
        await SeedUserAsync(Guid.NewGuid(), "supervisor-login", "Other Cashier");

        using var login = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent(new { terminalId, username = "supervisor-login", password = Password }),
        };
        login.Headers.TryAddWithoutValidation("Cookie", cookie);
        AddTrustedForwarding(login, ip);
        using var loginResponse = await client.SendAsync(login);
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);

        using var old = CreateForwardedRequest(HttpMethod.Get, $"/api/v1/auth/session?terminalId={terminalId:D}", ip, cookie);
        using var oldResponse = await client.SendAsync(old);
        Assert.Equal(HttpStatusCode.Unauthorized, oldResponse.StatusCode);
    }

    private async Task<WebApplication> StartAsync()
    {
        var app = DualScreenApplication.Build(new DualScreenOptions(
            CreateConnectionString(),
            _webRoot,
            "http://127.0.0.1:0",
            [System.Net.IPAddress.Loopback]));
        await app.StartAsync();
        return app;
    }

    private string CreateConnectionString()
    {
        var uri = new Uri(_database.Url);
        return new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port,
            Database = uri.AbsolutePath.Trim('/'),
            Username = uri.UserInfo,
            Password = _database.PsqlOptions.Password,
        }.ConnectionString;
    }

    private async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = _dataSource!.CreateCommand(sql);
        foreach (var parameter in parameters)
            command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        await command.ExecuteNonQueryAsync();
    }

    private static StringContent JsonContent(object value)
        => new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");

    private static HttpRequestMessage CreateForwardedRequest(HttpMethod method, string path, string forwardedFor, string cookie)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        AddTrustedForwarding(request, forwardedFor);
        return request;
    }

    private static void AddTrustedForwarding(HttpRequestMessage request, string forwardedFor)
    {
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", forwardedFor);
        request.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
    }

    private static HttpClient CreateClient(WebApplication app)
    {
        var server = app.Services.GetRequiredService<IServer>();
        var address = server.Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new HttpClient { BaseAddress = new Uri(address) };
    }

    private static async Task<HttpResponseMessage> SendJsonAsync(
        HttpClient client, string path, string cookie, string ip, object body)
    {
        using var request = CreateForwardedRequest(HttpMethod.Post, path, ip, cookie);
        request.Content = JsonContent(body);
        return await client.SendAsync(request);
    }

    private static async Task<string> LoginAsync(HttpClient client, Guid terminalId, string forwardedFor)
    {
        using var login = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent(new { terminalId, username = "cashier", password = Password }),
        };
        AddTrustedForwarding(login, forwardedFor);
        using var response = await client.SendAsync(login);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return string.Join("; ", response.Headers.GetValues("Set-Cookie").Select(value => value.Split(';', 2)[0]));
    }

    private static async Task<string> ErrorCodeAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("error").GetProperty("code").GetString()!;
    }

    private async Task SeedUserAsync(Guid userId, string username = "cashier", string displayName = "Cashier")
    {
        var passwordHash = new PasswordHasher(10_000).Hash(Password);
        await ExecuteAsync(
            """
            INSERT INTO identity.users
                (user_id, username, password_hash, display_name, active)
            VALUES (@user_id, @username, @password_hash, @display_name, true);
            """,
            ("user_id", userId),
            ("username", username),
            ("display_name", displayName),
            ("password_hash", passwordHash));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "database", "MigrationComposition", "order.json")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Repository root was not found from the test output directory.");
    }
}
