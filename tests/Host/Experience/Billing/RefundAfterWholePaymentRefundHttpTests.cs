using System.Net;
using ALKAROS.Billing.BillFoundation;
using ALKAROS.Orders.OrderAggregate;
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

    [Fact]
    public async Task ASplitBillRefundedItemByItemAndByCardNeverPaysBackMoreThanWasPaid()
    {
        var seeded = await SeedSoupAndBurgerBillAsync();
        var cash = await CashPaymentAsync(seeded.BillId, 112.50m);
        var card = await CardPaymentAsync(seeded.BillId, 112.50m);
        await OpenSessionAsync(_cashierId);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var soup = await RequestItemsAsync(client, seeded.BillId, cash, [new RefundItemInputV1(seeded.FirstItemId, 1m, false)]);
        Assert.Equal(60m, soup.Amount);
        Assert.Equal("Completed", (await DecideAsync(client, soup.RequestId, "approve", _managerCookie)).Status);

        var wholeCard = await RequestAsync(client, seeded.BillId, card, "Kalanı iade");
        Assert.Equal(112.50m, wholeCard.Amount);
        Assert.Equal("AwaitingManualRefund", (await DecideAsync(client, wholeCard.RequestId, "approve", _managerCookie)).Status);
        using var slip = await client.SendAsync(
            Post($"refund-requests/{wholeCard.RequestId:D}/complete", _cashierCookie, new RefundCompleteInputV1("POS-1207", null)));
        Assert.Equal(HttpStatusCode.OK, slip.StatusCode);

        // The card holds nothing left, so an item refund against it is refused.
        using var onCard = await SendItemsAsync(client, seeded.BillId, card, [new RefundItemInputV1(seeded.SecondItemId, 1m, false)]);
        Assert.Equal(HttpStatusCode.Conflict, onCard.StatusCode);
        Assert.Equal("PAYMENT_NOT_REFUNDABLE", await ErrorCode(onCard));

        // The cash payment holds 112,50 - 60 = 52,50, so the burger is refunded only up to that.
        var burger = await RequestItemsAsync(client, seeded.BillId, cash, [new RefundItemInputV1(seeded.SecondItemId, 1m, false)]);
        Assert.Equal(52.50m, burger.Amount);
        var closed = await DecideAsync(client, burger.RequestId, "approve", _managerCookie);

        Assert.Equal("Completed", closed.Status);
        Assert.True(closed.BillCancelled);
        Assert.Equal(112.50m, await Scalar<decimal>("SELECT COALESCE(SUM(amount), 0) FROM payments.payment_reversals WHERE payment_id = @p", cash));
        Assert.Equal(112.50m, await Scalar<decimal>("SELECT COALESCE(SUM(amount), 0) FROM payments.payment_reversals WHERE payment_id = @p", card));
        Assert.Equal(112.50m, await Scalar<decimal>(
            "SELECT COALESCE(SUM(amount), 0) FROM cash.cash_transactions WHERE related_payment_id = @p AND direction = 'Out'", cash));
    }

    [Fact]
    public async Task AFullyRefundedCashPaymentRefusesAnyFurtherItemRefund()
    {
        var seeded = await SeedSoupAndBurgerBillAsync();
        var cash = await CashPaymentAsync(seeded.BillId, 112.50m);
        await CardPaymentAsync(seeded.BillId, 112.50m);
        await OpenSessionAsync(_cashierId);
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var wholeCash = await RequestAsync(client, seeded.BillId, cash, "Nakit iade");
        await DecideAsync(client, wholeCash.RequestId, "approve", _managerCookie);

        using var again = await SendItemsAsync(client, seeded.BillId, cash, [new RefundItemInputV1(seeded.SecondItemId, 1m, false)]);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("PAYMENT_NOT_REFUNDABLE", await ErrorCode(again));
        Assert.Equal(112.50m, await Scalar<decimal>("SELECT COALESCE(SUM(amount), 0) FROM payments.payment_reversals WHERE payment_id = @p", cash));
        Assert.Equal(1L, await Scalar<long>("SELECT count(*) FROM payments.refund_requests WHERE bill_id = @p", seeded.BillId));
    }

    [Fact]
    public async Task AnItemRefundAboveWhatTheCashPaymentStillHoldsIsRefusedWithoutARequest()
    {
        var seeded = await SeedSoupAndBurgerBillAsync();
        var cash = await CashPaymentAsync(seeded.BillId, 112.50m);
        await CardPaymentAsync(seeded.BillId, 112.50m);
        await OpenSessionAsync(_cashierId);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var tooMuch = await SendItemsAsync(client, seeded.BillId, cash, [new RefundItemInputV1(seeded.SecondItemId, 1m, false)]);

        Assert.Equal(HttpStatusCode.Conflict, tooMuch.StatusCode);
        Assert.Equal("REFUND_AMOUNT_EXCEEDS_PAYMENT", await ErrorCode(tooMuch));
        Assert.Equal(0L, await Scalar<long>("SELECT count(*) FROM payments.refund_requests WHERE bill_id = @p", seeded.BillId));
    }

    [Fact]
    public async Task ASecondWholeCardRefundIsRefusedWhileTheFirstAwaitsItsSlip()
    {
        var seeded = await SeedSoupAndBurgerBillAsync();
        await CashPaymentAsync(seeded.BillId, 112.50m);
        var card = await CardPaymentAsync(seeded.BillId, 112.50m);
        await OpenSessionAsync(_cashierId);
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var first = await RequestAsync(client, seeded.BillId, card, "Kalanı iade");
        Assert.Equal("AwaitingManualRefund", (await DecideAsync(client, first.RequestId, "approve", _managerCookie)).Status);

        using var second = await client.SendAsync(
            Post($"bills/{seeded.BillId:D}/refund-requests", _cashierCookie, new RefundRequestInputV1(card, "Kalanı iade")));

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("REFUND_ALREADY_REQUESTED", await ErrorCode(second));
        Assert.Equal(1L, await Scalar<long>("SELECT count(*) FROM payments.refund_requests WHERE bill_id = @p", seeded.BillId));
        Assert.Equal(112.50m, await Scalar<decimal>("SELECT COALESCE(SUM(amount), 0) FROM payments.refund_requests WHERE payment_id = @p", card));
    }

    [Fact]
    public async Task ASecondWholeCardRefundIsRefusedOnceTheFirstHasBeenCompletedWithASlip()
    {
        var seeded = await SeedSoupAndBurgerBillAsync();
        await CashPaymentAsync(seeded.BillId, 112.50m);
        var card = await CardPaymentAsync(seeded.BillId, 112.50m);
        await OpenSessionAsync(_cashierId);
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var first = await RequestAsync(client, seeded.BillId, card, "Kalanı iade");
        await DecideAsync(client, first.RequestId, "approve", _managerCookie);
        using var slip = await client.SendAsync(
            Post($"refund-requests/{first.RequestId:D}/complete", _cashierCookie, new RefundCompleteInputV1("POS-1210", null)));
        Assert.Equal(HttpStatusCode.OK, slip.StatusCode);

        using var second = await client.SendAsync(
            Post($"bills/{seeded.BillId:D}/refund-requests", _cashierCookie, new RefundRequestInputV1(card, "Kalanı iade")));

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("PAYMENT_NOT_REFUNDABLE", await ErrorCode(second));
        Assert.Equal(112.50m, await Scalar<decimal>("SELECT COALESCE(SUM(amount), 0) FROM payments.payment_reversals WHERE payment_id = @p", card));
    }

    [Fact]
    public async Task RoundedItemSharesOfASplitBillNeverRefundMoreThanThePaymentsHold()
    {
        var (billId, items) = await SeedBillWithItemsAsync(("Ürün A", 33.33m), ("Ürün B", 33.33m), ("Ürün C", 33.34m));
        var cash = await CashPaymentAsync(billId, 66.66m);
        var card = await CardPaymentAsync(billId, 33.34m);
        await OpenSessionAsync(_cashierId);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var a = await RequestItemsAsync(client, billId, cash, [new RefundItemInputV1(items[0], 1m, false)]);
        Assert.Equal(33.33m, a.Amount);
        Assert.Equal("Completed", (await DecideAsync(client, a.RequestId, "approve", _managerCookie)).Status);

        var c = await RequestItemsAsync(client, billId, cash, [new RefundItemInputV1(items[2], 1m, false)]);
        Assert.Equal(33.33m, c.Amount);
        Assert.Equal("Completed", (await DecideAsync(client, c.RequestId, "approve", _managerCookie)).Status);

        var b = await RequestItemsAsync(client, billId, card, [new RefundItemInputV1(items[1], 1m, false)]);
        // The kuruş C's capped request left unpaid moves to the next item refund, so the card pays 33,34 in full.
        Assert.Equal(33.34m, b.Amount);
        Assert.Equal("AwaitingManualRefund", (await DecideAsync(client, b.RequestId, "approve", _managerCookie)).Status);
        using var slip = await client.SendAsync(
            Post($"refund-requests/{b.RequestId:D}/complete", _cashierCookie, new RefundCompleteInputV1("POS-1210-B", null)));
        Assert.Equal(HttpStatusCode.OK, slip.StatusCode);

        var cashRefunded = await Scalar<decimal>("SELECT COALESCE(SUM(amount), 0) FROM payments.payment_reversals WHERE payment_id = @p", cash);
        var cardRefunded = await Scalar<decimal>("SELECT COALESCE(SUM(amount), 0) FROM payments.payment_reversals WHERE payment_id = @p", card);
        Assert.Equal(66.66m, cashRefunded);
        Assert.Equal(33.34m, cardRefunded);
        Assert.Equal(100m, cashRefunded + cardRefunded);
    }

    /// <summary>A bill with one order line per entry; returns the bill id and its item ids in line order.</summary>
    private async Task<(Guid BillId, Guid[] ItemIds)> SeedBillWithItemsAsync(params (string Name, decimal Price)[] lines)
    {
        var zoneId = Guid.NewGuid();
        var tableId = Guid.NewGuid();
        await Execute("INSERT INTO table_mgmt.zones (zone_id, code, name) VALUES (@p, @code, 'Main Floor')", zoneId, ("code", "ZONE-" + zoneId.ToString("N")));
        await Execute(
            "INSERT INTO table_mgmt.tables (table_id, zone_id, table_number, capacity, current_status) VALUES (@p, @zone, @number, 2, 'Occupied')",
            tableId, ("zone", zoneId), ("number", "T-" + tableId.ToString("N")[..6]));

        var orderId = Guid.NewGuid();
        var orderItems = new List<OrderItem>();
        foreach (var (name, price) in lines)
        {
            var productId = Guid.NewGuid();
            await Execute(
                "INSERT INTO catalog.products (product_id, sku, name, product_type, stock_mode, current_price) VALUES (@p, @sku, @name, 1, 1, @price)",
                productId, ("sku", "SKU-" + productId.ToString("N")[..8]), ("name", name), ("price", price));
            orderItems.Add(new OrderItem(Guid.NewGuid(), orderId, productId, name, 1m, price, 10m, status: OrderItemState.Active));
        }

        var order = new Order(orderId, OrderSource.Cashier, "ORD-" + orderId.ToString("N"), orderItems, tableId, status: OrderState.Submitted);
        await new PostgresOrderRepository(_source).AddAsync(order);
        var bill = Bill.FromOrder(Guid.NewGuid(), "BIL-" + orderId.ToString("N"), order);
        await new PostgresBillRepository(_source).AddAsync(bill);
        return (bill.Id, bill.Items.Select(item => item.Id).ToArray());
    }

    /// <summary>A 225 bill: Çorba 60 and Hamburger 165, one unit each.</summary>
    private async Task<SeededBill> SeedSoupAndBurgerBillAsync()
    {
        var zoneId = Guid.NewGuid();
        var tableId = Guid.NewGuid();
        var seatId = Guid.NewGuid();
        var soupId = Guid.NewGuid();
        var burgerId = Guid.NewGuid();
        await Execute("INSERT INTO table_mgmt.zones (zone_id, code, name) VALUES (@p, @code, 'Main Floor')", zoneId, ("code", "ZONE-" + zoneId.ToString("N")));
        await Execute(
            "INSERT INTO table_mgmt.tables (table_id, zone_id, table_number, capacity, current_status) VALUES (@p, @zone, @number, 2, 'Occupied')",
            tableId, ("zone", zoneId), ("number", "T-" + tableId.ToString("N")[..6]));
        await Execute("INSERT INTO table_mgmt.table_seats (seat_id, table_id, seat_number, label, x, y) VALUES (@p, @table, 1, 'Seat 1', 0, 0)", seatId, ("table", tableId));
        await Execute(
            "INSERT INTO catalog.products (product_id, sku, name, product_type, stock_mode, current_price) VALUES (@p, @sku, 'Çorba', 1, 1, 60)",
            soupId, ("sku", "SKU-" + soupId.ToString("N")[..8]));
        await Execute(
            "INSERT INTO catalog.products (product_id, sku, name, product_type, stock_mode, current_price) VALUES (@p, @sku, 'Hamburger', 1, 1, 165)",
            burgerId, ("sku", "SKU-" + burgerId.ToString("N")[..8]));

        var orderId = Guid.NewGuid();
        var soupItem = new OrderItem(Guid.NewGuid(), orderId, soupId, "Çorba", 1m, 60m, 10m, status: OrderItemState.Active);
        var burgerItem = new OrderItem(Guid.NewGuid(), orderId, burgerId, "Hamburger", 1m, 165m, 10m, status: OrderItemState.Active);
        var order = new Order(orderId, OrderSource.Cashier, "ORD-" + orderId.ToString("N"), [soupItem, burgerItem], tableId, status: OrderState.Submitted);
        await new PostgresOrderRepository(_source).AddAsync(order);
        var bill = Bill.FromOrder(Guid.NewGuid(), "BIL-" + orderId.ToString("N"), order);
        await new PostgresBillRepository(_source).AddAsync(bill);
        return new SeededBill(bill.Id, bill.RowVersion, seatId, bill.Items[0].Id, bill.Items[1].Id);
    }
}
