using ALKAROS.Payments.Allocations.Persistence;
using ALKAROS.Payments.PaymentAggregate;

namespace ALKAROS.Payments.SettlementPolicy;

/// <summary>
/// The one rule that decides which payments still hold money toward a bill. The allocation ceiling, the remaining
/// amount shown to the cashier, the cash and EFT pre-checks and the closure projection all use it, so they cannot
/// disagree. A partly refunded payment keeps counting at its approved amount; a fully refunded one stops counting.
/// </summary>
public static class PaymentSettlementRules
{
    public static bool CountsTowardSettlement(PaymentStatus status) =>
        status is PaymentStatus.Approved or PaymentStatus.PartiallyRefunded;

    /// <summary>The allocated total that still counts: allocations whose payment holds money.</summary>
    public static decimal CountedAllocatedTotal(IEnumerable<PaymentAllocation> allocations, IEnumerable<Payment> payments)
    {
        var counted = payments.Where(p => CountsTowardSettlement(p.Status)).Select(p => p.Id).ToHashSet();
        return allocations.Where(a => counted.Contains(a.PaymentId)).Sum(a => a.Amount);
    }
}
