namespace ALKAROS.QrOrdering.CustomerSession.Tests;

using ALKAROS.QrOrdering.CustomerSession.Tests.Fixtures;
using ALKAROS.QrOrdering.TokenLifecycle;
using Xunit;

/// <summary>
/// A table's customer sessions end in the same transaction that rotates or revokes the table token,
/// against a real Postgres database.
/// </summary>
public sealed class TableTokenSessionRevocationTests : IClassFixture<QrOrderingCustomerSessionTestDatabase>
{
    private readonly QrOrderingCustomerSessionTestDatabase _database;
    private readonly TableTokenService _tableTokens;
    private readonly CustomerSessionService _sessions;

    public TableTokenSessionRevocationTests(QrOrderingCustomerSessionTestDatabase database)
    {
        _database = database;
        _tableTokens = new TableTokenService(new PostgresTableTokenRepository(database.DataSource));
        _sessions = new CustomerSessionService(new PostgresCustomerSessionRepository(database.DataSource), _tableTokens);
    }

    [Fact]
    public async Task RotatingTheTableTokenEndsItsOpenSessions()
    {
        var tableId = await _database.SeedTableAsync();
        var issued = await OpenSessionAsync(tableId);

        await _tableTokens.RotateAsync(tableId);

        var result = await _sessions.ValidateAsync(issued.RawToken!);
        Assert.False(result.IsValid);
        Assert.Equal("REVOKED", result.FailureReason);
    }

    [Fact]
    public async Task RevokingTheTableTokenEndsItsOpenSessions()
    {
        var tableId = await _database.SeedTableAsync();
        var issued = await OpenSessionAsync(tableId);

        await _tableTokens.RevokeAsync(tableId, "table closed early");

        var result = await _sessions.ValidateAsync(issued.RawToken!);
        Assert.False(result.IsValid);
        Assert.Equal("REVOKED", result.FailureReason);
    }

    [Fact]
    public async Task ReplacingAnExpiredTableTokenEndsItsOpenSessions()
    {
        var tableId = await _database.SeedTableAsync();
        var issued = await OpenSessionAsync(tableId);
        await _database.ExecuteAsync(
            "UPDATE qr_ordering.table_tokens SET issued_at = now() - interval '2 hours', expires_at = now() - interval '1 hour' WHERE table_id = @table_id AND revoked_at IS NULL;",
            ("table_id", tableId));

        await _tableTokens.IssueAsync(tableId);

        var result = await _sessions.ValidateAsync(issued.RawToken!);
        Assert.False(result.IsValid);
        Assert.Equal("REVOKED", result.FailureReason);
    }

    [Fact]
    public async Task SessionsOfOtherTablesSurviveATokenRotation()
    {
        var tableId = await _database.SeedTableAsync();
        var otherTableId = await _database.SeedTableAsync();
        await OpenSessionAsync(tableId);
        var other = await OpenSessionAsync(otherTableId);

        await _tableTokens.RotateAsync(tableId);

        var result = await _sessions.ValidateAsync(other.RawToken!);
        Assert.True(result.IsValid);
        Assert.Equal(otherTableId, result.TableId);
    }

    private async Task<CustomerSessionIssueResult> OpenSessionAsync(Guid tableId)
    {
        var rawTableToken = await _tableTokens.IssueAsync(tableId);
        var issued = await _sessions.IssueAsync(rawTableToken);
        Assert.True(issued.IsValid);
        return issued;
    }
}
