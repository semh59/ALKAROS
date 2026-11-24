using Npgsql;
using NpgsqlTypes;

namespace ALKAROS.Payments.PaymentAggregate;

/// <summary>One row of payments.refund_requests.</summary>
public sealed record RefundRequest(
    Guid Id,
    Guid BillId,
    Guid PaymentId,
    decimal Amount,
    string Method,
    string Reason,
    string Status,
    Guid RequestedBy,
    DateTimeOffset RequestedAt,
    Guid? DecidedBy,
    DateTimeOffset? DecidedAt,
    string? SlipNumber,
    string? ApprovalMode = null,
    string? IdempotencyKey = null,
    Guid? TerminalId = null);

/// <summary>One bill item (and quantity) a refund request pays back.</summary>
public sealed record RefundRequestItem(Guid BillItemId, decimal Quantity, bool RestoreStock);

/// <summary>Where one refunded item came from, for putting its share back to stock.</summary>
public sealed record RefundStockReturn(
    Guid BillItemId, Guid OrderItemId, decimal Quantity, decimal TotalQuantity, decimal PreviouslyRestored);

/// <summary>Owns payments.refund_requests; every write runs in the caller's transaction.</summary>
public static class PostgresRefundRequestRepository
{
    private const string Columns =
        "refund_request_id, bill_id, payment_id, amount, method, reason, status, requested_by, requested_at, "
        + "decided_by, decided_at, slip_number, approval_mode, idempotency_key, terminal_id";

    /// <summary>Inserts a Requested row; returns false when the payment already has an open request.</summary>
    /// <remarks>The caller looks the idempotency key up first (under the bill lock), so a clash on it is not expected here.</remarks>
    public static async Task<bool> TryInsertAsync(
        RefundRequest request, NpgsqlConnection connection, NpgsqlTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await using var insert = new NpgsqlCommand(
                """
                INSERT INTO payments.refund_requests
                    (refund_request_id, bill_id, payment_id, amount, method, reason, status, requested_by, requested_at,
                     idempotency_key, terminal_id)
                VALUES (@id, @bill, @payment, @amount, @method, @reason, 'Requested', @by, @at, @key, @terminal);
                """, connection, transaction);
            insert.Parameters.Add("id", NpgsqlDbType.Uuid).Value = request.Id;
            insert.Parameters.Add("bill", NpgsqlDbType.Uuid).Value = request.BillId;
            insert.Parameters.Add("payment", NpgsqlDbType.Uuid).Value = request.PaymentId;
            insert.Parameters.Add("amount", NpgsqlDbType.Numeric).Value = request.Amount;
            insert.Parameters.Add("method", NpgsqlDbType.Text).Value = request.Method;
            insert.Parameters.Add("reason", NpgsqlDbType.Text).Value = request.Reason;
            insert.Parameters.Add("by", NpgsqlDbType.Uuid).Value = request.RequestedBy;
            insert.Parameters.Add("at", NpgsqlDbType.TimestampTz).Value = request.RequestedAt.UtcDateTime;
            insert.Parameters.Add("key", NpgsqlDbType.Text).Value = (object?)request.IdempotencyKey ?? DBNull.Value;
            insert.Parameters.Add("terminal", NpgsqlDbType.Uuid).Value = (object?)request.TerminalId ?? DBNull.Value;
            await insert.ExecuteNonQueryAsync(cancellationToken);
            return true;
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation
                                           && ex.ConstraintName == "uq_refund_requests_open_per_payment")
        {
            return false;
        }
    }

    public static async Task<RefundRequest?> FindByKeyAsync(
        Guid billId, string idempotencyKey, NpgsqlConnection connection, NpgsqlTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        await using var command = new NpgsqlCommand(
            $"SELECT {Columns} FROM payments.refund_requests WHERE bill_id = @bill AND idempotency_key = @key;",
            connection, transaction);
        command.Parameters.Add("bill", NpgsqlDbType.Uuid).Value = billId;
        command.Parameters.Add("key", NpgsqlDbType.Text).Value = idempotencyKey;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
    }

    public static async Task<RefundRequest?> LoadForUpdateAsync(
        Guid requestId, NpgsqlConnection connection, NpgsqlTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        await using var command = new NpgsqlCommand(
            $"SELECT {Columns} FROM payments.refund_requests WHERE refund_request_id = @id FOR UPDATE;",
            connection, transaction);
        command.Parameters.Add("id", NpgsqlDbType.Uuid).Value = requestId;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? Read(reader) : null;
    }

    public const int MaxListLimit = 200;

    /// <summary>Newest first; <paramref name="before"/> pages back from the last row of the previous page.</summary>
    public static async Task<IReadOnlyList<RefundRequest>> ListAsync(
        NpgsqlDataSource dataSource, string? status, Guid? billId, DateTimeOffset? before, bool? selfApproved, int limit,
        CancellationToken cancellationToken = default)
    {
        await using var command = dataSource.CreateCommand(
            $"""
            SELECT {Columns} FROM payments.refund_requests
            WHERE (@status::text IS NULL OR status = @status)
              AND (@bill::uuid IS NULL OR bill_id = @bill)
              AND (@before::timestamptz IS NULL OR requested_at < @before)
              AND (@self::boolean IS NULL OR (approval_mode = 'Self') = @self)
            ORDER BY requested_at DESC, refund_request_id DESC
            LIMIT @limit;
            """);
        command.Parameters.Add("status", NpgsqlDbType.Text).Value = (object?)status ?? DBNull.Value;
        command.Parameters.Add("bill", NpgsqlDbType.Uuid).Value = (object?)billId ?? DBNull.Value;
        command.Parameters.Add("before", NpgsqlDbType.TimestampTz).Value = before is { } at ? at.UtcDateTime : DBNull.Value;
        command.Parameters.Add("self", NpgsqlDbType.Boolean).Value = (object?)selfApproved ?? DBNull.Value;
        command.Parameters.Add("limit", NpgsqlDbType.Integer).Value = Math.Clamp(limit, 1, MaxListLimit);
        var result = new List<RefundRequest>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(Read(reader));
        return result;
    }

    /// <summary>Records the approval (<c>Manager</c> or <c>Allowance</c>): <c>Completed</c> when the money went out at once, else <c>AwaitingManualRefund</c>.</summary>
    public static Task MarkApprovedAsync(
        Guid requestId, bool completed, Guid deciderId, string approvalMode, DateTimeOffset at, NpgsqlConnection connection,
        NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
        => ExecuteAsync(
            """
            UPDATE payments.refund_requests
            SET status = @status, decided_by = @by, decided_at = @at, approval_mode = @mode,
                completed_by = CASE WHEN @completed THEN requested_by END,
                completed_at = CASE WHEN @completed THEN @at END,
                row_version = row_version + 1
            WHERE refund_request_id = @id;
            """, connection, transaction, cancellationToken,
            ("status", NpgsqlDbType.Text, completed ? "Completed" : "AwaitingManualRefund"),
            ("completed", NpgsqlDbType.Boolean, completed),
            ("by", NpgsqlDbType.Uuid, deciderId), ("mode", NpgsqlDbType.Text, approvalMode),
            ("at", NpgsqlDbType.TimestampTz, at.UtcDateTime), ("id", NpgsqlDbType.Uuid, requestId));

    public static Task MarkRejectedAsync(
        Guid requestId, Guid deciderId, string? approvalMode, string note, DateTimeOffset at, NpgsqlConnection connection,
        NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
        => ExecuteAsync(
            """
            UPDATE payments.refund_requests
            SET status = 'Rejected', decided_by = @by, decided_at = @at, decision_note = @note, approval_mode = @mode,
                row_version = row_version + 1
            WHERE refund_request_id = @id;
            """, connection, transaction, cancellationToken,
            ("by", NpgsqlDbType.Uuid, deciderId), ("at", NpgsqlDbType.TimestampTz, at.UtcDateTime),
            ("mode", NpgsqlDbType.Text, (object?)approvalMode ?? DBNull.Value),
            ("note", NpgsqlDbType.Text, note), ("id", NpgsqlDbType.Uuid, requestId));

    public static Task MarkCompletedAsync(
        Guid requestId, string? slipNumber, string? note, Guid completedBy, DateTimeOffset at,
        NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
        => ExecuteAsync(
            """
            UPDATE payments.refund_requests
            SET status = 'Completed', slip_number = @slip, decision_note = COALESCE(@note, decision_note),
                completed_by = @by, completed_at = @at, row_version = row_version + 1
            WHERE refund_request_id = @id;
            """, connection, transaction, cancellationToken,
            ("slip", NpgsqlDbType.Text, (object?)slipNumber ?? DBNull.Value), ("note", NpgsqlDbType.Text, (object?)note ?? DBNull.Value),
            ("by", NpgsqlDbType.Uuid, completedBy), ("at", NpgsqlDbType.TimestampTz, at.UtcDateTime),
            ("id", NpgsqlDbType.Uuid, requestId));

    public static async Task InsertItemsAsync(
        Guid requestId, IReadOnlyList<RefundRequestItem> items, NpgsqlConnection connection, NpgsqlTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        foreach (var item in items)
        {
            await ExecuteAsync(
                """
                INSERT INTO payments.refund_request_items (refund_request_id, bill_item_id, quantity, restore_stock)
                VALUES (@request, @item, @quantity, @restore);
                """, connection, transaction, cancellationToken,
                ("request", NpgsqlDbType.Uuid, requestId), ("item", NpgsqlDbType.Uuid, item.BillItemId),
                ("quantity", NpgsqlDbType.Numeric, item.Quantity), ("restore", NpgsqlDbType.Boolean, item.RestoreStock));
        }
    }

    /// <summary>Quantity of each bill item already asked for or paid back by a request that was not rejected.</summary>
    public static async Task<Dictionary<Guid, decimal>> RefundedQuantitiesAsync(
        Guid billId, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT i.bill_item_id, SUM(i.quantity)
            FROM payments.refund_request_items i
            JOIN payments.refund_requests r ON r.refund_request_id = i.refund_request_id
            WHERE r.bill_id = @bill AND r.status IN ('Requested', 'AwaitingManualRefund', 'Completed')
            GROUP BY i.bill_item_id;
            """, connection, transaction);
        command.Parameters.Add("bill", NpgsqlDbType.Uuid).Value = billId;
        var result = new Dictionary<Guid, decimal>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result[reader.GetGuid(0)] = reader.GetDecimal(1);
        return result;
    }

    /// <summary>The money handed out (or asked for) by the bill's refunds that still count: those of items, and whole-payment ones, which name no item.</summary>
    public static async Task<(decimal Items, decimal WholePayments)> RefundedAmountsAsync(
        Guid billId, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
    {
        await using var command = new NpgsqlCommand(
            """
            WITH counted AS (
                SELECT r.amount, EXISTS (SELECT 1 FROM payments.refund_request_items i WHERE i.refund_request_id = r.refund_request_id) AS has_items
                FROM payments.refund_requests r
                WHERE r.bill_id = @bill AND r.status IN ('Requested', 'AwaitingManualRefund', 'Completed'))
            SELECT COALESCE(SUM(amount) FILTER (WHERE has_items), 0), COALESCE(SUM(amount) FILTER (WHERE NOT has_items), 0) FROM counted;
            """, connection, transaction);
        command.Parameters.Add("bill", NpgsqlDbType.Uuid).Value = billId;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return (reader.GetDecimal(0), reader.GetDecimal(1));
    }

    public static async Task<IReadOnlyList<RefundRequestItem>> LoadItemsAsync(
        Guid requestId, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
    {
        await using var command = new NpgsqlCommand(
            "SELECT bill_item_id, quantity, restore_stock FROM payments.refund_request_items WHERE refund_request_id = @id ORDER BY bill_item_id;",
            connection, transaction);
        command.Parameters.Add("id", NpgsqlDbType.Uuid).Value = requestId;
        var result = new List<RefundRequestItem>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new RefundRequestItem(reader.GetGuid(0), reader.GetDecimal(1), reader.GetBoolean(2)));
        return result;
    }

    public static async Task<IReadOnlyDictionary<Guid, IReadOnlyList<RefundRequestItem>>> LoadItemsForAsync(
        NpgsqlDataSource dataSource, IReadOnlyCollection<Guid> requestIds, CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<Guid, List<RefundRequestItem>>();
        if (requestIds.Count > 0)
        {
            await using var command = dataSource.CreateCommand(
                """
                SELECT refund_request_id, bill_item_id, quantity, restore_stock
                FROM payments.refund_request_items
                WHERE refund_request_id = ANY(@ids)
                ORDER BY refund_request_id, bill_item_id;
                """);
            command.Parameters.Add("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid).Value = requestIds.ToArray();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var id = reader.GetGuid(0);
                if (!result.TryGetValue(id, out var list))
                    result[id] = list = [];
                list.Add(new RefundRequestItem(reader.GetGuid(1), reader.GetDecimal(2), reader.GetBoolean(3)));
            }
        }

        return result.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<RefundRequestItem>)pair.Value);
    }

    /// <summary>
    /// The items of a request that go back to stock, with the order item behind each and how many units of it were
    /// already put back by earlier completed requests.
    /// </summary>
    public static async Task<IReadOnlyList<RefundStockReturn>> StockReturnsAsync(
        Guid requestId, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken = default)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT i.bill_item_id, b.order_item_id, i.quantity, b.quantity,
                   COALESCE((SELECT SUM(x.quantity)
                             FROM payments.refund_request_items x
                             JOIN payments.refund_requests rr ON rr.refund_request_id = x.refund_request_id
                             WHERE x.bill_item_id = i.bill_item_id AND x.restore_stock
                               AND rr.status = 'Completed' AND rr.refund_request_id <> i.refund_request_id), 0)
            FROM payments.refund_request_items i
            JOIN billing.bill_items b ON b.bill_item_id = i.bill_item_id
            WHERE i.refund_request_id = @id AND i.restore_stock
            ORDER BY i.bill_item_id;
            """, connection, transaction);
        command.Parameters.Add("id", NpgsqlDbType.Uuid).Value = requestId;
        var result = new List<RefundStockReturn>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new RefundStockReturn(
                reader.GetGuid(0), reader.GetGuid(1), reader.GetDecimal(2), reader.GetDecimal(3), reader.GetDecimal(4)));
        return result;
    }

    private static async Task ExecuteAsync(
        string sql, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken,
        params (string Name, NpgsqlDbType Type, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, type, value) in parameters)
            command.Parameters.Add(name, type).Value = value;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static RefundRequest Read(NpgsqlDataReader reader) => new(
        reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetDecimal(3), reader.GetString(4),
        reader.GetString(5), reader.GetString(6), reader.GetGuid(7),
        new DateTimeOffset(reader.GetDateTime(8), TimeSpan.Zero),
        reader.IsDBNull(9) ? null : reader.GetGuid(9),
        reader.IsDBNull(10) ? null : new DateTimeOffset(reader.GetDateTime(10), TimeSpan.Zero),
        reader.IsDBNull(11) ? null : reader.GetString(11),
        reader.IsDBNull(12) ? null : reader.GetString(12),
        reader.IsDBNull(13) ? null : reader.GetString(13),
        reader.IsDBNull(14) ? null : reader.GetGuid(14));
}
