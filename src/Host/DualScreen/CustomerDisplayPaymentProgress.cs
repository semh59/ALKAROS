using ALKAROS.Billing.Adjustments;
using ALKAROS.Billing.BillFoundation;
using ALKAROS.Billing.PaymentClosure;
using ALKAROS.Payments.Allocations.Persistence;
using ALKAROS.Payments.PaymentAggregate;

namespace ALKAROS.Host.DualScreen;

/// <summary>A live bill with the adjustments and payments the display statement is built from.</summary>
public sealed record BillStatement(Bill Bill, IReadOnlyList<BillAdjustment> Adjustments, BillPaymentClosureProjection Projection);

/// <summary>
/// Rebuilds a display snapshot from the order's bills. The snapshot itself is built from the order alone, so without
/// this the guest sees neither a bill discount nor a tip, and keeps seeing the full total after a partial payment.
/// </summary>
public static class CustomerDisplayPaymentProgress
{
    private const string ActiveState = "Active";
    private const string CompletedState = "Completed";
    private const string IdleState = "Idle";

    public const string PartiallyPaidMessage = "Ödemenizin bir bölümü alındı; kalan tutar ödenecek.";

    public const string BillCancelledMessage = "Hesap iptal edildi.";

    // The lira sign leads, as the customer screen's own amounts do (formatMoney in the client).
    public static string BillRefundedMessage(decimal refundedTotal) =>
        $"İade tamamlandı. ₺{refundedTotal.ToString("N2", System.Globalization.CultureInfo.GetCultureInfo("tr-TR"))} iade edildi.";

    public static async Task<CustomerDisplaySnapshotDto> AttachAsync(
        CustomerDisplaySnapshotDto snapshot,
        IBillRepository bills,
        IBillAdjustmentRepository adjustments,
        IPaymentRepository payments,
        IPaymentAllocationRepository allocations,
        CancellationToken cancellationToken)
    {
        if (snapshot.OrderId is not { } orderId || snapshot.State is not (ActiveState or CompletedState))
            return snapshot;

        var live = new List<BillStatement>();
        var anyCancelled = false;
        var refundedTotal = 0m;
        foreach (var bill in await bills.GetByOrderIdAsync(orderId, cancellationToken))
        {
            if (bill.Status == BillState.Cancelled)
            {
                anyCancelled = true;
                refundedTotal += RefundedTotal(await payments.GetByBillIdAsync(bill.Id, cancellationToken));
                continue;
            }

            // One read of the adjustments feeds both the statement and the payment projection, so they cannot disagree.
            var billAdjustments = await adjustments.GetByBillIdAsync(bill.Id, cancellationToken);
            var projection = BillPaymentClosureCalculator.Compute(
                bill,
                await payments.GetByBillIdAsync(bill.Id, cancellationToken),
                await allocations.GetByBillIdAsync(bill.Id, cancellationToken),
                billAdjustments);
            live.Add(new BillStatement(bill, billAdjustments, projection));
        }

        return Apply(snapshot, live, anyCancelled, refundedTotal);
    }

    /// <param name="live">The order's bills that are not cancelled.</param>
    /// <param name="anyBillCancelled">
    /// Whether the order also has a cancelled bill. An order whose bills are all cancelled has nothing left to pay,
    /// even when it still has unsent items, so the display returns to idle at once.
    /// </param>
    /// <remarks>
    /// Only the cashier's own read carries a table number. A table order outlives its cancelled bill (the table keeps it
    /// and takes new lines), so there it stays; a quick sale and the customer display are cleared.
    /// </remarks>
    public static CustomerDisplaySnapshotDto Apply(
        CustomerDisplaySnapshotDto snapshot, IReadOnlyCollection<BillStatement> live, bool anyBillCancelled = false, decimal refundedTotal = 0m)
    {
        if (snapshot.State is not (ActiveState or CompletedState))
            return snapshot;

        // A paid order is Completed, so a refund that closes its bill has to clear it too; a cancel without a refund never reaches it.
        if (live.Count == 0)
            return anyBillCancelled && snapshot.TableNumber is null && (snapshot.State == ActiveState || refundedTotal > 0m)
                ? Cleared(snapshot, refundedTotal)
                : snapshot;

        var summaries = live.Select(s => AdjustmentCalculator.Calculate(s.Bill, s.Adjustments)).ToList();
        var lines = live
            .SelectMany(s => s.Bill.Items)
            .Select(item => new CustomerDisplayLineDto(
                item.OrderItemId, item.ProductNameSnapshot, item.Quantity, item.UnitPrice, item.LineSubtotal, item.DiscountAmount))
            .ToList();
        var paid = live.Sum(s => s.Projection.AllocatedTotal);
        var remaining = live.Zip(summaries).Sum(pair => Math.Max(0m, pair.Second.AdjustedPayableAmount - pair.First.Projection.AllocatedTotal));
        return snapshot with
        {
            Lines = lines,
            Subtotal = lines.Sum(line => line.LineTotal),
            DiscountTotal = lines.Sum(line => line.DiscountAmount) + summaries.Sum(s => s.TotalDiscounts),
            TipTotal = summaries.Sum(s => s.TotalTips),
            FeeTotal = summaries.Sum(s => s.TotalFees),
            TaxTotal = summaries.Sum(s => s.AdjustedTaxTotal),
            Total = summaries.Sum(s => s.AdjustedPayableAmount),
            PaidTotal = paid,
            RemainingTotal = remaining,
            Message = snapshot.State == ActiveState && paid > 0m && remaining > 0m ? PartiallyPaidMessage : snapshot.Message,
        };
    }

    /// <summary>What was paid back on a bill. A bill closes by refund only when no payment still holds money, so every refunded payment was refunded in full.</summary>
    public static decimal RefundedTotal(IEnumerable<Payment> billPayments)
        => billPayments.Where(p => p.Status == PaymentStatus.Refunded).Sum(p => p.ApprovedAmount ?? 0m);

    private static CustomerDisplaySnapshotDto Cleared(CustomerDisplaySnapshotDto snapshot, decimal refundedTotal) => snapshot with
    {
        State = IdleState,
        Lines = [],
        Subtotal = 0m,
        DiscountTotal = 0m,
        TipTotal = 0m,
        FeeTotal = 0m,
        TaxTotal = 0m,
        Total = 0m,
        PaidTotal = 0m,
        RemainingTotal = null,
        Message = refundedTotal > 0m ? BillRefundedMessage(refundedTotal) : BillCancelledMessage,
    };
}
