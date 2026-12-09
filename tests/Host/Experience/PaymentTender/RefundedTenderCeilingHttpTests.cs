using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ALKAROS.Payments.PaymentAggregate;
using Xunit;

namespace ALKAROS.Host.Experience.PaymentTender.Tests;

public sealed partial class PaymentTenderHttpTests
{
    [Fact]
    public async Task ARefundedEftTenderNoLongerHoldsItsShareOfTheCeilingSoTheBillCanBeCollectedToFull()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedCashierSessionAsync(terminalId, "rtc-refund-ceiling");
        var billId = await _database.SeedBillAsync(payable: 300m);
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        await EftTenderAsync(client, terminalId, billId, cookie, 100m, "rtc-first");
        await EftTenderAsync(client, terminalId, billId, cookie, 100m, "rtc-second");
        await AppendReversalAsync(await LastApprovedPaymentIdAsync(billId), 100m);

        Assert.Equal(200m, await RemainingAsync(client, terminalId, billId, cookie));

        var third = await EftTenderAsync(client, terminalId, billId, cookie, 100m, "rtc-third");
        Assert.Equal(HttpStatusCode.OK, third.StatusCode);
        Assert.Equal(100m, await RemainingAsync(client, terminalId, billId, cookie));

        var fourth = await EftTenderAsync(client, terminalId, billId, cookie, 100m, "rtc-fourth");
        Assert.Equal(HttpStatusCode.OK, fourth.StatusCode);
        Assert.Equal(0m, await RemainingAsync(client, terminalId, billId, cookie));
        Assert.True(await _database.BillHasClosedAtAsync(billId));
    }

    [Fact]
    public async Task APartlyRefundedEftTenderStillHoldsItsApprovedAmountInTheCeiling()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedCashierSessionAsync(terminalId, "rtc-partial-ceiling");
        var billId = await _database.SeedBillAsync(payable: 200m);
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        await EftTenderAsync(client, terminalId, billId, cookie, 100m, "rtc-partial-first");
        await EftTenderAsync(client, terminalId, billId, cookie, 100m, "rtc-partial-second");
        await AppendReversalAsync(await LastApprovedPaymentIdAsync(billId), 40m);

        Assert.Equal(0m, await RemainingAsync(client, terminalId, billId, cookie));

        var over = await EftTenderAsync(client, terminalId, billId, cookie, 1m, "rtc-partial-over");
        Assert.Equal(HttpStatusCode.Conflict, over.StatusCode);
    }

    private static async Task<HttpResponseMessage> EftTenderAsync(
        HttpClient client, Guid terminalId, Guid billId, string cookie, decimal amount, string key)
        => await PostAsync(client, TendersPath(terminalId, billId), cookie,
            new { Method = "Eft", Amount = amount, IdempotencyKey = key });

    private static async Task<decimal> RemainingAsync(HttpClient client, Guid terminalId, Guid billId, string cookie)
    {
        var summary = await GetAsync(client, TendersPath(terminalId, billId), cookie);
        var body = await summary.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("remainingAmount").GetDecimal();
    }

    private async Task<Guid> LastApprovedPaymentIdAsync(Guid billId)
    {
        await using var command = _database.DataSource.CreateCommand(
            "SELECT payment_id FROM payments.payments WHERE bill_id = @bill AND status = 'Approved' ORDER BY approved_at DESC LIMIT 1;");
        command.Parameters.AddWithValue("bill", billId);
        return (Guid)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>The same reversal append the refund flow makes; it moves the payment to Refunded or PartiallyRefunded.</summary>
    private async Task AppendReversalAsync(Guid paymentId, decimal amount)
    {
        var dataSource = _database.DataSource;
        // The status history row references identity.users, so the refunding user must be a real one.
        await using var userQuery = dataSource.CreateCommand("SELECT user_id FROM identity.users ORDER BY user_id LIMIT 1;");
        var refundedBy = (Guid)(await userQuery.ExecuteScalarAsync())!;
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var reversals = new PostgresPaymentReversalRepository(dataSource, new PostgresPaymentRepository(dataSource));
        await reversals.AppendAsync(
            paymentId, amount, "rtc-refund", refundedBy, "rtc-refund-" + paymentId.ToString("N"),
            connection, transaction, DateTimeOffset.UtcNow);
        await transaction.CommitAsync();
    }
}
