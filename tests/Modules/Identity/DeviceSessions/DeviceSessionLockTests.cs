using ALKAROS.Identity.DeviceSessions;
using ALKAROS.Identity.DeviceSessions.Tests.Fixtures;
using FluentAssertions;
using Xunit;

namespace ALKAROS.Identity.DeviceSessions.Tests;

public sealed class DeviceSessionLockTests : IClassFixture<DeviceSessionsTestDatabase>
{
    private readonly DeviceSessionsTestDatabase _database;
    private readonly DeviceSessionService _service;

    public DeviceSessionLockTests(DeviceSessionsTestDatabase database)
    {
        _database = database;
        _service = new DeviceSessionService(new PostgresDeviceSessionRepository(database.DataSource));
    }

    private const string Device = "cashier:lock-test";

    [Fact]
    public async Task LockAsyncStoresLockedAtOnTheSessionRow()
    {
        var userId = await _database.InsertUserAsync();
        var (session, _) = await _service.CreateSessionAsync(userId, Device);

        var locked = await _service.LockAsync(session.SessionId);

        locked.Should().BeTrue();
        var lockedAt = await _database.ScalarAsync<DateTime?>(
            $"SELECT locked_at FROM identity.device_sessions WHERE session_id = '{session.SessionId}';");
        lockedAt.Should().NotBeNull();
        lockedAt!.Value.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task LockAsyncIsIdempotentAndKeepsTheFirstLockTime()
    {
        var userId = await _database.InsertUserAsync();
        var (session, _) = await _service.CreateSessionAsync(userId, Device);
        await _service.LockAsync(session.SessionId);
        var firstLock = await _database.ScalarAsync<DateTime?>(
            $"SELECT locked_at FROM identity.device_sessions WHERE session_id = '{session.SessionId}';");

        var again = await _service.LockAsync(session.SessionId);

        again.Should().BeTrue();
        var secondLock = await _database.ScalarAsync<DateTime?>(
            $"SELECT locked_at FROM identity.device_sessions WHERE session_id = '{session.SessionId}';");
        secondLock.Should().Be(firstLock);
    }

    [Fact]
    public async Task LockAsyncDoesNotRevokeTheSessionItLocks()
    {
        var userId = await _database.InsertUserAsync();
        var (session, rawToken) = await _service.CreateSessionAsync(userId, Device);

        await _service.LockAsync(session.SessionId);

        var authenticated = await _service.AuthenticateAsync(userId, Device, rawToken);
        authenticated.SessionId.Should().Be(session.SessionId);
    }

    [Fact]
    public async Task LockAsyncRefusesARevokedSession()
    {
        var userId = await _database.InsertUserAsync();
        var (session, _) = await _service.CreateSessionAsync(userId, Device);
        await _service.RevokeAsync(session.SessionId);

        var locked = await _service.LockAsync(session.SessionId);

        locked.Should().BeFalse();
    }

    [Fact]
    public async Task LockAsyncRefusesAnExpiredSession()
    {
        var userId = await _database.InsertUserAsync();
        var (session, _) = await _service.CreateSessionAsync(userId, Device);
        await _database.ExecuteAsync(
            "UPDATE identity.device_sessions SET expires_at = now() - interval '1 minute' WHERE session_id = @session_id;",
            ("session_id", session.SessionId));

        var locked = await _service.LockAsync(session.SessionId);

        locked.Should().BeFalse();
    }
}
