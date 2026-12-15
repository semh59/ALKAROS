using ALKAROS.Billing.Adjustments;
using ALKAROS.Billing.BillFoundation;
using Npgsql;
using NpgsqlTypes;

namespace ALKAROS.Host.Experience.Billing;

/// <summary>
/// The per-bill settlement lock and the "has money moved" rule that decide whether a bill or its order may still
/// be cancelled. Every payment path takes the same <c>bill-settlement</c> lock and re-reads the bill under it, so
/// a cancellation that takes the lock first leaves a waiting tender to find the bill cancelled.
/// </summary>
internal static class BillMoneyGuard
{
    public static async Task LockBillAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid billId, CancellationToken cancellationToken)
    {
        await using var lockCommand = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtext($1)::bigint);", connection, transaction);
        lockCommand.Parameters.AddWithValue($"bill-settlement:{billId:N}");
        await lockCommand.ExecuteNonQueryAsync(cancellationToken);
    }

    public static Task LockOrderBillsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid orderId,
        HashSet<Guid> lockedBillIds,
        CancellationToken cancellationToken) =>
        LockBillsOfOrdersAsync(connection, transaction, [orderId], lockedBillIds, cancellationToken);

    /// <summary>
    /// Locks every bill of the orders not locked yet, all of them in one id order (the order every caller takes), so a bill
    /// merged from several orders cannot be locked crosswise by two callers that start from different orders.
    /// </summary>
    public static async Task LockBillsOfOrdersAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Guid[] orderIds,
        HashSet<Guid> lockedBillIds,
        CancellationToken cancellationToken)
    {
        var billIds = new List<Guid>();
        await using (var read = new NpgsqlCommand(
            $"""
            SELECT DISTINCT b.bill_id FROM billing.bills b
            JOIN unnest(@order_ids) AS u(order_id) ON {BillOrderLink.Matches("b", "u.order_id")}
            ORDER BY b.bill_id;
            """, connection, transaction))
        {
            read.Parameters.Add("order_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid).Value = orderIds;
            await using var reader = await read.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                billIds.Add(reader.GetGuid(0));
        }

        foreach (var billId in billIds.Where(lockedBillIds.Add))
            await LockBillAsync(connection, transaction, billId, cancellationToken);
    }

    /// <summary>
    /// An allocation, or a payment still in flight, holds money; a payment refunded in full no longer does.
    /// (Recalling a check from the till is stricter: any allocation at all blocks it.)
    /// </summary>
    public static async Task<bool> BillHasMoneyAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid billId, CancellationToken cancellationToken)
    {
        await using var money = new NpgsqlCommand(BillMoneyPredicate("@bill_id"), connection, transaction);
        money.Parameters.Add("bill_id", NpgsqlDbType.Uuid).Value = billId;
        return (bool)(await money.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>What the bill holds now: everything allocated to it minus every refund of its payments.</summary>
    public static async Task<decimal> ReadCollectedAsync(
        NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid billId, CancellationToken cancellationToken)
    {
        await using var collected = new NpgsqlCommand(
            """
            SELECT COALESCE((SELECT SUM(amount) FROM payments.payment_allocations WHERE bill_id = @bill_id), 0)
                 - COALESCE((SELECT SUM(r.amount) FROM payments.payment_reversals r
                             JOIN payments.payments p ON p.payment_id = r.payment_id WHERE p.bill_id = @bill_id), 0);
            """, connection, transaction);
        collected.Parameters.Add("bill_id", NpgsqlDbType.Uuid).Value = billId;
        return (decimal)(await collected.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>
    /// Refuses a change to the bill's lines that would leave its payable below its fixed discount, or below what the bill
    /// already holds. Takes the bill row and then the allocation lock, the order the tender and discount paths take them in,
    /// so a concurrent payment or refund cannot slip past the check. The caller holds the bill-settlement lock.
    /// </summary>
    public static async Task EnsureLineChangeKeepsCollectedAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        Bill updated,
        IReadOnlyList<BillAdjustment> adjustments,
        CancellationToken cancellationToken)
    {
        await using (var rowLock = new NpgsqlCommand(
            "SELECT 1 FROM billing.bills WHERE bill_id = @bill FOR UPDATE;", connection, transaction))
        {
            rowLock.Parameters.AddWithValue("bill", updated.Id);
            await rowLock.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var allocationLock = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtext($1)::bigint);", connection, transaction))
        {
            allocationLock.Parameters.AddWithValue($"payment-allocation:{updated.Id:N}");
            await allocationLock.ExecuteNonQueryAsync(cancellationToken);
        }

        // Throws DiscountExceedsPayableException when the fixed discount no longer fits the payable.
        var summary = AdjustmentCalculator.Calculate(updated, adjustments);
        var collectedAmount = await ReadCollectedAsync(connection, transaction, updated.Id, cancellationToken);
        if (summary.AdjustedPayableAmount < collectedAmount)
            throw new BillDiscountBelowCollectedException(updated.Id, summary.AdjustedPayableAmount, collectedAmount);
    }

    /// <summary>A payment that may still be approved: its amount is not allocated yet, but the bill's collected total is not final.</summary>
    public static async Task<bool> BillHasPaymentInFlightAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid billId, CancellationToken cancellationToken)
    {
        await using var inFlight = new NpgsqlCommand($"SELECT {InFlightPredicate("@bill_id")};", connection, transaction);
        inFlight.Parameters.Add("bill_id", NpgsqlDbType.Uuid).Value = billId;
        return (bool)(await inFlight.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>True when any bill of the order is Paid or holds money.</summary>
    public static async Task<bool> OrderHasMoneyAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid orderId, CancellationToken cancellationToken)
    {
        await using var money = new NpgsqlCommand(
            $"""
            SELECT EXISTS (
                SELECT 1 FROM billing.bills ob
                WHERE {BillOrderLink.Matches("ob", "@order_id")}
                  AND (ob.status = 'Paid' OR ({BillMoneyPredicate("ob.bill_id")})));
            """, connection, transaction);
        money.Parameters.Add("order_id", NpgsqlDbType.Uuid).Value = orderId;
        return (bool)(await money.ExecuteScalarAsync(cancellationToken))!;
    }

    private static string BillMoneyPredicate(string billId) => $"""
        SELECT EXISTS (SELECT 1 FROM payments.payment_allocations a
                       JOIN payments.payments ap ON ap.payment_id = a.payment_id
                       WHERE a.bill_id = {billId} AND ap.status <> 'Refunded')
            OR {InFlightPredicate(billId)}
        """;

    private static string InFlightPredicate(string billId) => $"""
        EXISTS (SELECT 1 FROM payments.payments p
                WHERE p.bill_id = {billId} AND p.status IN ('Pending', 'Unknown', 'ReconciliationRequired'))
        """;
}

/// <summary>An item comp was refused because a payment of the bill may still be approved and change what was collected.</summary>
public sealed class CompWhilePaymentInFlightException(Guid billId)
    : Exception($"Bill {billId} has a payment that is not settled yet.");
