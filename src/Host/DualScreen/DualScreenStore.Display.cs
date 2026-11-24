using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using ALKAROS.Identity.DeviceSessions;
using Npgsql;
using NpgsqlTypes;

namespace ALKAROS.Host.DualScreen;

public sealed partial class DualScreenStore
{
    public async Task<PairingRequestCreated> CreatePairingRequestAsync(Guid displayId, CancellationToken cancellationToken)
    {
        EnsureNotEmpty(displayId, nameof(displayId));
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var requestId = Guid.NewGuid();
            var (secret, secretHash) = DualScreenToken.Create("alkaros-display-pairing:");
            var code = CreatePairingCode();
            DateTimeOffset expiresAt;
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            try
            {
                await using (var closeOld = CreateCommand(connection, transaction,
                    """
                    UPDATE customer_display.pairing_requests
                    SET consumed_at = now()
                    WHERE consumed_at IS NULL
                      AND (display_id = @display_id OR expires_at <= now());
                    """))
                {
                    closeOld.Parameters.AddWithValue("display_id", displayId);
                    await closeOld.ExecuteNonQueryAsync(cancellationToken);
                }

                await using (var insert = CreateCommand(connection, transaction,
                    """
                    INSERT INTO customer_display.pairing_requests (
                        request_id, display_id, terminal_id, pairing_secret_hash, code_hash,
                        expires_at, approved_at, consumed_at, failed_attempts, created_at)
                    VALUES (@request_id, @display_id, NULL, @secret_hash, @code_hash,
                            now() + @lifetime, NULL, NULL, 0, now())
                    RETURNING expires_at;
                    """))
                {
                    insert.Parameters.AddWithValue("request_id", requestId);
                    insert.Parameters.AddWithValue("display_id", displayId);
                    insert.Parameters.AddWithValue("secret_hash", secretHash);
                    insert.Parameters.AddWithValue("code_hash", DualScreenToken.Hash(NormalizeCode(code)));
                    insert.Parameters.Add("lifetime", NpgsqlDbType.Interval).Value = PairingLifetime;
                    await using (var created = await insert.ExecuteReaderAsync(cancellationToken))
            {
                await created.ReadAsync(cancellationToken);
                expiresAt = created.GetFieldValue<DateTimeOffset>(0);
            }
                }

                await transaction.CommitAsync(cancellationToken);
                return new PairingRequestCreated(requestId, displayId, secret, code, expiresAt, (int)PairingLifetime.TotalSeconds);
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
        }

        throw new DualScreenConflictException("A unique pairing code could not be allocated.");
    }

    public async Task ApprovePairingAsync(Guid terminalId, string code, CancellationToken cancellationToken)
    {
        var normalized = NormalizeCode(code);
        await EnsureTerminalAsync(terminalId, cancellationToken);
        await using var command = _dataSource.CreateCommand(
            """
            UPDATE customer_display.pairing_requests
            SET terminal_id = @terminal_id, approved_at = now()
            WHERE request_id = (
                SELECT request_id
                FROM customer_display.pairing_requests
                WHERE code_hash = @code_hash
                  AND expires_at > now()
                  AND approved_at IS NULL
                  AND consumed_at IS NULL
                  AND failed_attempts < 5
                FOR UPDATE SKIP LOCKED
            )
            RETURNING request_id;
            """);
        command.Parameters.AddWithValue("terminal_id", terminalId);
        command.Parameters.AddWithValue("code_hash", DualScreenToken.Hash(normalized));
        if (await command.ExecuteScalarAsync(cancellationToken) is null)
            throw DualScreenPairingException.InvalidCode();
    }

    public async Task<(PairingCompleted Result, string RawToken)> CompletePairingAsync(
        Guid requestId,
        string secret,
        CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        PairingRow row;
        await using (var select = CreateCommand(connection, transaction,
            """
            SELECT display_id, terminal_id, pairing_secret_hash, expires_at <= now(), approved_at, consumed_at, failed_attempts
            FROM customer_display.pairing_requests
            WHERE request_id = @request_id
            FOR UPDATE;
            """))
        {
            select.Parameters.AddWithValue("request_id", requestId);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new DualScreenNotFoundException("Pairing request was not found.");
            row = new PairingRow(
                reader.GetGuid(0),
                reader.IsDBNull(1) ? null : reader.GetGuid(1),
                reader.GetString(2),
                reader.GetBoolean(3),
                reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4),
                reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5),
                reader.GetInt16(6));
        }

        if (!DualScreenToken.Matches(secret, row.SecretHash))
        {
            await using var fail = CreateCommand(connection, transaction,
                """
                UPDATE customer_display.pairing_requests
                SET failed_attempts = LEAST(failed_attempts + 1, 5)
                WHERE request_id = @request_id;
                """);
            fail.Parameters.AddWithValue("request_id", requestId);
            await fail.ExecuteNonQueryAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            throw new DualScreenUnauthorizedException("Pairing secret is invalid.");
        }

        if (row.FailedAttempts >= 5)
            throw new DualScreenPairingException(
                DualScreenPairingException.Locked, StatusCodes.Status423Locked,
                "Bu eşleştirme isteği çok sayıda hatalı denemeyle kilitlendi. Ekranda yeni kod isteyin.");
        if (row.ConsumedAt is not null)
            throw new DualScreenPairingException(
                DualScreenPairingException.Consumed, StatusCodes.Status410Gone,
                "Bu eşleştirme kodu daha önce kullanıldı. Ekranda yeni kod isteyin.");
        if (row.Expired)
            throw new DualScreenPairingException(
                DualScreenPairingException.Expired, StatusCodes.Status410Gone,
                "Eşleştirme kodunun süresi doldu. Ekranda yeni kod isteyin.");
        if (row.ApprovedAt is null || row.TerminalId is null)
            throw new DualScreenPairingException(
                DualScreenPairingException.NotApproved, StatusCodes.Status409Conflict,
                "Eşleştirme henüz kasadan onaylanmadı.");

        var (rawToken, tokenHash) = DualScreenToken.Create("alkaros-display-session:");
        var sessionId = Guid.NewGuid();
        DateTimeOffset sessionExpiresAt;

        await using (var revoke = CreateCommand(connection, transaction,
            """
            UPDATE customer_display.display_sessions
            SET revoked_at = now()
            WHERE (display_id = @display_id OR terminal_id = @terminal_id) AND revoked_at IS NULL;
            """))
        {
            revoke.Parameters.AddWithValue("display_id", row.DisplayId);
            revoke.Parameters.AddWithValue("terminal_id", row.TerminalId.Value);
            await revoke.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var create = CreateCommand(connection, transaction,
            """
            INSERT INTO customer_display.display_sessions (
                session_id, display_id, terminal_id, token_hash, created_at, expires_at, revoked_at, last_seen_at)
            VALUES (@session_id, @display_id, @terminal_id, @token_hash, now(), now() + @lifetime, NULL, now())
            RETURNING expires_at;
            """))
        {
            create.Parameters.AddWithValue("session_id", sessionId);
            create.Parameters.AddWithValue("display_id", row.DisplayId);
            create.Parameters.AddWithValue("terminal_id", row.TerminalId.Value);
            create.Parameters.AddWithValue("token_hash", tokenHash);
            create.Parameters.Add("lifetime", NpgsqlDbType.Interval).Value = DisplaySessionLifetime;
            await using (var created = await create.ExecuteReaderAsync(cancellationToken))
            {
                await created.ReadAsync(cancellationToken);
                sessionExpiresAt = created.GetFieldValue<DateTimeOffset>(0);
            }
        }

        await using (var consume = CreateCommand(connection, transaction,
            "UPDATE customer_display.pairing_requests SET consumed_at = now() WHERE request_id = @request_id;"))
        {
            consume.Parameters.AddWithValue("request_id", requestId);
            await consume.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return (new PairingCompleted(row.DisplayId, row.TerminalId.Value, sessionExpiresAt), rawToken);
    }

    public async Task<int> RevokeDisplaySessionsAsync(Guid terminalId, CancellationToken cancellationToken)
    {
        await using var command = _dataSource.CreateCommand(
            """
            UPDATE customer_display.display_sessions
            SET revoked_at = now()
            WHERE terminal_id = @terminal_id AND revoked_at IS NULL;
            """);
        command.Parameters.AddWithValue("terminal_id", terminalId);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<CustomerDisplaySnapshotDto> GetSnapshotAsync(
        Guid displayId,
        Guid terminalId,
        CancellationToken cancellationToken,
        bool includeLineIds = false)
    {
        // One snapshot for the terminal pointer, the order and its lines, so a write between the reads cannot show an
        // order's header from before it and its lines from after.
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(
            System.Data.IsolationLevel.RepeatableRead, cancellationToken);
        Guid? orderId;
        await using (var terminalCommand = CreateCommand(connection, transaction,
            "SELECT active_order_id FROM customer_display.terminals WHERE terminal_id = @terminal_id;"))
        {
            terminalCommand.Parameters.AddWithValue("terminal_id", terminalId);
            var result = await terminalCommand.ExecuteScalarAsync(cancellationToken);
            orderId = result is null or DBNull ? null : (Guid)result;
        }

        if (orderId is null)
            return IdleSnapshot(displayId, terminalId);

        OrderRow order;
        await using (var orderCommand = CreateCommand(connection, transaction,
            """
            SELECT o.order_number, o.status, subtotal, discount_total, tax_total, total, currency_code, row_version,
                   (status = 'Draft' OR (status = 'Submitted' AND table_id IS NOT NULL
                    AND NOT EXISTS (SELECT 1 FROM table_mgmt.tables t WHERE t.table_id = o.table_id AND t.current_bill_id IS NOT NULL)
                    AND EXISTS (SELECT 1 FROM orders.order_items i WHERE i.order_id = o.order_id AND i.status = 'Draft'))),
                   (status = 'Submitted' AND table_id IS NOT NULL
                    AND NOT EXISTS (SELECT 1 FROM table_mgmt.tables t WHERE t.table_id = o.table_id AND t.current_bill_id IS NOT NULL)),
                   (SELECT tt.table_number FROM table_mgmt.tables tt WHERE tt.table_id = o.table_id)
            FROM orders.orders o
            WHERE order_id = @order_id;
            """))
        {
            orderCommand.Parameters.AddWithValue("order_id", orderId.Value);
            await using var reader = await orderCommand.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                return IdleSnapshot(displayId, terminalId);
            order = new OrderRow(
                reader.GetString(0), reader.GetString(1), reader.GetDecimal(2), reader.GetDecimal(3),
                reader.GetDecimal(4), reader.GetDecimal(5), reader.GetString(6), reader.GetInt64(7), reader.GetBoolean(8), reader.GetBoolean(9),
                reader.IsDBNull(10) ? null : reader.GetString(10));
        }

        var lines = new List<CustomerDisplayLineDto>();
        await using (var lineCommand = CreateCommand(connection, transaction,
            """
            SELECT order_item_id, product_name_snapshot, quantity, unit_price, gross_amount, status, discount_amount,
                   COALESCE((SELECT sum(round(m.price_delta * m.quantity, 2))
                             FROM orders.order_item_modifiers m
                             WHERE m.order_item_id = i.order_item_id), 0),
                   i.product_id,
                   COALESCE((SELECT array_agg(m.modifier_id ORDER BY m.modifier_id)
                             FROM orders.order_item_modifiers m
                             WHERE m.order_item_id = i.order_item_id), ARRAY[]::uuid[]),
                   status = 'Draft',
                   i.notes
            FROM orders.order_items i
            WHERE order_id = @order_id AND status IN ('Draft', 'Active', 'Complimentary')
            ORDER BY created_at, order_item_id;
            """))
        {
            lineCommand.Parameters.AddWithValue("order_id", orderId.Value);
            await using var reader = await lineCommand.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var quantity = reader.GetDecimal(2);
                var unitPrice = reader.GetDecimal(3);
                var storedGrossAmount = reader.GetDecimal(4);
                var complimentary = reader.GetString(5) == "Complimentary";
                var storedDiscount = reader.GetDecimal(6);
                var modifierTotal = reader.GetDecimal(7);
                // Every line is shown before its discount, so the lines add up to the order's subtotal and the
                // discount is a figure of its own. A complimentary item's persisted gross_amount is 0, so its real
                // price is rebuilt from unit price, quantity and modifiers (menu prices are tax-inclusive) and it
                // counts as fully discounted.
                var lineTotal = complimentary
                    ? Math.Round(unitPrice * quantity + modifierTotal, 2, MidpointRounding.AwayFromZero)
                    : storedGrossAmount + storedDiscount;
                lines.Add(new CustomerDisplayLineDto(
                    reader.GetGuid(0), reader.GetString(1), quantity, unitPrice, lineTotal,
                    complimentary ? lineTotal : storedDiscount,
                    includeLineIds ? reader.GetGuid(8) : default,
                    includeLineIds ? reader.GetFieldValue<Guid[]>(9) : null,
                    includeLineIds && reader.GetBoolean(10),
                    includeLineIds && !reader.IsDBNull(11) ? reader.GetString(11) : null));
            }
        }

        if (includeLineIds && lines.Count > 0)
        {
            var options = await LoadLineOptionsAsync(connection, transaction, lines.Select(line => line.ItemId), cancellationToken);
            for (var i = 0; i < lines.Count; i++)
                if (options.TryGetValue(lines[i].ItemId, out var lineOptions))
                    lines[i] = lines[i] with { Options = lineOptions };
        }

        var state = order.Status switch
        {
            "Completed" => "Completed",
            "Cancelled" or "Rejected" => "Idle",
            _ => "Active",
        };
        var message = order.Status switch
        {
            "Draft" => "Siparişiniz oluşturuluyor.",
            "Submitted" => "Siparişiniz alındı.",
            "Completed" => "Teşekkür ederiz.",
            "Cancelled" or "Rejected" => "Sipariş iptal edildi.",
            _ => "Siparişiniz işleniyor.",
        };
        return new CustomerDisplaySnapshotDto(
            displayId, terminalId, orderId, order.Revision, state, order.Editable, order.Number, lines,
            order.Subtotal, order.Discount, order.Tax, order.Total, order.Currency,
            DateTimeOffset.UtcNow, message, AcceptsRound: order.AcceptsRound, TableNumber: includeLineIds ? order.TableNumber : null);
    }

    /// <summary>
    /// The options recorded on the given order lines, by name, as the till and the slips list them; a line without options has no entry.
    /// A quantity above one is part of the name ("2× ...") and the price is the extra charge for all of it. The order is by name in byte
    /// order so it never depends on the database's collation.
    /// </summary>
    internal static async Task<Dictionary<Guid, IReadOnlyList<LineOptionV1>>> LoadLineOptionsAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, IEnumerable<Guid> orderItemIds, CancellationToken cancellationToken)
    {
        var byLine = new Dictionary<Guid, List<LineOptionV1>>();
        await using var command = new NpgsqlCommand(
            """
            SELECT order_item_id, modifier_name_snapshot, price_delta, quantity
            FROM orders.order_item_modifiers
            WHERE order_item_id = ANY(@ids)
            ORDER BY modifier_name_snapshot COLLATE "C", order_item_modifier_id;
            """, connection, transaction);
        command.Parameters.Add("ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid).Value = orderItemIds.ToArray();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var quantity = reader.GetDecimal(3);
            var name = reader.GetString(1);
            var option = new LineOptionV1(
                quantity > 1 ? $"{quantity.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)}× {name}" : name,
                Math.Round(reader.GetDecimal(2) * quantity, 2, MidpointRounding.AwayFromZero));
            if (!byLine.TryGetValue(reader.GetGuid(0), out var list))
                byLine[reader.GetGuid(0)] = list = [];
            list.Add(option);
        }
        return byLine.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<LineOptionV1>)pair.Value);
    }

    /// <summary>When the terminal's live display session ends, or null without one: lets the till show it.</summary>
    public async Task<DateTimeOffset?> GetDisplaySessionExpiryAsync(Guid terminalId, CancellationToken cancellationToken)
    {
        await using var command = _dataSource.CreateCommand(
            """
            SELECT expires_at
            FROM customer_display.display_sessions
            WHERE terminal_id = @terminal_id AND revoked_at IS NULL AND expires_at > now()
            ORDER BY created_at DESC
            LIMIT 1;
            """);
        command.Parameters.AddWithValue("terminal_id", terminalId);
        return await command.ExecuteScalarAsync(cancellationToken) is DateTime expiresAt
            ? new DateTimeOffset(DateTime.SpecifyKind(expiresAt, DateTimeKind.Utc))
            : null;
    }

    /// <summary>
    /// Points the terminal's display at the order of a bill being paid (a merged bill: its oldest order, the display
    /// statement then covers every order of the bill). An order still being edited on the terminal (Draft) is never
    /// replaced; false also means the bill has no order or is already paid or cancelled.
    /// </summary>
    public async Task<bool> BindBillOrderToDisplayAsync(Guid terminalId, Guid billId, CancellationToken cancellationToken)
    {
        await EnsureTerminalAsync(terminalId, cancellationToken);
        await using var billCommand = _dataSource.CreateCommand(
            """
            SELECT COALESCE(b.order_id, (SELECT o.order_id FROM billing.bill_items bi
                                         JOIN orders.order_items oi ON oi.order_item_id = bi.order_item_id
                                         JOIN orders.orders o ON o.order_id = oi.order_id
                                         WHERE bi.bill_id = b.bill_id ORDER BY o.created_at, o.order_id LIMIT 1)),
                   b.status
            FROM billing.bills b WHERE b.bill_id = @bill_id;
            """);
        billCommand.Parameters.AddWithValue("bill_id", billId);
        Guid orderId;
        await using (var reader = await billCommand.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
                throw new DualScreenNotFoundException("Bill was not found.");
            if (reader.IsDBNull(0) || reader.GetString(1) is "Cancelled" or "Paid")
                return false;
            orderId = reader.GetGuid(0);
        }

        await using var bind = _dataSource.CreateCommand(
            """
            UPDATE customer_display.terminals t
            SET active_order_id = @order_id, row_version = row_version + 1, updated_at = now()
            WHERE t.terminal_id = @terminal_id
              AND (t.active_order_id IS NULL
                   OR t.active_order_id = @order_id
                   OR EXISTS (SELECT 1 FROM orders.orders o
                              WHERE o.order_id = t.active_order_id
                                AND o.status <> 'Draft'));
            """);
        bind.Parameters.AddWithValue("order_id", orderId);
        bind.Parameters.AddWithValue("terminal_id", terminalId);
        return await bind.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task<Guid?> GetActiveDisplayIdAsync(Guid terminalId, CancellationToken cancellationToken)
    {
        await using var command = _dataSource.CreateCommand(
            """
            SELECT display_id
            FROM customer_display.display_sessions
            WHERE terminal_id = @terminal_id AND revoked_at IS NULL AND expires_at > now()
            ORDER BY created_at DESC
            LIMIT 1;
            """);
        command.Parameters.AddWithValue("terminal_id", terminalId);
        return (Guid?)await command.ExecuteScalarAsync(cancellationToken);
    }

}
