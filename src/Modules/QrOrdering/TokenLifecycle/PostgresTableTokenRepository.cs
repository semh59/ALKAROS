using System.Data;
using Npgsql;
using NpgsqlTypes;

namespace ALKAROS.QrOrdering.TokenLifecycle;

public sealed class PostgresTableTokenRepository : ITableTokenRepository
{
    // At most one non-revoked token per table, and a venue has far fewer tables than this.
    private const int MaxActiveTokens = 5000;

    private readonly NpgsqlDataSource _dataSource;

    public PostgresTableTokenRepository(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource ?? throw new ArgumentNullException(nameof(dataSource));
    }

    public async Task<TableToken?> GetByHashAsync(string tokenHash, CancellationToken cancellationToken = default)
    {
        await using var command = _dataSource.CreateCommand(
            """
            SELECT token_id, table_id, token_hash, issued_at, expires_at, revoked_at, revoked_reason
            FROM qr_ordering.table_tokens
            WHERE token_hash = @token_hash;
            """);
        command.Parameters.Add("token_hash", NpgsqlDbType.Text).Value = tokenHash;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Map(reader) : null;
    }

    public async Task<TableToken?> GetActiveForTableAsync(Guid tableId, CancellationToken cancellationToken = default)
    {
        await using var command = _dataSource.CreateCommand(
            """
            SELECT token_id, table_id, token_hash, issued_at, expires_at, revoked_at, revoked_reason
            FROM qr_ordering.table_tokens
            WHERE table_id = @table_id AND revoked_at IS NULL;
            """);
        command.Parameters.Add("table_id", NpgsqlDbType.Uuid).Value = tableId;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Map(reader) : null;
    }

    public async Task<IReadOnlyList<TableToken>> ListActiveAsync(CancellationToken cancellationToken = default)
    {
        await using var command = _dataSource.CreateCommand(
            $"""
            SELECT token_id, table_id, token_hash, issued_at, expires_at, revoked_at, revoked_reason
            FROM qr_ordering.table_tokens
            WHERE revoked_at IS NULL
            LIMIT {MaxActiveTokens + 1};
            """);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var tokens = new List<TableToken>();
        while (await reader.ReadAsync(cancellationToken))
            tokens.Add(Map(reader));

        if (tokens.Count > MaxActiveTokens)
            throw new InvalidOperationException($"ListActiveAsync returned more than {MaxActiveTokens} rows; paginate.");

        return tokens;
    }

    public async Task AddAsync(TableToken token, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(token);
        await using var command = _dataSource.CreateCommand(
            """
            INSERT INTO qr_ordering.table_tokens
                (token_id, table_id, token_hash, issued_at, expires_at, revoked_at, revoked_reason)
            VALUES (@token_id, @table_id, @token_hash, @issued_at, @expires_at, @revoked_at, @revoked_reason);
            """);
        BindNewTokenParameters(command, token);
        command.Parameters.Add("revoked_at", NpgsqlDbType.TimestampTz).Value = (object?)token.RevokedAt ?? DBNull.Value;
        command.Parameters.Add("revoked_reason", NpgsqlDbType.Text).Value = (object?)token.RevokedReason ?? DBNull.Value;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RevokeAsync(Guid tokenId, DateTimeOffset revokedAt, string reason, CancellationToken cancellationToken = default)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await RevokeTokenAndTableSessionsAsync(connection, transaction, tokenId, revokedAt, reason, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task RotateAsync(Guid previousTokenId, string revokedReason, TableToken newToken, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(newToken);
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        await RevokeTokenAndTableSessionsAsync(connection, transaction, previousTokenId, newToken.IssuedAt, revokedReason, cancellationToken);

        await using (var insertCommand = new NpgsqlCommand(
            """
            INSERT INTO qr_ordering.table_tokens
                (token_id, table_id, token_hash, issued_at, expires_at, revoked_at, revoked_reason)
            VALUES (@token_id, @table_id, @token_hash, @issued_at, @expires_at, NULL, NULL);
            """, connection, transaction))
        {
            BindNewTokenParameters(insertCommand, newToken);
            await insertCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Revokes a token and ends its table's open customer sessions inside the caller's transaction, so a token change
    /// and the sessions it ends commit or roll back together.
    /// </summary>
    private static async Task RevokeTokenAndTableSessionsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid tokenId,
        DateTimeOffset revokedAt,
        string reason,
        CancellationToken cancellationToken)
    {
        await using (var revokeToken = new NpgsqlCommand(
            """
            UPDATE qr_ordering.table_tokens
            SET revoked_at = @revoked_at, revoked_reason = @revoked_reason
            WHERE token_id = @token_id AND revoked_at IS NULL;
            """, connection, transaction))
        {
            revokeToken.Parameters.Add("token_id", NpgsqlDbType.Uuid).Value = tokenId;
            revokeToken.Parameters.Add("revoked_at", NpgsqlDbType.TimestampTz).Value = revokedAt;
            revokeToken.Parameters.Add("revoked_reason", NpgsqlDbType.Text).Value = reason;
            var affected = await revokeToken.ExecuteNonQueryAsync(cancellationToken);
            if (affected == 0)
                throw new TableTokenNotFoundException($"Token {tokenId} was not found or already revoked.");
        }

        // Sessions are keyed by table, not by token; the token row was just updated in this transaction, so the lookup resolves.
        await using var revokeSessions = new NpgsqlCommand(
            """
            UPDATE qr_ordering.customer_sessions
            SET revoked_at = @revoked_at, revoked_reason = @revoked_reason
            WHERE table_id = (SELECT table_id FROM qr_ordering.table_tokens WHERE token_id = @token_id)
              AND revoked_at IS NULL;
            """, connection, transaction);
        revokeSessions.Parameters.Add("token_id", NpgsqlDbType.Uuid).Value = tokenId;
        revokeSessions.Parameters.Add("revoked_at", NpgsqlDbType.TimestampTz).Value = revokedAt;
        revokeSessions.Parameters.Add("revoked_reason", NpgsqlDbType.Text).Value = reason;
        await revokeSessions.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Binds the five columns every insert always sets; revoked_at/revoked_reason are each caller's own concern.</summary>
    private static void BindNewTokenParameters(NpgsqlCommand command, TableToken token)
    {
        command.Parameters.Add("token_id", NpgsqlDbType.Uuid).Value = token.TokenId;
        command.Parameters.Add("table_id", NpgsqlDbType.Uuid).Value = token.TableId;
        command.Parameters.Add("token_hash", NpgsqlDbType.Text).Value = token.TokenHash;
        command.Parameters.Add("issued_at", NpgsqlDbType.TimestampTz).Value = token.IssuedAt;
        command.Parameters.Add("expires_at", NpgsqlDbType.TimestampTz).Value = token.ExpiresAt;
    }

    private static TableToken Map(NpgsqlDataReader reader) => new(
        reader.GetGuid(0),
        reader.GetGuid(1),
        reader.GetString(2),
        reader.GetFieldValue<DateTimeOffset>(3),
        reader.GetFieldValue<DateTimeOffset>(4),
        reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
        reader.IsDBNull(6) ? null : reader.GetString(6));
}
