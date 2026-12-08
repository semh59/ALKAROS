using System.Diagnostics;
using System.Globalization;
using Npgsql;

namespace ALKAROS.Menu.CounterProjection;

public sealed class PostgresDailyMenuCounterProjector : IDailyMenuCounterProjector
{
    private readonly NpgsqlDataSource _dataSource;

    public PostgresDailyMenuCounterProjector(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource ?? throw new ArgumentNullException(nameof(dataSource));
    }

    public async Task<DailyMenuItemCounters?> GetCountersAsync(Guid dailyMenuItemId, CancellationToken ct = default)
    {
        const string sql = """
            SELECT daily_menu_item_id, planned_portions, prepared_portions, available_portions,
                   reserved_portions, consumed_portions, waste_portions, out_of_stock
            FROM menu.daily_menu_items
            WHERE daily_menu_item_id = $1;
            """;

        await using var cmd = _dataSource.CreateCommand(sql);
        cmd.Parameters.AddWithValue(dailyMenuItemId);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (await reader.ReadAsync(ct))
        {
            return MapRow(reader);
        }
        return null;
    }

    public async Task<ApplyCounterResult> ApplyProductionOutputAsync(
        ProductionOutputCounterEvent evt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.DailyMenuItemId == Guid.Empty)
            throw new ArgumentException("DailyMenuItemId cannot be empty.", nameof(evt));
        if (evt.ProductionOutputId == Guid.Empty)
            throw new ArgumentException("ProductionOutputId cannot be empty.", nameof(evt));
        if (evt.Quantity <= 0m)
            throw new InvalidCounterDeltaException($"ProductionOutput quantity must be strictly positive, got {evt.Quantity}.");

        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        try
        {
            // 1. Record applied event for idempotency
            const string insertEventSql = """
                INSERT INTO menu.daily_menu_counter_applied_events (
                    id, daily_menu_item_id, event_type, source_event_id, terminal_status, quantity, applied_at
                ) VALUES (
                    $1, $2, 'ProductionOutput', $3, NULL, $4, $5
                )
                ON CONFLICT (daily_menu_item_id, event_type, source_event_id) DO NOTHING
                RETURNING id;
                """;

            await using var evtCmd = new NpgsqlCommand(insertEventSql, conn, tx);
            evtCmd.Parameters.AddWithValue(Guid.NewGuid());
            evtCmd.Parameters.AddWithValue(evt.DailyMenuItemId);
            evtCmd.Parameters.AddWithValue(evt.ProductionOutputId);
            evtCmd.Parameters.AddWithValue(evt.Quantity);
            evtCmd.Parameters.AddWithValue(evt.OccurredAt ?? DateTimeOffset.UtcNow);

            var eventInserted = await evtCmd.ExecuteScalarAsync(ct);
            if (eventInserted == null)
            {
                // Idempotent replay: already applied
                await tx.RollbackAsync(ct);
                var existing = await GetCountersAsync(evt.DailyMenuItemId, ct)
                    ?? throw new DailyMenuItemNotFoundException(evt.DailyMenuItemId);
                return new ApplyCounterResult(existing, IsIdempotentReplay: true);
            }

            // 2. Atomically update prepared_portions and available_portions
            const string updateSql = """
                UPDATE menu.daily_menu_items
                SET prepared_portions = prepared_portions + $1,
                    available_portions = GREATEST(0, (prepared_portions + $1) - reserved_portions - consumed_portions - waste_portions),
                    out_of_stock = (((prepared_portions + $1) - reserved_portions - consumed_portions - waste_portions) <= 0),
                    updated_at = NOW()
                WHERE daily_menu_item_id = $2
                RETURNING daily_menu_item_id, planned_portions, prepared_portions, available_portions,
                          reserved_portions, consumed_portions, waste_portions, out_of_stock;
                """;

            await using var updateCmd = new NpgsqlCommand(updateSql, conn, tx);
            updateCmd.Parameters.AddWithValue(evt.Quantity);
            updateCmd.Parameters.AddWithValue(evt.DailyMenuItemId);

            await using var reader = await updateCmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                await reader.CloseAsync();
                await tx.RollbackAsync(ct);
                throw new DailyMenuItemNotFoundException(evt.DailyMenuItemId);
            }

            var counters = MapRow(reader);
            await reader.CloseAsync();

            await tx.CommitAsync(ct);
            return new ApplyCounterResult(counters, IsIdempotentReplay: false);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<ApplyCounterResult> ApplyReservationReservedAsync(
        ReservationReservedCounterEvent evt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.DailyMenuItemId == Guid.Empty)
            throw new ArgumentException("DailyMenuItemId cannot be empty.", nameof(evt));
        if (evt.ReservationId == Guid.Empty)
            throw new ArgumentException("ReservationId cannot be empty.", nameof(evt));
        if (evt.Quantity <= 0m)
            throw new InvalidCounterDeltaException($"Reservation quantity must be strictly positive, got {evt.Quantity}.");

        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        try
        {
            // 1. Record applied event for idempotency
            const string insertEventSql = """
                INSERT INTO menu.daily_menu_counter_applied_events (
                    id, daily_menu_item_id, event_type, source_event_id, terminal_status, quantity, applied_at
                ) VALUES (
                    $1, $2, 'Reserved', $3, NULL, $4, $5
                )
                ON CONFLICT (daily_menu_item_id, event_type, source_event_id) DO NOTHING
                RETURNING id;
                """;

            await using var evtCmd = new NpgsqlCommand(insertEventSql, conn, tx);
            evtCmd.Parameters.AddWithValue(Guid.NewGuid());
            evtCmd.Parameters.AddWithValue(evt.DailyMenuItemId);
            evtCmd.Parameters.AddWithValue(evt.ReservationId);
            evtCmd.Parameters.AddWithValue(evt.Quantity);
            evtCmd.Parameters.AddWithValue(evt.OccurredAt ?? DateTimeOffset.UtcNow);

            var eventInserted = await evtCmd.ExecuteScalarAsync(ct);
            if (eventInserted == null)
            {
                // Idempotent replay: already applied
                await tx.RollbackAsync(ct);
                var existing = await GetCountersAsync(evt.DailyMenuItemId, ct)
                    ?? throw new DailyMenuItemNotFoundException(evt.DailyMenuItemId);
                return new ApplyCounterResult(existing, IsIdempotentReplay: true);
            }

            // 2. Atomically update reserved_portions and available_portions
            const string updateSql = """
                UPDATE menu.daily_menu_items
                SET reserved_portions = reserved_portions + $1,
                    available_portions = GREATEST(0, prepared_portions - (reserved_portions + $1) - consumed_portions - waste_portions),
                    out_of_stock = ((prepared_portions - (reserved_portions + $1) - consumed_portions - waste_portions) <= 0),
                    updated_at = NOW()
                WHERE daily_menu_item_id = $2
                RETURNING daily_menu_item_id, planned_portions, prepared_portions, available_portions,
                          reserved_portions, consumed_portions, waste_portions, out_of_stock;
                """;

            await using var updateCmd = new NpgsqlCommand(updateSql, conn, tx);
            updateCmd.Parameters.AddWithValue(evt.Quantity);
            updateCmd.Parameters.AddWithValue(evt.DailyMenuItemId);

            await using var reader = await updateCmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                await reader.CloseAsync();
                await tx.RollbackAsync(ct);
                throw new DailyMenuItemNotFoundException(evt.DailyMenuItemId);
            }

            var counters = MapRow(reader);
            await reader.CloseAsync();

            await tx.CommitAsync(ct);
            return new ApplyCounterResult(counters, IsIdempotentReplay: false);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<ApplyCounterResult> ApplyReservationTerminalAsync(
        ReservationTerminalCounterEvent evt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.DailyMenuItemId == Guid.Empty)
            throw new ArgumentException("DailyMenuItemId cannot be empty.", nameof(evt));
        if (evt.ReservationId == Guid.Empty)
            throw new ArgumentException("ReservationId cannot be empty.", nameof(evt));
        if (evt.Quantity <= 0m)
            throw new InvalidCounterDeltaException($"Reservation quantity must be strictly positive, got {evt.Quantity}.");

        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        try
        {
            // 1. Record applied terminal event for idempotency
            const string insertEventSql = """
                INSERT INTO menu.daily_menu_counter_applied_events (
                    id, daily_menu_item_id, event_type, source_event_id, terminal_status, quantity, applied_at
                ) VALUES (
                    $1, $2, 'Terminal', $3, $4, $5, $6
                )
                ON CONFLICT (daily_menu_item_id, event_type, source_event_id) DO NOTHING
                RETURNING id;
                """;

            await using var evtCmd = new NpgsqlCommand(insertEventSql, conn, tx);
            evtCmd.Parameters.AddWithValue(Guid.NewGuid());
            evtCmd.Parameters.AddWithValue(evt.DailyMenuItemId);
            evtCmd.Parameters.AddWithValue(evt.ReservationId);
            evtCmd.Parameters.AddWithValue(evt.TerminalStatus.ToString());
            evtCmd.Parameters.AddWithValue(evt.Quantity);
            evtCmd.Parameters.AddWithValue(evt.OccurredAt ?? DateTimeOffset.UtcNow);

            var eventInserted = await evtCmd.ExecuteScalarAsync(ct);
            if (eventInserted == null)
            {
                // Idempotent replay: already applied
                await tx.RollbackAsync(ct);
                var existing = await GetCountersAsync(evt.DailyMenuItemId, ct)
                    ?? throw new DailyMenuItemNotFoundException(evt.DailyMenuItemId);
                return new ApplyCounterResult(existing, IsIdempotentReplay: true);
            }

            // 2. Adjust counters based on terminal status:
            // Released: reserved_portions -= qty, consumed and waste unchanged. Available increases by qty.
            // Consumed: reserved_portions -= qty, consumed_portions += qty. Available unchanged.
            // Waste: reserved_portions -= qty, waste_portions += qty. Available unchanged.
            string updateSql;
            if (evt.TerminalStatus == ReservationCounterTerminalStatus.Released)
            {
                updateSql = """
                    UPDATE menu.daily_menu_items
                    SET reserved_portions = GREATEST(0, reserved_portions - $1),
                        available_portions = GREATEST(0, prepared_portions - GREATEST(0, reserved_portions - $1) - consumed_portions - waste_portions),
                        out_of_stock = ((prepared_portions - GREATEST(0, reserved_portions - $1) - consumed_portions - waste_portions) <= 0),
                        updated_at = NOW()
                    WHERE daily_menu_item_id = $2
                    RETURNING daily_menu_item_id, planned_portions, prepared_portions, available_portions,
                              reserved_portions, consumed_portions, waste_portions, out_of_stock;
                    """;
            }
            else if (evt.TerminalStatus == ReservationCounterTerminalStatus.Consumed)
            {
                updateSql = """
                    UPDATE menu.daily_menu_items
                    SET reserved_portions = GREATEST(0, reserved_portions - $1),
                        consumed_portions = consumed_portions + $1,
                        available_portions = GREATEST(0, prepared_portions - GREATEST(0, reserved_portions - $1) - (consumed_portions + $1) - waste_portions),
                        out_of_stock = ((prepared_portions - GREATEST(0, reserved_portions - $1) - (consumed_portions + $1) - waste_portions) <= 0),
                        updated_at = NOW()
                    WHERE daily_menu_item_id = $2
                    RETURNING daily_menu_item_id, planned_portions, prepared_portions, available_portions,
                              reserved_portions, consumed_portions, waste_portions, out_of_stock;
                    """;
            }
            else // Waste
            {
                updateSql = """
                    UPDATE menu.daily_menu_items
                    SET reserved_portions = GREATEST(0, reserved_portions - $1),
                        waste_portions = waste_portions + $1,
                        available_portions = GREATEST(0, prepared_portions - GREATEST(0, reserved_portions - $1) - consumed_portions - (waste_portions + $1)),
                        out_of_stock = ((prepared_portions - GREATEST(0, reserved_portions - $1) - consumed_portions - (waste_portions + $1)) <= 0),
                        updated_at = NOW()
                    WHERE daily_menu_item_id = $2
                    RETURNING daily_menu_item_id, planned_portions, prepared_portions, available_portions,
                              reserved_portions, consumed_portions, waste_portions, out_of_stock;
                    """;
            }

            await using var updateCmd = new NpgsqlCommand(updateSql, conn, tx);
            updateCmd.Parameters.AddWithValue(evt.Quantity);
            updateCmd.Parameters.AddWithValue(evt.DailyMenuItemId);

            await using var reader = await updateCmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                await reader.CloseAsync();
                await tx.RollbackAsync(ct);
                throw new DailyMenuItemNotFoundException(evt.DailyMenuItemId);
            }

            var counters = MapRow(reader);
            await reader.CloseAsync();

            await tx.CommitAsync(ct);
            return new ApplyCounterResult(counters, IsIdempotentReplay: false);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<ApplyCounterResult> ApplyReservationAdjustmentAsync(
        ReservationAdjustmentCounterEvent evt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(evt);
        if (evt.DailyMenuItemId == Guid.Empty)
            throw new ArgumentException("DailyMenuItemId cannot be empty.", nameof(evt));
        if (evt.ReservationId == Guid.Empty)
            throw new ArgumentException("ReservationId cannot be empty.", nameof(evt));
        if (evt.ReturnedPortions < 0m || evt.WastedPortions < 0m)
            throw new InvalidCounterDeltaException(
                $"Adjusted portions cannot be negative, got returned {evt.ReturnedPortions} and wasted {evt.WastedPortions}.");

        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        try
        {
            // Serialises deliveries for one reservation so the previously applied amount read below cannot go stale.
            await using (var lockCmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended($1, 0));", conn, tx))
            {
                lockCmd.Parameters.AddWithValue(evt.ReservationId.ToString());
                await lockCmd.ExecuteNonQueryAsync(ct);
            }

            var returnedDelta = await AdvanceAdjustmentAsync(conn, tx, evt, "Returned", evt.ReturnedPortions, ct);
            var wastedDelta = await AdvanceAdjustmentAsync(conn, tx, evt, "Wasted", evt.WastedPortions, ct);
            if (returnedDelta == 0m && wastedDelta == 0m)
            {
                await tx.RollbackAsync(ct);
                var existing = await GetCountersAsync(evt.DailyMenuItemId, ct)
                    ?? throw new DailyMenuItemNotFoundException(evt.DailyMenuItemId);
                return new ApplyCounterResult(existing, IsIdempotentReplay: true);
            }

            // Both kinds leave consumed; wasted portions land in waste, so available (prepared less all four) is unchanged by waste.
            const string updateSql = """
                UPDATE menu.daily_menu_items
                SET consumed_portions = GREATEST(0, consumed_portions - $1 - $2),
                    waste_portions = waste_portions + $2,
                    available_portions = GREATEST(0, prepared_portions - reserved_portions - GREATEST(0, consumed_portions - $1 - $2) - (waste_portions + $2)),
                    out_of_stock = ((prepared_portions - reserved_portions - GREATEST(0, consumed_portions - $1 - $2) - (waste_portions + $2)) <= 0),
                    updated_at = NOW()
                WHERE daily_menu_item_id = $3
                RETURNING daily_menu_item_id, planned_portions, prepared_portions, available_portions,
                          reserved_portions, consumed_portions, waste_portions, out_of_stock;
                """;

            await using var updateCmd = new NpgsqlCommand(updateSql, conn, tx);
            updateCmd.Parameters.AddWithValue(returnedDelta);
            updateCmd.Parameters.AddWithValue(wastedDelta);
            updateCmd.Parameters.AddWithValue(evt.DailyMenuItemId);

            await using var reader = await updateCmd.ExecuteReaderAsync(ct);
            if (!await reader.ReadAsync(ct))
            {
                await reader.CloseAsync();
                await tx.RollbackAsync(ct);
                throw new DailyMenuItemNotFoundException(evt.DailyMenuItemId);
            }

            var counters = MapRow(reader);
            await reader.CloseAsync();

            await tx.CommitAsync(ct);
            return new ApplyCounterResult(counters, IsIdempotentReplay: false);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    /// <summary>Records the cumulative amount of an adjustment kind and returns how much of it is new; zero when nothing grew.</summary>
    private static async Task<decimal> AdvanceAdjustmentAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        ReservationAdjustmentCounterEvent evt,
        string eventType,
        decimal cumulative,
        CancellationToken ct)
    {
        if (cumulative <= 0m)
            return 0m;

        decimal previous;
        await using (var readCmd = new NpgsqlCommand(
            """
            SELECT quantity FROM menu.daily_menu_counter_applied_events
            WHERE daily_menu_item_id = $1 AND event_type = $2 AND source_event_id = $3;
            """,
            conn,
            tx))
        {
            readCmd.Parameters.AddWithValue(evt.DailyMenuItemId);
            readCmd.Parameters.AddWithValue(eventType);
            readCmd.Parameters.AddWithValue(evt.ReservationId);
            previous = await readCmd.ExecuteScalarAsync(ct) as decimal? ?? 0m;
        }

        if (cumulative <= previous)
            return 0m;

        await using var writeCmd = new NpgsqlCommand(
            """
            INSERT INTO menu.daily_menu_counter_applied_events (
                id, daily_menu_item_id, event_type, source_event_id, terminal_status, quantity, applied_at
            ) VALUES ($1, $2, $3, $4, NULL, $5, $6)
            ON CONFLICT (daily_menu_item_id, event_type, source_event_id)
            DO UPDATE SET quantity = EXCLUDED.quantity, applied_at = EXCLUDED.applied_at;
            """,
            conn,
            tx);
        writeCmd.Parameters.AddWithValue(Guid.NewGuid());
        writeCmd.Parameters.AddWithValue(evt.DailyMenuItemId);
        writeCmd.Parameters.AddWithValue(eventType);
        writeCmd.Parameters.AddWithValue(evt.ReservationId);
        writeCmd.Parameters.AddWithValue(cumulative);
        writeCmd.Parameters.AddWithValue(evt.OccurredAt ?? DateTimeOffset.UtcNow);
        await writeCmd.ExecuteNonQueryAsync(ct);
        return cumulative - previous;
    }

    public async Task<DailyMenuCounterRebuildReport> RebuildDailyMenuCountersAsync(
        Guid dailyMenuId,
        CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);

        try
        {
            // 1. Get all items for this daily menu
            const string getItemsSql = """
                SELECT daily_menu_item_id
                FROM menu.daily_menu_items
                WHERE daily_menu_id = $1;
                """;

            var itemIds = new List<Guid>();
            await using (var cmd = new NpgsqlCommand(getItemsSql, conn, tx))
            {
                cmd.Parameters.AddWithValue(dailyMenuId);
                await using var reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    itemIds.Add(reader.GetGuid(0));
                }
            }

            if (itemIds.Count == 0)
            {
                await tx.CommitAsync(ct);
                sw.Stop();
                return new DailyMenuCounterRebuildReport(0, sw.Elapsed);
            }

            // 2. Clear projection applied events for these items
            const string clearEventsSql = """
                DELETE FROM menu.daily_menu_counter_applied_events
                WHERE daily_menu_item_id = ANY($1);
                """;

            await using (var clearCmd = new NpgsqlCommand(clearEventsSql, conn, tx))
            {
                clearCmd.Parameters.AddWithValue(itemIds.ToArray());
                await clearCmd.ExecuteNonQueryAsync(ct);
            }

            // 3. For each item, compute authoritative figures from production outputs and portion reservations
            foreach (var itemId in itemIds)
            {
                // Authoritative prepared: sum of production_outputs for batches linked to this daily_menu_item_id
                const string prepSql = """
                    SELECT COALESCE(SUM(po.quantity), 0)
                    FROM production.production_outputs po
                    JOIN production.production_batches pb ON po.production_batch_id = pb.production_batch_id
                    WHERE pb.daily_menu_item_id = $1;
                    """;

                decimal authPrepared = 0m;
                await using (var pCmd = new NpgsqlCommand(prepSql, conn, tx))
                {
                    pCmd.Parameters.AddWithValue(itemId);
                    var val = await pCmd.ExecuteScalarAsync(ct);
                    if (val != null && val != DBNull.Value)
                        authPrepared = Convert.ToDecimal(val, CultureInfo.InvariantCulture);
                }

                // Also record applied events for these production outputs to re-establish idempotency baseline
                const string recordPrepEventsSql = """
                    INSERT INTO menu.daily_menu_counter_applied_events (
                        id, daily_menu_item_id, event_type, source_event_id, terminal_status, quantity, applied_at
                    )
                    SELECT gen_random_uuid(), $1, 'ProductionOutput', po.production_output_id, NULL, po.quantity, po.created_at
                    FROM production.production_outputs po
                    JOIN production.production_batches pb ON po.production_batch_id = pb.production_batch_id
                    WHERE pb.daily_menu_item_id = $1
                    ON CONFLICT (daily_menu_item_id, event_type, source_event_id) DO NOTHING;
                    """;
                await using (var repCmd = new NpgsqlCommand(recordPrepEventsSql, conn, tx))
                {
                    repCmd.Parameters.AddWithValue(itemId);
                    await repCmd.ExecuteNonQueryAsync(ct);
                }

                // Authoritative reservations by status:
                // Look up reservations where metadata->>'daily_menu_item_id' matches this item
                const string rsvSql = """
                    SELECT status, SUM(qty), SUM(returned), SUM(wasted)
                    FROM (
                        SELECT status,
                               (metadata->>'portion_count')::numeric AS qty,
                               COALESCE((metadata->>'portions_returned')::numeric, 0) AS returned,
                               COALESCE((metadata->>'portions_wasted')::numeric, 0) AS wasted
                        FROM inventory.portion_reservations
                        WHERE metadata->>'daily_menu_item_id' = $1
                        UNION ALL
                        SELECT 'Consumed', portion_count, returned_portions, wasted_portions
                        FROM menu.daily_menu_counter_sales
                        WHERE daily_menu_item_id = $2
                    ) sales
                    GROUP BY status;
                    """;

                decimal authReserved = 0m;
                decimal authConsumed = 0m;
                decimal authWaste = 0m;

                await using (var rCmd = new NpgsqlCommand(rsvSql, conn, tx))
                {
                    rCmd.Parameters.AddWithValue(itemId.ToString());
                    rCmd.Parameters.AddWithValue(itemId);
                    await using var rReader = await rCmd.ExecuteReaderAsync(ct);
                    while (await rReader.ReadAsync(ct))
                    {
                        var status = rReader.GetString(0);
                        var qty = rReader.GetDecimal(1);
                        if (string.Equals(status, "Reserved", StringComparison.OrdinalIgnoreCase))
                            authReserved += qty;
                        else if (string.Equals(status, "Consumed", StringComparison.OrdinalIgnoreCase))
                        {
                            var wasted = rReader.GetDecimal(3);
                            authConsumed += qty - rReader.GetDecimal(2) - wasted;
                            authWaste += wasted;
                        }
                        else if (string.Equals(status, "Waste", StringComparison.OrdinalIgnoreCase))
                            authWaste += qty;
                    }
                }

                // Re-record reservation applied events
                const string recordRsvCreatedSql = """
                    INSERT INTO menu.daily_menu_counter_applied_events (
                        id, daily_menu_item_id, event_type, source_event_id, terminal_status, quantity, applied_at
                    )
                    SELECT gen_random_uuid(), $1, 'Reserved', id, NULL, (metadata->>'portion_count')::numeric, reserved_at
                    FROM inventory.portion_reservations
                    WHERE metadata->>'daily_menu_item_id' = $2
                    ON CONFLICT (daily_menu_item_id, event_type, source_event_id) DO NOTHING;
                    """;
                await using (var repRsvCmd1 = new NpgsqlCommand(recordRsvCreatedSql, conn, tx))
                {
                    repRsvCmd1.Parameters.AddWithValue(itemId);
                    repRsvCmd1.Parameters.AddWithValue(itemId.ToString());
                    await repRsvCmd1.ExecuteNonQueryAsync(ct);
                }

                const string recordRsvTerminalSql = """
                    INSERT INTO menu.daily_menu_counter_applied_events (
                        id, daily_menu_item_id, event_type, source_event_id, terminal_status, quantity, applied_at
                    )
                    SELECT gen_random_uuid(), $1, 'Terminal', id, status, (metadata->>'portion_count')::numeric, COALESCE(transitioned_at, NOW())
                    FROM inventory.portion_reservations
                    WHERE metadata->>'daily_menu_item_id' = $2 AND status IN ('Released', 'Consumed', 'Waste')
                    ON CONFLICT (daily_menu_item_id, event_type, source_event_id) DO NOTHING;
                    """;
                await using (var repRsvCmd2 = new NpgsqlCommand(recordRsvTerminalSql, conn, tx))
                {
                    repRsvCmd2.Parameters.AddWithValue(itemId);
                    repRsvCmd2.Parameters.AddWithValue(itemId.ToString());
                    await repRsvCmd2.ExecuteNonQueryAsync(ct);
                }

                // The returned and wasted shares of consumed rows are cumulative, so their applied-event records are rebuilt too.
                foreach (var (eventType, key) in new[] { ("Returned", "portions_returned"), ("Wasted", "portions_wasted") })
                {
                    await using var adjustCmd = new NpgsqlCommand(
                        $"""
                        INSERT INTO menu.daily_menu_counter_applied_events (
                            id, daily_menu_item_id, event_type, source_event_id, terminal_status, quantity, applied_at
                        )
                        SELECT gen_random_uuid(), $1, '{eventType}', id, NULL, (metadata->>'{key}')::numeric, NOW()
                        FROM inventory.portion_reservations
                        WHERE metadata->>'daily_menu_item_id' = $2 AND status = 'Consumed'
                          AND COALESCE((metadata->>'{key}')::numeric, 0) > 0
                        ON CONFLICT (daily_menu_item_id, event_type, source_event_id) DO NOTHING;
                        """,
                        conn,
                        tx);
                    adjustCmd.Parameters.AddWithValue(itemId);
                    adjustCmd.Parameters.AddWithValue(itemId.ToString());
                    await adjustCmd.ExecuteNonQueryAsync(ct);
                }

                // Counter sales of lines without a stock location get the same applied-event records as reservations.
                foreach (var saleEventsSql in new[]
                         {
                             """
                             INSERT INTO menu.daily_menu_counter_applied_events (id, daily_menu_item_id, event_type, source_event_id, terminal_status, quantity, applied_at)
                             SELECT gen_random_uuid(), $1, 'Reserved', order_item_id, NULL, portion_count, occurred_at
                             FROM menu.daily_menu_counter_sales WHERE daily_menu_item_id = $1
                             ON CONFLICT (daily_menu_item_id, event_type, source_event_id) DO NOTHING;
                             """,
                             """
                             INSERT INTO menu.daily_menu_counter_applied_events (id, daily_menu_item_id, event_type, source_event_id, terminal_status, quantity, applied_at)
                             SELECT gen_random_uuid(), $1, 'Terminal', order_item_id, 'Consumed', portion_count, occurred_at
                             FROM menu.daily_menu_counter_sales WHERE daily_menu_item_id = $1
                             ON CONFLICT (daily_menu_item_id, event_type, source_event_id) DO NOTHING;
                             """,
                             """
                             INSERT INTO menu.daily_menu_counter_applied_events (id, daily_menu_item_id, event_type, source_event_id, terminal_status, quantity, applied_at)
                             SELECT gen_random_uuid(), $1, 'Returned', order_item_id, NULL, returned_portions, occurred_at
                             FROM menu.daily_menu_counter_sales WHERE daily_menu_item_id = $1 AND returned_portions > 0
                             ON CONFLICT (daily_menu_item_id, event_type, source_event_id) DO NOTHING;
                             """,
                             """
                             INSERT INTO menu.daily_menu_counter_applied_events (id, daily_menu_item_id, event_type, source_event_id, terminal_status, quantity, applied_at)
                             SELECT gen_random_uuid(), $1, 'Wasted', order_item_id, NULL, wasted_portions, occurred_at
                             FROM menu.daily_menu_counter_sales WHERE daily_menu_item_id = $1 AND wasted_portions > 0
                             ON CONFLICT (daily_menu_item_id, event_type, source_event_id) DO NOTHING;
                             """
                         })
                {
                    await using var saleEventsCmd = new NpgsqlCommand(saleEventsSql, conn, tx);
                    saleEventsCmd.Parameters.AddWithValue(itemId);
                    await saleEventsCmd.ExecuteNonQueryAsync(ct);
                }

                var authAvailable = Math.Max(0m, authPrepared - authReserved - authConsumed - authWaste);
                var isOutOfStock = authAvailable <= 0m;

                // 4. Update projection on menu.daily_menu_items
                const string updateItemSql = """
                    UPDATE menu.daily_menu_items
                    SET prepared_portions = $1,
                        reserved_portions = $2,
                        consumed_portions = $3,
                        waste_portions = $4,
                        available_portions = $5,
                        out_of_stock = $6,
                        updated_at = NOW()
                    WHERE daily_menu_item_id = $7;
                    """;

                await using (var uCmd = new NpgsqlCommand(updateItemSql, conn, tx))
                {
                    uCmd.Parameters.AddWithValue(authPrepared);
                    uCmd.Parameters.AddWithValue(authReserved);
                    uCmd.Parameters.AddWithValue(authConsumed);
                    uCmd.Parameters.AddWithValue(authWaste);
                    uCmd.Parameters.AddWithValue(authAvailable);
                    uCmd.Parameters.AddWithValue(isOutOfStock);
                    uCmd.Parameters.AddWithValue(itemId);
                    await uCmd.ExecuteNonQueryAsync(ct);
                }
            }

            await tx.CommitAsync(ct);
            sw.Stop();
            return new DailyMenuCounterRebuildReport(itemIds.Count, sw.Elapsed);
        }
        catch
        {
            await tx.RollbackAsync(ct);
            throw;
        }
    }

    public async Task<DailyMenuCounterDriftReport> DetectDriftAsync(
        Guid dailyMenuId,
        CancellationToken ct = default)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);

        const string sql = """
            SELECT
                dmi.daily_menu_item_id,
                dmi.prepared_portions AS proj_prep,
                COALESCE(auth_prep.qty, 0) AS auth_prep,
                dmi.reserved_portions AS proj_rsv,
                COALESCE(auth_rsv.qty, 0) AS auth_rsv,
                dmi.consumed_portions AS proj_cons,
                COALESCE(auth_cons.qty, 0) AS auth_cons,
                dmi.waste_portions AS proj_waste,
                COALESCE(auth_waste.qty, 0) AS auth_waste,
                dmi.available_portions AS proj_avail
            FROM menu.daily_menu_items dmi
            LEFT JOIN (
                SELECT pb.daily_menu_item_id, SUM(po.quantity) AS qty
                FROM production.production_outputs po
                JOIN production.production_batches pb ON po.production_batch_id = pb.production_batch_id
                WHERE pb.daily_menu_item_id IS NOT NULL
                GROUP BY pb.daily_menu_item_id
            ) auth_prep ON auth_prep.daily_menu_item_id = dmi.daily_menu_item_id
            LEFT JOIN (
                SELECT (metadata->>'daily_menu_item_id')::uuid AS item_id, SUM((metadata->>'portion_count')::numeric) AS qty
                FROM inventory.portion_reservations
                WHERE status = 'Reserved' AND metadata->>'daily_menu_item_id' IS NOT NULL
                GROUP BY (metadata->>'daily_menu_item_id')::uuid
            ) auth_rsv ON auth_rsv.item_id = dmi.daily_menu_item_id
            LEFT JOIN (
                SELECT item_id, SUM(qty) AS qty
                FROM (
                    SELECT (metadata->>'daily_menu_item_id')::uuid AS item_id,
                           (metadata->>'portion_count')::numeric
                           - COALESCE((metadata->>'portions_returned')::numeric, 0)
                           - COALESCE((metadata->>'portions_wasted')::numeric, 0) AS qty
                    FROM inventory.portion_reservations
                    WHERE status = 'Consumed' AND metadata->>'daily_menu_item_id' IS NOT NULL
                    UNION ALL
                    SELECT daily_menu_item_id, portion_count - returned_portions - wasted_portions
                    FROM menu.daily_menu_counter_sales
                ) cons
                GROUP BY item_id
            ) auth_cons ON auth_cons.item_id = dmi.daily_menu_item_id
            LEFT JOIN (
                SELECT item_id, SUM(qty) AS qty
                FROM (
                    SELECT (metadata->>'daily_menu_item_id')::uuid AS item_id,
                           CASE WHEN status = 'Waste' THEN (metadata->>'portion_count')::numeric
                                ELSE COALESCE((metadata->>'portions_wasted')::numeric, 0) END AS qty
                    FROM inventory.portion_reservations
                    WHERE status IN ('Waste', 'Consumed') AND metadata->>'daily_menu_item_id' IS NOT NULL
                    UNION ALL
                    SELECT daily_menu_item_id, wasted_portions
                    FROM menu.daily_menu_counter_sales
                ) waste
                GROUP BY item_id
            ) auth_waste ON auth_waste.item_id = dmi.daily_menu_item_id
            WHERE dmi.daily_menu_id = $1;
            """;

        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue(dailyMenuId);

        var drifts = new List<DailyMenuCounterDrift>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var itemId = reader.GetGuid(0);
            var projPrep = reader.GetDecimal(1);
            var authPrep = reader.GetDecimal(2);
            var projRsv = reader.GetDecimal(3);
            var authRsv = reader.GetDecimal(4);
            var projCons = reader.GetDecimal(5);
            var authCons = reader.GetDecimal(6);
            var projWaste = reader.GetDecimal(7);
            var authWaste = reader.GetDecimal(8);
            var projAvail = reader.GetDecimal(9);

            var expectedAvail = Math.Max(0m, authPrep - authRsv - authCons - authWaste);

            var prepDrift = projPrep - authPrep;
            var rsvDrift = projRsv - authRsv;
            var consDrift = projCons - authCons;
            var wasteDrift = projWaste - authWaste;
            var availDrift = projAvail - expectedAvail;

            if (prepDrift != 0 || rsvDrift != 0 || consDrift != 0 || wasteDrift != 0 || availDrift != 0)
            {
                drifts.Add(new DailyMenuCounterDrift(
                    DailyMenuItemId: itemId,
                    ProjectedPrepared: projPrep,
                    AuthoritativePrepared: authPrep,
                    PreparedDrift: prepDrift,
                    ProjectedReserved: projRsv,
                    AuthoritativeReserved: authRsv,
                    ReservedDrift: rsvDrift,
                    ProjectedConsumed: projCons,
                    AuthoritativeConsumed: authCons,
                    ConsumedDrift: consDrift,
                    ProjectedWaste: projWaste,
                    AuthoritativeWaste: authWaste,
                    WasteDrift: wasteDrift,
                    ProjectedAvailable: projAvail,
                    AuthoritativeAvailable: expectedAvail,
                    AvailableDrift: availDrift));
            }
        }

        return new DailyMenuCounterDriftReport(drifts.Count > 0, drifts);
    }

    private static DailyMenuItemCounters MapRow(NpgsqlDataReader reader)
    {
        return new DailyMenuItemCounters(
            DailyMenuItemId: reader.GetGuid(0),
            PlannedPortions: reader.GetDecimal(1),
            PreparedPortions: reader.GetDecimal(2),
            AvailablePortions: reader.GetDecimal(3),
            ReservedPortions: reader.GetDecimal(4),
            ConsumedPortions: reader.GetDecimal(5),
            WastePortions: reader.GetDecimal(6),
            IsOutOfStock: reader.GetBoolean(7));
    }
}
