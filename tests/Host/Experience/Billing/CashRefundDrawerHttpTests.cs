using System.Net;
using Xunit;

namespace ALKAROS.Host.Experience.Billing.Tests;

/// <summary>
/// V1-RMD-1284: a cash refund pays cash out of the till, so it is refused when the till does not hold that cash, the same
/// rule a cash-out is checked against.
/// </summary>
public sealed partial class PaymentRefundHttpTests
{
    [Fact]
    public async Task ACashRefundThatWouldOverdrawTheDrawerIsRefusedAndNothingIsWritten()
    {
        var seeded = await _database.SeedBillAsync();
        var sessionId = await OpenSessionAsync(_cashierId);
        var paymentId = await CashPaymentAsync(seeded.BillId, 100m, sessionId);
        await CashOutAsync(sessionId, 100m);
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var request = await RequestAsync(client, seeded.BillId, paymentId, "Yanlış tutar alındı");

        using var response = await client.SendAsync(Post($"refund-requests/{request.RequestId:D}/approve", _managerCookie));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("CASH_OUT_EXCEEDS_DRAWER", await ErrorCode(response));
        Assert.Equal("Requested", await Scalar<string>(
            "SELECT status FROM payments.refund_requests WHERE refund_request_id = @p", request.RequestId));
        Assert.Equal("Approved", await Scalar<string>("SELECT status FROM payments.payments WHERE payment_id = @p", paymentId));
        Assert.NotEqual("Cancelled", await Scalar<string>("SELECT status FROM billing.bills WHERE bill_id = @p", seeded.BillId));
        Assert.Equal(0L, await Scalar<long>(
            "SELECT count(*) FROM cash.cash_transactions WHERE related_payment_id = @p AND type = 'Refund'", paymentId));
    }

    [Fact]
    public async Task ACashRefundIsPaidWhenTheDrawerStillHoldsTheCash()
    {
        var seeded = await _database.SeedBillAsync();
        var sessionId = await OpenSessionAsync(_cashierId);
        var paymentId = await CashPaymentAsync(seeded.BillId, 100m, sessionId);
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var request = await RequestAsync(client, seeded.BillId, paymentId, "Yanlış tutar alındı");

        var approved = await DecideAsync(client, request.RequestId, "approve", _managerCookie);

        Assert.Equal("Completed", approved.Status);
        Assert.Equal(1L, await Scalar<long>(
            "SELECT count(*) FROM cash.cash_transactions WHERE related_payment_id = @p AND type = 'Refund' AND direction = 'Out'",
            paymentId));
    }

    private async Task CashOutAsync(Guid sessionId, decimal amount)
    {
        await using var command = _source.CreateCommand(
            """
            INSERT INTO cash.cash_transactions
                (cash_transaction_id, cash_session_id, type, direction, amount, notes, occurred_at)
            VALUES (gen_random_uuid(), @s, 'CashOut', 'Out', @a, 'Kasa çıkışı', now());
            """);
        command.Parameters.AddWithValue("s", sessionId);
        command.Parameters.AddWithValue("a", amount);
        await command.ExecuteNonQueryAsync();
    }
}
