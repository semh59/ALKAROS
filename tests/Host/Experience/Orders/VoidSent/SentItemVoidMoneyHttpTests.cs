using System.Net;
using System.Net.Http.Json;
using ALKAROS.Billing.BillFoundation;
using ALKAROS.Kitchen.TicketLifecycle;
using ALKAROS.Orders.OrderAggregate;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ALKAROS.Host.Experience.Orders.VoidSent.Tests;

/// <summary>
/// V1-RMD-1283: voiding a sent item must not take the bill below what it already holds or below its fixed discount.
/// The comp path refuses the same way; the void path had no check, so a collected or discounted bill could be left unpayable.
/// </summary>
[Collection("Order void-sent PostgreSQL HTTP")]
public sealed class SentItemVoidMoneyHttpTests : IAsyncLifetime
{
    private readonly OrderManagementVoidSentTestDatabase _database = new();

    public Task InitializeAsync() => _database.InitializeAsync();

    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task AVoidThatWouldLeaveTheBillBelowTheCollectedMoneyIsRefusedAndNothingIsWritten()
    {
        var terminalId = Guid.NewGuid();
        var (userId, cookie) = await _database.SeedCashierSessionAsync(terminalId, "supervisor", "bills.void");
        var (orderId, itemId, _, item) = await _database.SeedActiveOrderWithOneItemAsync(KitchenState.Preparing);
        await _database.SeedOpenBillAsync(orderId, item);
        await CollectAsync(itemId, 150m);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(JsonRequest(VoidSentPath(terminalId, orderId, itemId), cookie, NewRequest()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("COMP_BELOW_COLLECTED", await response.Content.ReadAsStringAsync());
        Assert.Equal(OrderItemState.Active, (await _database.ReloadItemStateAsync(orderId, itemId)).Status);
        Assert.Equal("Sale", await LineTypeAsync(itemId));
    }

    [Fact]
    public async Task AVoidThatWouldLeaveTheBillBelowItsFixedDiscountIsRefusedAndNothingIsWritten()
    {
        var terminalId = Guid.NewGuid();
        var (userId, cookie) = await _database.SeedCashierSessionAsync(terminalId, "supervisor", "bills.void");
        var (orderId, itemId, _, item) = await _database.SeedActiveOrderWithOneItemAsync(KitchenState.Preparing);
        await _database.SeedOpenBillAsync(orderId, item);
        await FixedDiscountAsync(itemId, userId, 1m);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(JsonRequest(VoidSentPath(terminalId, orderId, itemId), cookie, NewRequest()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("DISCOUNT_EXCEEDS_PAYABLE", await response.Content.ReadAsStringAsync());
        Assert.Equal(OrderItemState.Active, (await _database.ReloadItemStateAsync(orderId, itemId)).Status);
        Assert.Equal("Sale", await LineTypeAsync(itemId));
    }

    [Fact]
    public async Task AWaiterWhoseVoidWouldBeRefusedOpensNoGrantRequest()
    {
        var terminalId = Guid.NewGuid();
        var (requesterId, cookie) = await _database.SeedRealWaiterSessionAsync(terminalId);
        var (orderId, itemId, _, item) = await _database.SeedActiveOrderWithOneItemAsync(KitchenState.Preparing, requesterId);
        await _database.SeedOpenBillAsync(orderId, item);
        await CollectAsync(itemId, 150m);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(JsonRequest(VoidSentPath(terminalId, orderId, itemId), cookie, NewRequest()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(0L, await _database.GrantCountForRequesterAsync(requesterId));
    }

    [Fact]
    public async Task AVoidOfAnItemOnAnUnpaidBillWithNoDiscountStillSucceeds()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedCashierSessionAsync(terminalId, "supervisor", "bills.void");
        var (orderId, itemId, _, item) = await _database.SeedActiveOrderWithOneItemAsync(KitchenState.Preparing);
        await _database.SeedOpenBillAsync(orderId, item);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(JsonRequest(VoidSentPath(terminalId, orderId, itemId), cookie, NewRequest()));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Waste", await LineTypeAsync(itemId));
    }

    [Fact]
    public async Task AVoidWhileAPaymentOfTheBillIsStillPendingIsRefusedAndNothingIsWritten()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedCashierSessionAsync(terminalId, "supervisor", "bills.void");
        var (orderId, itemId, _, item) = await _database.SeedActiveOrderWithOneItemAsync(KitchenState.Preparing);
        await _database.SeedOpenBillAsync(orderId, item);
        await using (var insert = _database.DataSource.CreateCommand(
            """
            INSERT INTO payments.payments (payment_id, bill_id, status, requested_amount, initiated_at, created_at, updated_at)
            SELECT gen_random_uuid(), bill_id, 'Pending', 1, now(), now(), now() FROM billing.bill_items WHERE order_item_id = @item;
            """))
        {
            insert.Parameters.AddWithValue("item", itemId);
            await insert.ExecuteNonQueryAsync();
        }
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(JsonRequest(VoidSentPath(terminalId, orderId, itemId), cookie, NewRequest()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("COMP_PAYMENT_IN_FLIGHT", await response.Content.ReadAsStringAsync());
        Assert.Equal(OrderItemState.Active, (await _database.ReloadItemStateAsync(orderId, itemId)).Status);
        Assert.Equal("Sale", await LineTypeAsync(itemId));
    }

    [Fact]
    public async Task AVoidOnAPaidBillIsRefusedWithTheRefundStepInItsMessageAndNothingIsWritten()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedCashierSessionAsync(terminalId, "supervisor", "bills.void");
        var (orderId, itemId, _, item) = await _database.SeedActiveOrderWithOneItemAsync(KitchenState.Preparing);
        await _database.SeedOpenBillAsync(orderId, item, BillState.Paid);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(JsonRequest(VoidSentPath(terminalId, orderId, itemId), cookie, NewRequest()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("BILL_NOT_MODIFIABLE", body);
        Assert.Contains("önce ödemeyi iade edin", body);
        Assert.Equal(OrderItemState.Active, (await _database.ReloadItemStateAsync(orderId, itemId)).Status);
        Assert.Equal("Sale", await LineTypeAsync(itemId));
    }

    private static VoidSentItemRequestV1 NewRequest() => new(Guid.NewGuid().ToString(), 1, "CustomerChange");

    private static string VoidSentPath(Guid terminalId, Guid orderId, Guid itemId)
        => $"/api/v1/terminals/{terminalId:D}/orders/{orderId:D}/items/{itemId:D}/void-sent";

    private static HttpRequestMessage JsonRequest(string path, string cookie, VoidSentItemRequestV1 body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        return request;
    }

    private async Task CollectAsync(Guid orderItemId, decimal collected)
    {
        await using var command = _database.DataSource.CreateCommand(
            """
            WITH bill AS (SELECT bill_id FROM billing.bill_items WHERE order_item_id = @item),
            payment AS (
                INSERT INTO payments.payments (payment_id, bill_id, status, requested_amount, approved_amount, initiated_at, approved_at, created_at, updated_at)
                SELECT @payment, bill_id, 'Approved', @collected, @collected, now(), now(), now(), now() FROM bill RETURNING payment_id, bill_id)
            INSERT INTO payments.payment_allocations (payment_allocation_id, payment_id, bill_id, amount, currency_code, idempotency_key, allocated_at)
            SELECT gen_random_uuid(), payment_id, bill_id, @collected, 'TRY', @key, now() FROM payment;
            """);
        command.Parameters.AddWithValue("item", orderItemId);
        command.Parameters.AddWithValue("payment", Guid.NewGuid());
        command.Parameters.AddWithValue("key", Guid.NewGuid().ToString("N"));
        command.Parameters.AddWithValue("collected", collected);
        await command.ExecuteNonQueryAsync();
    }

    private async Task FixedDiscountAsync(Guid orderItemId, Guid userId, decimal amount)
    {
        await using var command = _database.DataSource.CreateCommand(
            """
            INSERT INTO billing.bill_adjustments (bill_adjustment_id, bill_id, adjustment_type, calculation_type, amount, net_amount, gross_amount, is_deduction, reason, authorized_by, created_at)
            SELECT gen_random_uuid(), bill_id, 'DiscountAmount', 'FixedAmount', @amount, @amount, @amount, true, 'PromotionalOffer', @user, now()
            FROM billing.bill_items WHERE order_item_id = @id;
            """);
        command.Parameters.AddWithValue("id", orderItemId);
        command.Parameters.AddWithValue("user", userId);
        command.Parameters.AddWithValue("amount", amount);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<string> LineTypeAsync(Guid orderItemId)
    {
        await using var command = _database.DataSource.CreateCommand(
            "SELECT line_type FROM billing.bill_items WHERE order_item_id = @id;");
        command.Parameters.AddWithValue("id", orderItemId);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(_database.DataSource);
        builder.Services.AddOrderManagementExperience();
        var app = builder.Build();
        app.MapOrderManagementApi();
        await app.StartAsync();
        return app;
    }

    private static HttpClient CreateClient(WebApplication app)
    {
        var server = app.Services.GetRequiredService<IServer>();
        var address = server.Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new HttpClient { BaseAddress = new Uri(address) };
    }
}
