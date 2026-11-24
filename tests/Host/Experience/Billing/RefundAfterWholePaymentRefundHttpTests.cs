using System.Net;
using Xunit;

namespace ALKAROS.Host.Experience.Billing.Tests;

public sealed partial class PaymentRefundHttpTests
{
    [Fact]
    public async Task TheLastItemsAfterAWholePaymentRefundAreRefundedFromWhatTheirPaymentStillHolds()
    {
        var seeded = await _database.SeedBillAsync();
        var first = await CashPaymentAsync(seeded.BillId, 100m);
        var second = await CardPaymentAsync(seeded.BillId, 150m);
        await OpenSessionAsync(_cashierId);
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var soup = await RequestItemsAsync(client, seeded.BillId, first, [new RefundItemInputV1(seeded.SecondItemId, 1m, false)]);
        await DecideAsync(client, soup.RequestId, "approve", _managerCookie);
        var wholeCard = await RequestAsync(client, seeded.BillId, second, "Kalanı iade");
        Assert.Equal("AwaitingManualRefund", (await DecideAsync(client, wholeCard.RequestId, "approve", _managerCookie)).Status);
        using var slip = await client.SendAsync(
            Post($"refund-requests/{wholeCard.RequestId:D}/complete", _cashierCookie, new RefundCompleteInputV1("POS-1201", null)));
        Assert.Equal(HttpStatusCode.OK, slip.StatusCode);

        var rest = await RequestItemsAsync(client, seeded.BillId, first, [new RefundItemInputV1(seeded.FirstItemId, 2m, false)]);
        var approved = await DecideAsync(client, rest.RequestId, "approve", _managerCookie);

        Assert.Equal(50m, rest.Amount);
        Assert.Equal("Completed", approved.Status);
        Assert.True(approved.BillCancelled);
        Assert.Equal(100m, await Scalar<decimal>("SELECT COALESCE(SUM(amount), 0) FROM payments.payment_reversals WHERE payment_id = @p", first));
        Assert.Equal(150m, await Scalar<decimal>("SELECT COALESCE(SUM(amount), 0) FROM payments.payment_reversals WHERE payment_id = @p", second));
    }

    [Fact]
    public async Task AnItemRefundStillCannotTakeMoreThanItsPaymentHoldsBeyondWhatWholePaymentRefundsAccountFor()
    {
        var seeded = await _database.SeedBillAsync();
        var first = await CashPaymentAsync(seeded.BillId, 100m);
        var second = await CashPaymentAsync(seeded.BillId, 100m);
        var third = await CashPaymentAsync(seeded.BillId, 50m);
        await OpenSessionAsync(_cashierId);
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var soup = await RequestItemsAsync(client, seeded.BillId, first, [new RefundItemInputV1(seeded.SecondItemId, 1m, false)]);
        await DecideAsync(client, soup.RequestId, "approve", _managerCookie);
        var wholeThird = await RequestAsync(client, seeded.BillId, third, "Kalanı iade");
        await DecideAsync(client, wholeThird.RequestId, "approve", _managerCookie);

        using var tooMuch = await SendItemsAsync(client, seeded.BillId, second, [new RefundItemInputV1(seeded.FirstItemId, 2m, false)]);

        Assert.Equal(HttpStatusCode.Conflict, tooMuch.StatusCode);
        Assert.Equal("REFUND_AMOUNT_EXCEEDS_PAYMENT", await ErrorCode(tooMuch));
        Assert.Equal(2L, await Scalar<long>("SELECT count(*) FROM payments.refund_requests WHERE bill_id = @p", seeded.BillId));
    }
}
