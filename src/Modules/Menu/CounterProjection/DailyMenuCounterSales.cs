using ALKAROS.IntegrationContracts;
using Npgsql;

namespace ALKAROS.Menu.CounterProjection;

public sealed record DailyMenuCounterSale(Guid OrderItemId, Guid DailyMenuItemId, decimal PortionCount, DateTimeOffset OccurredAt);

public sealed record DailyMenuCounterOutboxEvent(string EventType, Guid AggregateId, byte[] Payload);

/// <summary>
/// Records the daily menu counter sales of order lines whose stock item has no default location. Such a line
/// has no portion reservation, so this table is the only record of its count. The counter events use the order
/// item id as their source id, so delivery, return and rebuild follow the reservation rules.
/// Each method returns the event the caller must enqueue in the same transaction, or null when nothing changed.
/// </summary>
public sealed class PostgresDailyMenuCounterSales
{
    /// <summary>Records a sale once; a redelivered sale returns null and changes nothing.</summary>
    public static async Task<DailyMenuCounterOutboxEvent?> RecordSaleAsync(
        DailyMenuCounterSale sale,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sale);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);
        if (sale.OrderItemId == Guid.Empty || sale.DailyMenuItemId == Guid.Empty)
            throw new ArgumentException("A counter sale needs its order item and daily menu item.", nameof(sale));
        if (sale.PortionCount <= 0m)
            throw new ArgumentException($"A counter sale needs a portion count above zero, got {sale.PortionCount}.", nameof(sale));

        const string insertSql = """
            INSERT INTO menu.daily_menu_counter_sales (order_item_id, daily_menu_item_id, portion_count, occurred_at)
            VALUES ($1, $2, $3, $4)
            ON CONFLICT (order_item_id) DO NOTHING
            RETURNING order_item_id;
            """;

        await using (var insert = new NpgsqlCommand(insertSql, connection, transaction))
        {
            insert.Parameters.AddWithValue(sale.OrderItemId);
            insert.Parameters.AddWithValue(sale.DailyMenuItemId);
            insert.Parameters.AddWithValue(sale.PortionCount);
            insert.Parameters.AddWithValue(sale.OccurredAt);
            if (await insert.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null)
                return null;
        }

        return new DailyMenuCounterOutboxEvent(
            DailyMenuCounterIntegrationEventTypes.PortionStatusChanged,
            sale.OrderItemId,
            IntegrationEventSerializer.Serialize(new DailyMenuPortionStatusChanged(
                sale.OrderItemId, sale.DailyMenuItemId, sale.PortionCount, "Consumed", sale.OccurredAt)));
    }

    public static Task<DailyMenuCounterOutboxEvent?> ReturnAsync(
        Guid orderItemId,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken = default) =>
        AdjustAsync(
            orderItemId,
            "returned_portions = portion_count - wasted_portions",
            connection,
            transaction,
            cancellationToken);

    public static Task<DailyMenuCounterOutboxEvent?> WasteRemainingAsync(
        Guid orderItemId,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken = default) =>
        AdjustAsync(
            orderItemId,
            "wasted_portions = portion_count - returned_portions",
            connection,
            transaction,
            cancellationToken);

    private static async Task<DailyMenuCounterOutboxEvent?> AdjustAsync(
        Guid orderItemId,
        string assignment,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        // Repeating the call finds nothing left to give back or waste, so it changes nothing and sends no event.
        var updateSql = $"""
            UPDATE menu.daily_menu_counter_sales
            SET {assignment}
            WHERE order_item_id = $1 AND returned_portions + wasted_portions < portion_count
            RETURNING daily_menu_item_id, portion_count, returned_portions, wasted_portions;
            """;

        Guid dailyMenuItemId;
        decimal portionCount;
        decimal returned;
        decimal wasted;
        await using (var update = new NpgsqlCommand(updateSql, connection, transaction))
        {
            update.Parameters.AddWithValue(orderItemId);
            await using var reader = await update.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                return null;
            dailyMenuItemId = reader.GetGuid(0);
            portionCount = reader.GetDecimal(1);
            returned = reader.GetDecimal(2);
            wasted = reader.GetDecimal(3);
        }

        return new DailyMenuCounterOutboxEvent(
            DailyMenuCounterIntegrationEventTypes.PortionAdjusted,
            orderItemId,
            IntegrationEventSerializer.Serialize(new DailyMenuPortionAdjusted(
                orderItemId, dailyMenuItemId, portionCount, returned, wasted, DateTimeOffset.UtcNow)));
    }
}
