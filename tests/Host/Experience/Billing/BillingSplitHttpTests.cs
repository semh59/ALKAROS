using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ALKAROS.Audit.EventStore;
using ALKAROS.Billing.BillFoundation;
using ALKAROS.Host.DualScreen;
using ALKAROS.Host.Experience.Billing;
using ALKAROS.Host.Experience.Orders;
using ALKAROS.Identity.Authentication;
using ALKAROS.Identity.DeviceSessions;
using ALKAROS.Orders.OrderAggregate;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ALKAROS.Tables.TableRelease;
using Npgsql;
using Xunit;

namespace ALKAROS.Host.Experience.Billing.Tests;

[Collection("Billing split PostgreSQL HTTP")]
public sealed class BillingSplitHttpTests : IAsyncLifetime
{
    private readonly BillingSplitTestDatabase _database = new();

    public Task InitializeAsync() => _database.InitializeAsync();

    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task EndpointsEnforceSessionPermissionAndAtomicConcurrency()
    {
        var terminalId = Guid.NewGuid();
        var mutableCookie = await _database.SeedSessionAsync(terminalId, canMutate: true);
        var readOnlyCookie = await _database.SeedSessionAsync(terminalId, canMutate: false);
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var path = Path(terminalId, seeded.BillId);

        using (var missing = await client.GetAsync(path))
            Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);

        using (var readableRequest = Request(HttpMethod.Get, path, readOnlyCookie))
        using (var readable = await client.SendAsync(readableRequest))
        {
            Assert.Equal(HttpStatusCode.OK, readable.StatusCode);
            Assert.Empty((await readable.Content.ReadFromJsonAsync<BillSplitDesignDto>())!.AllowedCommands);
        }

        // Owner options come from the server (table seats), not client-fabricated
        // GUIDs (deep-analysis finding F-2).
        using (var ownersRequest = Request(HttpMethod.Get, path + "/owners", readOnlyCookie))
        using (var owners = await client.SendAsync(ownersRequest))
        {
            Assert.Equal(HttpStatusCode.OK, owners.StatusCode);
            var options = await owners.Content.ReadFromJsonAsync<IReadOnlyList<BillSplitOwnerOptionDto>>();
            Assert.Contains(options!, option => option.Kind == "Seat" && option.Id == seeded.SeatId);
        }

        var equalRequest = new SaveEqualSplitRequest(
            seeded.BillRowVersion,
            [],
            [new SplitOwnerRequest("Seat", seeded.SeatId), new SplitOwnerRequest("Person", Guid.NewGuid())]);
        using (var deniedRequest = JsonRequest(HttpMethod.Put, path + "/equal", readOnlyCookie, equalRequest))
        using (var denied = await client.SendAsync(deniedRequest))
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var equal = await PutAsync<BillSplitDesignDto>(client, path + "/equal", mutableCookie, equalRequest);
        Assert.Equal("EqualByPerson", equal.Mode);
        Assert.Equal(equal.PayableAmount, equal.Allocations.Sum(allocation => allocation.Amount));
        Assert.Equal(equal.TaxTotal, equal.Allocations.Sum(allocation => allocation.TaxAmount));
        Assert.Contains(equal.Allocations, allocation => allocation.OwnerId == seeded.SeatId);

        var wrongVersions = Versions(equal);
        wrongVersions[0] = wrongVersions[0] with { RowVersion = wrongVersions[0].RowVersion + 1 };
        using (var staleAllocationRequest = JsonRequest(
            HttpMethod.Put,
            path + "/equal",
            mutableCookie,
            equalRequest with
            {
                ExpectedBillRowVersion = equal.BillRowVersion,
                ExpectedAllocations = wrongVersions,
            }))
        using (var staleAllocation = await client.SendAsync(staleAllocationRequest))
        {
            Assert.Equal(HttpStatusCode.Conflict, staleAllocation.StatusCode);
            var error = await staleAllocation.Content.ReadFromJsonAsync<BillingSplitErrorEnvelope>();
            Assert.Equal("allocation", error!.Error.Conflict!.Resource);
        }

        using (var staleRequest = JsonRequest(HttpMethod.Put, path + "/equal", mutableCookie, equalRequest))
        using (var stale = await client.SendAsync(staleRequest))
        {
            Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
            var error = await stale.Content.ReadFromJsonAsync<BillingSplitErrorEnvelope>();
            Assert.Equal("CONCURRENT_MODIFICATION", error!.Error.Code);
            Assert.NotNull(error.Error.Conflict);
        }
        Assert.Equal(
            equal.Allocations.Select(allocation => allocation.AllocationId).Order(),
            (await _database.AllocationIdsAsync(seeded.BillId)).Order());
    }

    [Fact]
    public async Task AllocationsSavedTogetherComeBackInAStableOrder()
    {
        var seeded = await _database.SeedBillAsync();
        var tie = DateTimeOffset.UtcNow;
        await using var source = NpgsqlDataSource.Create(_database.ConnectionString);
        var repository = new ALKAROS.Billing.SplitDesign.PostgresSplitDesignRepository(source);
        var allocations = Enumerable.Range(1, 6).Select(n => new ALKAROS.Billing.SplitDesign.BillAllocation(
            id: Guid.NewGuid(), billId: seeded.BillId, ownerType: ALKAROS.Billing.SplitDesign.AllocationOwnerType.Person,
            ownerReference: "Kişi " + n, allocatedAmount: 10m, taxAmount: 1m, createdAt: tie)).ToList();
        await repository.SaveSplitDesignAsync(seeded.BillId, allocations);

        var loaded = await repository.GetAllocationsByBillIdAsync(seeded.BillId);

        Assert.Single(loaded.Select(allocation => allocation.CreatedAt).Distinct());
        Assert.Equal(allocations.Select(allocation => allocation.Id).Order(), loaded.Select(allocation => allocation.Id));
    }

    [Fact]
    public async Task ABillAndTheTablePointerToItAreWrittenInOneTransaction()
    {
        var (source, app, orderId, supersededBillId, store) = await SeedCancelledBillOnATableAsync();
        await using var sourceScope = source;
        await using var appScope = app;
        var created = await store.CreateBillFromOrderAsync(orderId, canMutate: true);

        Assert.NotEqual(supersededBillId, created.BillId);
        await using var pointer = source.CreateCommand(
            "SELECT t.current_bill_id FROM table_mgmt.tables t JOIN orders.orders o ON o.table_id = t.table_id WHERE o.order_id = @id;");
        pointer.Parameters.AddWithValue("id", orderId);
        Assert.Equal(created.BillId, await pointer.ExecuteScalarAsync());
    }

    [Fact]
    public async Task AFailedTablePointerWriteLeavesNoBillBehind()
    {
        var (source, app, orderId, _, store) = await SeedCancelledBillOnATableAsync();
        await using var sourceScope = source;
        await using var appScope = app;
        await using (var block = source.CreateCommand(
            """
            CREATE FUNCTION public.rmd732_block() RETURNS trigger AS $$ BEGIN RAISE EXCEPTION 'blocked'; END $$ LANGUAGE plpgsql;
            CREATE TRIGGER rmd732_block BEFORE UPDATE ON table_mgmt.tables FOR EACH ROW EXECUTE FUNCTION public.rmd732_block();
            """))
            await block.ExecuteNonQueryAsync();

        await Assert.ThrowsAsync<PostgresException>(() => store.CreateBillFromOrderAsync(orderId, canMutate: true));

        Assert.Equal(1L, await _database.BillCountForOrderAsync(orderId));
    }

    private async Task<(NpgsqlDataSource Source, WebApplication App, Guid OrderId, Guid SupersededBillId, BillingSplitStore Store)> SeedCancelledBillOnATableAsync()
    {
        var seeded = await _database.SeedBillAsync();
        var orderId = await _database.OrderIdOfBillAsync(seeded.BillId);
        await _database.SetBillStatusAsync(seeded.BillId, "Cancelled");
        var source = NpgsqlDataSource.Create(_database.ConnectionString);
        await using (var supersede = source.CreateCommand(
            "UPDATE billing.bill_items SET superseded_at = now() WHERE bill_id = @id;"))
        {
            supersede.Parameters.AddWithValue("id", seeded.BillId);
            await supersede.ExecuteNonQueryAsync();
        }
        var app = await StartAsyncWithOrders();
        var store = new BillingSplitStore(
            app.Services.GetRequiredService<IBillRepository>(),
            app.Services.GetRequiredService<ALKAROS.Billing.SplitDesign.ISplitDesignRepository>(),
            app.Services.GetRequiredService<IOrderRepository>(),
            source,
            tables: new PostgresTableReleasePort());
        return (source, app, orderId, seeded.BillId, store);
    }

    private static async Task<(string Code, string Message)> ErrorOf(HttpResponseMessage response)
    {
        var envelope = (await response.Content.ReadFromJsonAsync<BillingSplitErrorEnvelope>())!;
        return (envelope.Error.Code, envelope.Error.Message);
    }

    [Fact]
    public async Task ARefusedDiscountRequestAnswersInTurkishInTheCommonEnvelope()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "waiter");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var request = new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer");

        using var pending = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, request);
        await _database.DenyGrantAsync((await pending.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>())!.GrantId!.Value);
        using var denied = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, request);

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var (code, message) = await ErrorOf(denied);
        Assert.Equal("GRANT_DENIED", code);
        Assert.Equal("İndirim isteği reddedildi.", message);
    }

    [Fact]
    public async Task ValidationAndLookupFailuresNameTheirCauseInTurkish()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(
            terminalId, "supervisor", "bills.discount", "bills.split");
        var seeded = await _database.SeedBillAsync();
        var cancelledOrder = await _database.SeedOrderWithoutBillAsync();
        await _database.SetOrderStatusByIdAsync(cancelledOrder, "Cancelled");
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var billsPath = $"/api/v1/terminals/{terminalId:D}/billing/bills";

        using var blankKey = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, new(" ", "Percentage", 10m, "PromotionalOffer"));
        using var badValue = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, new(Guid.NewGuid().ToString(), "Percentage", 500m, "PromotionalOffer"));
        using var badTip = await SendTipAsync(client, terminalId, seeded.BillId, cookie, new(Guid.NewGuid().ToString(), -5m));
        using var cancelled = await client.SendAsync(Request(HttpMethod.Post, $"{billsPath}/from-order/{cancelledOrder:D}", cookie));
        using var missingOrder = await client.SendAsync(Request(HttpMethod.Post, $"{billsPath}/from-order/{Guid.NewGuid():D}", cookie));
        using var missingBill = await SendDiscountAsync(client, terminalId, Guid.NewGuid(), cookie, new(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer"));

        Assert.Equal("IDEMPOTENCY_KEY_INVALID", (await ErrorOf(blankKey)).Code);
        Assert.Equal("DISCOUNT_VALUE_INVALID", (await ErrorOf(badValue)).Code);
        Assert.Equal("TIP_AMOUNT_INVALID", (await ErrorOf(badTip)).Code);
        Assert.Equal(HttpStatusCode.Conflict, cancelled.StatusCode);
        Assert.Equal("UNSUPPORTED_ORDER_STATE", (await ErrorOf(cancelled)).Code);
        Assert.Equal(("NOT_FOUND", "İstenen sipariş bulunamadı."), await ErrorOf(missingOrder));
        Assert.Equal(("NOT_FOUND", "İstenen hesap bulunamadı."), await ErrorOf(missingBill));
        Assert.All(new[] { blankKey, badValue, badTip }, response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
    }

    [Fact]
    public async Task NoBillingEndpointAnswersWithoutASessionOrWithASessionOfAnotherTerminal()
    {
        var terminalId = Guid.NewGuid();
        var (_, otherTerminalCookie) = await _database.SeedSessionWithPermissionsAsync(
            Guid.NewGuid(), "supervisor", "bills.discount", "bills.split", "bills.cancel", "payments.refund.request");
        var seeded = await _database.SeedBillAsync();
        var id = Guid.NewGuid();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var bills = $"/api/v1/terminals/{terminalId:D}/billing/bills";
        var billing = $"/api/v1/terminals/{terminalId:D}/billing";
        var body = new { };
        var table = new (HttpMethod Method, string Path)[]
        {
            (HttpMethod.Post, $"{bills}/from-order/{id:D}"),
            (HttpMethod.Post, $"{bills}/merge"),
            (HttpMethod.Post, $"{bills}/{seeded.BillId:D}/cancel"),
            (HttpMethod.Post, $"{bills}/{seeded.BillId:D}/discount"),
            (HttpMethod.Post, $"{bills}/{seeded.BillId:D}/tip"),
            (HttpMethod.Get, $"{bills}/{seeded.BillId:D}/adjustments"),
            (HttpMethod.Get, $"{bills}/{seeded.BillId:D}/split-design"),
            (HttpMethod.Put, $"{bills}/{seeded.BillId:D}/split-design/equal"),
            (HttpMethod.Post, $"{bills}/{seeded.BillId:D}/refund-requests"),
            (HttpMethod.Get, $"{billing}/refund-requests"),
            (HttpMethod.Post, $"{billing}/refund-requests/{id:D}/approve"),
            (HttpMethod.Post, $"{billing}/refund-requests/{id:D}/reject"),
            (HttpMethod.Post, $"{billing}/refund-requests/{id:D}/complete"),
            (HttpMethod.Get, $"{billing}/refund-allowance"),
            (HttpMethod.Put, $"{billing}/refund-allowance"),
        };

        foreach (var (method, path) in table)
        {
            using var anonymous = new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
            using var anonymousResponse = await client.SendAsync(anonymous);
            using var foreign = Request(method, path, otherTerminalCookie);
            foreign.Content = JsonContent.Create(body);
            using var foreignResponse = await client.SendAsync(foreign);

            Assert.True(anonymousResponse.StatusCode == HttpStatusCode.Unauthorized, $"{method} {path} anonymous: {anonymousResponse.StatusCode}");
            Assert.True(
                foreignResponse.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden,
                $"{method} {path} other terminal: {foreignResponse.StatusCode}");
        }
    }

    [Fact]
    public async Task EveryBillingEndpointCarriesTheTerminalRateLimitOfItsKind()
    {
        await using var app = await StartAsync();
        var endpoints = app.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.Contains("/billing/", StringComparison.Ordinal) == true)
            .ToList();

        Assert.NotEmpty(endpoints);
        foreach (var endpoint in endpoints)
        {
            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods;
            var expected = methods.Contains("GET") ? "terminal-read" : "terminal-write";
            var policy = endpoint.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
            Assert.True(expected == policy, $"{string.Join(',', methods)} {endpoint.RoutePattern.RawText}: expected {expected}, got {policy ?? "none"}");
        }
    }

    [Fact]
    public async Task MalformedJsonBodyReturns400WithoutReachingTheEndpointFilter()
    {
        // An independent audit (2026-09-06) claimed BadHttpRequestException
        // fell through this module's Map() to 500 INTERNAL_ERROR. Verified
        // false: ASP.NET Core's minimal-API JSON body binder catches a parse
        // failure and writes its own empty-bodied 400 before the request
        // delegate (and so this module's IEndpointFilter) ever runs — proven
        // by temporarily reverting the BadHttpRequestException switch arm in
        // BillingSplitApplication.Map() and confirming this test's outcome
        // was unchanged. The switch arm stays for defensive consistency with
        // the same case already present in Catalog/Kitchen/Roles/Authorization,
        // not because this scenario reaches it.
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, canMutate: true);
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var request = Request(HttpMethod.Put, Path(terminalId, seeded.BillId) + "/equal", cookie);
        request.Content = new StringContent("{ not valid json", Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AllModesPersistRejectOverflowSurviveRestartAndClear()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, canMutate: true);
        var seeded = await _database.SeedBillAsync();
        var path = Path(terminalId, seeded.BillId);
        BillSplitDesignDto current;

        await using (var app = await StartAsync())
        using (var client = CreateClient(app))
        {
            current = await PutAsync<BillSplitDesignDto>(
                client,
                path + "/items",
                cookie,
                new SaveItemSplitRequest(
                    seeded.BillRowVersion,
                    [],
                    [
                        new ItemSplitTargetRequest(new SplitOwnerRequest("Seat", seeded.SeatId), seeded.FirstItemId, 1m),
                        new ItemSplitTargetRequest(new SplitOwnerRequest("Person", Guid.NewGuid()), seeded.FirstItemId, 1m),
                        new ItemSplitTargetRequest(new SplitOwnerRequest("Seat", seeded.SeatId), seeded.SecondItemId, 1m),
                    ]));
            Assert.Equal("ByItem", current.Mode);

            var expected = Versions(current);
            using (var overflowRequest = JsonRequest(
                HttpMethod.Put,
                path + "/items",
                cookie,
                new SaveItemSplitRequest(
                    current.BillRowVersion,
                    expected,
                    [
                        new ItemSplitTargetRequest(new SplitOwnerRequest("Seat", seeded.SeatId), seeded.FirstItemId, 2m),
                        new ItemSplitTargetRequest(new SplitOwnerRequest("Person", Guid.NewGuid()), seeded.FirstItemId, 1m),
                    ])))
            using (var overflow = await client.SendAsync(overflowRequest))
                Assert.Equal(HttpStatusCode.BadRequest, overflow.StatusCode);
            Assert.Equal(current.Allocations.Select(allocation => allocation.AllocationId).Order(), (await _database.AllocationIdsAsync(seeded.BillId)).Order());

            current = await PutAsync<BillSplitDesignDto>(
                client,
                path + "/amounts",
                cookie,
                new SaveAmountSplitRequest(
                    current.BillRowVersion,
                    Versions(current),
                    [
                        new AmountSplitTargetRequest(new SplitOwnerRequest("Seat", seeded.SeatId), 100m),
                        new AmountSplitTargetRequest(new SplitOwnerRequest("Person", Guid.NewGuid()), 150m),
                    ]));
            Assert.Equal("ByAmount", current.Mode);

            current = await PutAsync<BillSplitDesignDto>(
                client,
                path + "/custom",
                cookie,
                new SaveCustomSplitRequest(
                    current.BillRowVersion,
                    Versions(current),
                    [
                        new CustomSplitTargetRequest(new SplitOwnerRequest("Seat", seeded.SeatId), 120m, null, null),
                        new CustomSplitTargetRequest(new SplitOwnerRequest("Person", Guid.NewGuid()), 130m, null, null),
                    ]));
            Assert.Equal("Custom", current.Mode);
        }

        await using (var restarted = await StartAsync())
        using (var client = CreateClient(restarted))
        {
            using var getRequest = Request(HttpMethod.Get, path, cookie);
            using var get = await client.SendAsync(getRequest);
            Assert.Equal(HttpStatusCode.OK, get.StatusCode);
            current = (await get.Content.ReadFromJsonAsync<BillSplitDesignDto>())!;
            Assert.Equal("Custom", current.Mode);
            Assert.Equal(2, current.Allocations.Count);

            var cleared = await PostAsync<BillSplitDesignDto>(
                client,
                path + "/clear",
                cookie,
                new ClearSplitDesignRequest(current.BillRowVersion, Versions(current)));
            Assert.Equal("None", cleared.Mode);
            Assert.Empty(cleared.Allocations);

            await _database.SetBillStatusAsync(seeded.BillId, "Paid");
            using var paidRequest = JsonRequest(
                HttpMethod.Put,
                path + "/equal",
                cookie,
                new SaveEqualSplitRequest(
                    cleared.BillRowVersion,
                    [],
                    [new SplitOwnerRequest("Seat", seeded.SeatId), new SplitOwnerRequest("Person", Guid.NewGuid())]));
            using var paid = await client.SendAsync(paidRequest);
            Assert.Equal(HttpStatusCode.Conflict, paid.StatusCode);
            Assert.Equal(
                "UNSUPPORTED_BILL_STATE",
                (await paid.Content.ReadFromJsonAsync<BillingSplitErrorEnvelope>())!.Error.Code);
        }
    }

    [Fact]
    public async Task AnOrderAwaitingWaiterConfirmationGetsNoBill()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, canMutate: true);
        var orderId = await _database.SeedOrderWithoutBillAsync();
        await _database.SetOrderStatusByIdAsync(orderId, "PendingConfirmation");
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(Request(
            HttpMethod.Post, $"/api/v1/terminals/{terminalId:D}/billing/bills/from-order/{orderId:D}", cookie));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("UNSUPPORTED_ORDER_STATE", (await ErrorOf(response)).Code);
        Assert.Equal(0L, await _database.BillCountForOrderAsync(orderId));
    }

    [Fact]
    public async Task ADraftOrderGetsNoBillBecauseNothingOnItWentToTheKitchen()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, canMutate: true);
        var orderId = await _database.SeedOrderWithoutBillAsync();
        await _database.SetOrderStatusByIdAsync(orderId, "Draft");
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(Request(
            HttpMethod.Post, $"/api/v1/terminals/{terminalId:D}/billing/bills/from-order/{orderId:D}", cookie));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("UNSUPPORTED_ORDER_STATE", (await ErrorOf(response)).Code);
        Assert.Equal(0L, await _database.BillCountForOrderAsync(orderId));
    }

    [Fact]
    public async Task ConcurrentBillCreationForTheSameOrderHasOneWinnerAndNoDuplicateBill()
    {
        // Regression test for an independent audit finding (2026-09-05, H1):
        // CreateBillFromOrderAsync used to catch (Exception) around the bill
        // insert, swallowing any failure (not just the expected concurrent
        // unique-violation) and handing back whatever bill already existed
        // as if the caller's own request had succeeded. The catch is now
        // narrowed to the specific bills_bill_number_key race; this proves
        // the narrowed catch still recovers correctly and that exactly one
        // bill row is created when two requests race for the same order.
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, canMutate: true);
        var orderId = await _database.SeedOrderWithoutBillAsync();
        await using var app = await StartAsync();
        using var firstClient = CreateClient(app);
        using var secondClient = CreateClient(app);
        var path = $"/api/v1/terminals/{terminalId:D}/billing/bills/from-order/{orderId:D}";

        var responses = await Task.WhenAll(
            firstClient.SendAsync(Request(HttpMethod.Post, path, cookie)),
            secondClient.SendAsync(Request(HttpMethod.Post, path, cookie)));
        try
        {
            Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
            var bills = await Task.WhenAll(responses.Select(response => response.Content.ReadFromJsonAsync<BillSplitDesignDto>()));
            Assert.Equal(bills[0]!.BillId, bills[1]!.BillId);
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }

        Assert.Equal(1L, await _database.BillCountForOrderAsync(orderId));
    }

    /// <summary>
    /// V1-RMD-103 (B1): `AdjustmentCalculator`/`BillAdjustment`/
    /// `IBillAdjustmentRepository` (V1-BIL-003) were domain-complete and
    /// unit-tested but had zero DI registration, zero callers, and no HTTP
    /// endpoint — a discount could not be entered anywhere, found by an
    /// independent audit (2026-09-05). This is the first real caller,
    /// mirroring V1-BIL-005's bills.comp pattern for the sibling
    /// bills.discount grant-class permission.
    /// </summary>
    [Fact]
    public async Task ARoleThatHoldsBillsDiscountAppliesDirectly()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var request = JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount",
            cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer"));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>();
        Assert.Equal("Applied", body!.Status);
        Assert.NotNull(body.AdjustmentId);
        Assert.NotNull(body.Summary);
        Assert.Equal(
            body.Summary!.OriginalPayableAmount - body.Summary.TotalDiscounts,
            body.Summary.AdjustedPayableAmount);
        Assert.True(body.Summary.TotalDiscounts > 0);

        using var adjustmentsResponse = await client.SendAsync(Request(
            HttpMethod.Get, $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/adjustments", cookie));
        Assert.Equal(HttpStatusCode.OK, adjustmentsResponse.StatusCode);
        using var adjustmentsDoc = JsonDocument.Parse(await adjustmentsResponse.Content.ReadAsStringAsync());
        Assert.Equal(1, adjustmentsDoc.RootElement.GetProperty("adjustments").GetArrayLength());
        Assert.Equal(
            body.Summary.AdjustedPayableAmount,
            adjustmentsDoc.RootElement.GetProperty("summary").GetProperty("adjustedPayableAmount").GetDecimal());
    }

    [Fact]
    public async Task ADiscountThatWouldUndercutWhatWasAlreadyCollectedIsRefused()
    {
        // 225 of a 250 bill already collected; a 50 discount would leave 200 payable.
        var terminalId = Guid.NewGuid();
        var (userId, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount");
        var seeded = await _database.SeedBillAsync();
        await _database.SeedCollectedAsync(seeded.BillId, 225m, userId);
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var path = $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount";

        using var tooMuch = await client.SendAsync(JsonRequest(HttpMethod.Post, path, cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "FixedAmount", 50m, "PromotionalOffer")));
        Assert.Equal(HttpStatusCode.Conflict, tooMuch.StatusCode);
        using (var error = JsonDocument.Parse(await tooMuch.Content.ReadAsStringAsync()))
            Assert.Equal("DISCOUNT_BELOW_COLLECTED", error.RootElement.GetProperty("error").GetProperty("code").GetString());

        using var withinRemaining = await client.SendAsync(JsonRequest(HttpMethod.Post, path, cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "FixedAmount", 20m, "PromotionalOffer")));
        Assert.Equal(HttpStatusCode.OK, withinRemaining.StatusCode);
        var body = await withinRemaining.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>();
        Assert.Equal(230m, body!.Summary!.AdjustedPayableAmount);

        using var adjustments = await client.SendAsync(Request(
            HttpMethod.Get, $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/adjustments", cookie));
        using var adjustmentsDoc = JsonDocument.Parse(await adjustments.Content.ReadAsStringAsync());
        Assert.Equal(1, adjustmentsDoc.RootElement.GetProperty("adjustments").GetArrayLength());
    }

    [Theory]
    [InlineData("bills.comp", "Comp")]
    [InlineData("bills.discount", "FixedAmount")]
    [InlineData("bills.discount", "Percentage")]
    public async Task AnAdjustmentThatWouldUndercutWhatWasCollectedSpendsNoApproval(string permission, string kind)
    {
        // 225 of a 250 bill collected: taking 50 off leaves 200 payable.
        var terminalId = Guid.NewGuid();
        var (userId, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier");
        await _database.SetPolicyForRoleOfAsync(userId, permission, 100m, 5);
        var seeded = await _database.SeedBillAsync();
        await _database.SeedCollectedAsync(seeded.BillId, 225m, userId);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var refused = kind == "Comp"
            ? await SendCompAsync(client, terminalId, seeded.BillId, cookie, Comp(50m))
            : await SendDiscountAsync(client, terminalId, seeded.BillId, cookie,
                new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), kind, kind == "Percentage" ? 20m : 50m, "PromotionalOffer"));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("DISCOUNT_BELOW_COLLECTED", (await ErrorOf(refused)).Code);
        Assert.Equal(0L, await _database.GrantCountAsync());
        Assert.Equal(0L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task AnAdjustmentThatWouldWaitForAManagerButUndercutsWhatWasCollectedOpensNoRequest()
    {
        var terminalId = Guid.NewGuid();
        var (userId, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier");
        var seeded = await _database.SeedBillAsync();
        await _database.SeedCollectedAsync(seeded.BillId, 225m, userId);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var refused = await SendCompAsync(client, terminalId, seeded.BillId, cookie, Comp(50m));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(0L, await _database.GrantCountAsync());
    }

    [Fact]
    public async Task AnAdjustmentThatOnlyTogetherWithAnEarlierOneUndercutsWhatWasCollectedSpendsNoApproval()
    {
        var terminalId = Guid.NewGuid();
        var (userId, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier");
        await _database.SetPolicyForRoleOfAsync(userId, "bills.comp", 100m, 5);
        var seeded = await _database.SeedBillAsync();
        await _database.SeedCollectedAsync(seeded.BillId, 150m, userId);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var first = await SendCompAsync(client, terminalId, seeded.BillId, cookie, Comp(50m));
        using var second = await SendCompAsync(client, terminalId, seeded.BillId, cookie, Comp(60m));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("DISCOUNT_BELOW_COLLECTED", (await ErrorOf(second)).Code);
        Assert.Equal(1L, await _database.GrantCountAsync());
    }

    [Fact]
    public async Task ReplayingAPartlyUsedCompWithTheSameKeyReturnsTheAppliedResult()
    {
        var terminalId = Guid.NewGuid();
        var (userId, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier");
        await _database.SetPolicyForRoleOfAsync(userId, "bills.comp", 150m, 5);
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var key = Guid.NewGuid().ToString();

        using var first = await SendCompAsync(client, terminalId, seeded.BillId, cookie, Comp(140m, key));
        using var replay = await SendCompAsync(client, terminalId, seeded.BillId, cookie, Comp(140m, key));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(110m, (await replay.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>())!.Summary!.AdjustedPayableAmount);
        Assert.Equal(1L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task ASplitDesignOnADiscountedBillUsesTheDiscountedPayable()
    {
        // The design showed the undiscounted 250 while the engine sized splits against
        // the discounted 225 and the repository checked against 250 again, so no split of a discounted bill saved.
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(
            terminalId, "supervisor", "bills.discount", "bills.split");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var path = Path(terminalId, seeded.BillId);

        using (var discount = await client.SendAsync(JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount",
            cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "FixedAmount", 25m, "PromotionalOffer"))))
            Assert.Equal(HttpStatusCode.OK, discount.StatusCode);

        BillSplitDesignDto design;
        using (var get = await client.SendAsync(Request(HttpMethod.Get, path, cookie)))
        {
            Assert.Equal(HttpStatusCode.OK, get.StatusCode);
            design = (await get.Content.ReadFromJsonAsync<BillSplitDesignDto>())!;
        }
        Assert.Equal(225m, design.PayableAmount);

        var saved = await PutAsync<BillSplitDesignDto>(
            client,
            path + "/amounts",
            cookie,
            new SaveAmountSplitRequest(
                design.BillRowVersion,
                [],
                [
                    new AmountSplitTargetRequest(new SplitOwnerRequest("Seat", seeded.SeatId), 100m),
                    new AmountSplitTargetRequest(new SplitOwnerRequest("Person", Guid.NewGuid()), 125m),
                ]));
        Assert.Equal(225m, saved.PayableAmount);
        Assert.Equal(225m, saved.Allocations.Sum(allocation => allocation.Amount));
        Assert.Equal(design.TaxTotal, saved.Allocations.Sum(allocation => allocation.TaxAmount));

        var byItem = await PutAsync<BillSplitDesignDto>(
            client,
            path + "/items",
            cookie,
            new SaveItemSplitRequest(
                saved.BillRowVersion,
                Versions(saved),
                [
                    new ItemSplitTargetRequest(new SplitOwnerRequest("Seat", seeded.SeatId), design.Items[0].BillItemId, design.Items[0].Quantity),
                    new ItemSplitTargetRequest(new SplitOwnerRequest("Person", Guid.NewGuid()), design.Items[1].BillItemId, design.Items[1].Quantity),
                ]));
        Assert.Equal(225m, byItem.Allocations.Sum(allocation => allocation.Amount));
        Assert.Equal(design.TaxTotal, byItem.Allocations.Sum(allocation => allocation.TaxAmount));
    }

    [Fact]
    public async Task ATipAndAnEqualDiscountThatKeepThePayableButLowerTheTaxRefuseAnItemSplitWith409()
    {
        // The tip carries no tax and the discount does, so the payable is unchanged while the adjusted tax is lower.
        // An item split sums the items' own tax, which no longer equals what is owed: refused up front, not as a 400.
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(
            terminalId, "supervisor", "bills.discount", "bills.split");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var path = Path(terminalId, seeded.BillId);
        var billPath = $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}";

        using (var tip = await client.SendAsync(JsonRequest(
            HttpMethod.Post, billPath + "/tip", cookie, new ApplyBillTipRequestV1(Guid.NewGuid().ToString(), 10m))))
            Assert.Equal(HttpStatusCode.OK, tip.StatusCode);
        using (var discount = await client.SendAsync(JsonRequest(
            HttpMethod.Post, billPath + "/discount", cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "FixedAmount", 10m, "PromotionalOffer"))))
            Assert.Equal(HttpStatusCode.OK, discount.StatusCode);

        BillSplitDesignDto design;
        using (var get = await client.SendAsync(Request(HttpMethod.Get, path, cookie)))
            design = (await get.Content.ReadFromJsonAsync<BillSplitDesignDto>())!;
        Assert.Equal(250m, design.PayableAmount);
        Assert.True(design.TaxTotal < design.Items.Sum(item => item.TaxAmount));

        using var items = await client.SendAsync(JsonRequest(
            HttpMethod.Put,
            path + "/items",
            cookie,
            new SaveItemSplitRequest(
                design.BillRowVersion,
                [],
                [
                    new ItemSplitTargetRequest(new SplitOwnerRequest("Seat", seeded.SeatId), seeded.FirstItemId, 1m),
                    new ItemSplitTargetRequest(new SplitOwnerRequest("Person", Guid.NewGuid()), seeded.SecondItemId, 1m),
                ])));
        Assert.Equal(HttpStatusCode.Conflict, items.StatusCode);
        Assert.Equal(
            "ITEM_SPLIT_ON_ADJUSTED_BILL",
            (await items.Content.ReadFromJsonAsync<BillingSplitErrorEnvelope>())!.Error.Code);
        Assert.Empty(await _database.AllocationIdsAsync(seeded.BillId));
    }

    [Fact]
    public async Task ATipAloneRefusesAnItemSplitWith409()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(
            terminalId, "supervisor", "bills.discount", "bills.split");
        var seeded = await _database.SeedBillAsync(taxRate: 0m);
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var path = Path(terminalId, seeded.BillId);
        using (var tip = await client.SendAsync(JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/tip",
            cookie,
            new ApplyBillTipRequestV1(Guid.NewGuid().ToString(), 10m))))
            Assert.Equal(HttpStatusCode.OK, tip.StatusCode);
        BillSplitDesignDto design;
        using (var get = await client.SendAsync(Request(HttpMethod.Get, path, cookie)))
            design = (await get.Content.ReadFromJsonAsync<BillSplitDesignDto>())!;

        using var items = await client.SendAsync(JsonRequest(
            HttpMethod.Put,
            path + "/items",
            cookie,
            new SaveItemSplitRequest(
                design.BillRowVersion,
                [],
                design.Items.Select((item, index) => new ItemSplitTargetRequest(
                    new SplitOwnerRequest("Person", Guid.NewGuid()), item.BillItemId, item.Quantity)).ToList())));

        Assert.Equal(HttpStatusCode.Conflict, items.StatusCode);
        Assert.Equal(
            "ITEM_SPLIT_ON_ADJUSTED_BILL",
            (await items.Content.ReadFromJsonAsync<BillingSplitErrorEnvelope>())!.Error.Code);
        Assert.Empty(await _database.AllocationIdsAsync(seeded.BillId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADiscountedBillPersistsAdjustedTotalsForEqualAndCustomSplits(bool custom)
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(
            terminalId, "supervisor", "bills.discount", "bills.split");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var path = Path(terminalId, seeded.BillId);
        BillSplitDesignDto original;
        using (var get = await client.SendAsync(Request(HttpMethod.Get, path, cookie)))
        {
            Assert.Equal(HttpStatusCode.OK, get.StatusCode);
            original = (await get.Content.ReadFromJsonAsync<BillSplitDesignDto>())!;
        }
        using (var discount = await client.SendAsync(JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount",
            cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "FixedAmount", 25m, "PromotionalOffer"))))
            Assert.Equal(HttpStatusCode.OK, discount.StatusCode);

        BillSplitDesignDto design;
        using (var get = await client.SendAsync(Request(HttpMethod.Get, path, cookie)))
        {
            Assert.Equal(HttpStatusCode.OK, get.StatusCode);
            design = (await get.Content.ReadFromJsonAsync<BillSplitDesignDto>())!;
        }
        Assert.Equal(original.PayableAmount - 25m, design.PayableAmount);
        Assert.Equal(original.TaxTotal - 2.27m, design.TaxTotal);
        var owners = new[] { new SplitOwnerRequest("Seat", seeded.SeatId), new SplitOwnerRequest("Person", Guid.NewGuid()) };
        object request = custom
            ? new SaveCustomSplitRequest(design.BillRowVersion, [],
                [new CustomSplitTargetRequest(owners[0], 100m, null, null),
                 new CustomSplitTargetRequest(owners[1], design.PayableAmount - 100m, null, null)])
            : new SaveEqualSplitRequest(design.BillRowVersion, [], owners);
        var saved = await PutAsync<BillSplitDesignDto>(client, path + (custom ? "/custom" : "/equal"), cookie, request);
        Assert.Equal(custom ? "Custom" : "EqualByPerson", saved.Mode);
        Assert.Equal(design.PayableAmount, saved.PayableAmount);
        Assert.Equal(design.TaxTotal, saved.TaxTotal);
        Assert.Equal(design.PayableAmount, saved.Allocations.Sum(allocation => allocation.Amount));
        Assert.Equal(design.TaxTotal, saved.Allocations.Sum(allocation => allocation.TaxAmount));
        using var reload = await client.SendAsync(Request(HttpMethod.Get, path, cookie));
        Assert.Equal(HttpStatusCode.OK, reload.StatusCode);
        var persisted = (await reload.Content.ReadFromJsonAsync<BillSplitDesignDto>())!;
        Assert.Equal(saved.PayableAmount, persisted.PayableAmount);
        Assert.Equal(saved.TaxTotal, persisted.TaxTotal);
        Assert.Equal(saved.Allocations.OrderBy(allocation => allocation.AllocationId),
            persisted.Allocations.OrderBy(allocation => allocation.AllocationId));
    }

    [Fact]
    public async Task AZeroNetAdjustmentAllowsItemSplitWhenPayableAndTaxAreUnchanged()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(
            terminalId, "supervisor", "bills.discount", "bills.split");
        var seeded = await _database.SeedBillAsync(taxRate: 0m);
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var path = Path(terminalId, seeded.BillId);
        var billPath = $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}";
        using (var tip = await client.SendAsync(JsonRequest(
            HttpMethod.Post, billPath + "/tip", cookie, new ApplyBillTipRequestV1(Guid.NewGuid().ToString(), 10m))))
            Assert.Equal(HttpStatusCode.OK, tip.StatusCode);
        using (var discount = await client.SendAsync(JsonRequest(
            HttpMethod.Post, billPath + "/discount", cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "FixedAmount", 10m, "PromotionalOffer"))))
            Assert.Equal(HttpStatusCode.OK, discount.StatusCode);
        BillSplitDesignDto design;
        using (var get = await client.SendAsync(Request(HttpMethod.Get, path, cookie)))
        {
            Assert.Equal(HttpStatusCode.OK, get.StatusCode);
            design = (await get.Content.ReadFromJsonAsync<BillSplitDesignDto>())!;
        }
        Assert.Equal(design.Items.Sum(item => item.GrossAmount), design.PayableAmount);
        Assert.Equal(0m, design.TaxTotal);
        var owners = new[] { new SplitOwnerRequest("Seat", seeded.SeatId), new SplitOwnerRequest("Person", Guid.NewGuid()) };
        var saved = await PutAsync<BillSplitDesignDto>(client, path + "/items", cookie,
            new SaveItemSplitRequest(design.BillRowVersion, [],
                design.Items.Select((item, index) => new ItemSplitTargetRequest(owners[index], item.BillItemId, item.Quantity)).ToList()));
        Assert.Equal("ByItem", saved.Mode);
        Assert.Equal(design.PayableAmount, saved.Allocations.Sum(allocation => allocation.Amount));
        Assert.Equal(design.TaxTotal, saved.Allocations.Sum(allocation => allocation.TaxAmount));
        Assert.Equal(saved.Allocations.Select(allocation => allocation.AllocationId).Order(),
            (await _database.AllocationIdsAsync(seeded.BillId)).Order());
    }

    /// <summary>
    /// V1-RMD-237: IAuditEventStore existed since V1-OPS-001 with zero real
    /// callers anywhere in the codebase — a discounted bill left no audit
    /// trail at all despite the read-side endpoints
    /// (KitchenOperationsEndpoints' /audit/aggregate, /audit/correlation)
    /// already existing and being correctly permission-gated. This is the
    /// first real write.
    /// </summary>
    [Fact]
    public async Task ApplyingADiscountWritesARealAuditEvent()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var request = JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount",
            cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer"));
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var auditDataSource = NpgsqlDataSource.Create(_database.ConnectionString);
        var auditEvents = new PostgresAuditEventStore(auditDataSource);
        var events = await auditEvents.GetByAggregateAsync("Bill", seeded.BillId);

        var applied = Assert.Single(events);
        Assert.Equal("bill.discount.applied", applied.EventName);
        Assert.Equal("Bill", applied.AggregateType);
        Assert.Equal(seeded.BillId, applied.AggregateId);
        Assert.Equal("User", applied.ActorType);
        Assert.NotNull(applied.ActorId);
        Assert.Equal("PromotionalOffer", applied.Reason);
        Assert.NotNull(applied.BeforeStateJson);
        Assert.NotNull(applied.AfterStateJson);
    }

    [Fact]
    public async Task RetryingADiscountWithTheSameIdempotencyKeyDoesNotDuplicateTheAdjustment()
    {
        // V1-RMD-112 (independent audit, 2026-09-06): unlike /comp and
        // /void-sent (protected "by accident" by their own
        // ExpectedRowVersion), ApplyBillDiscountRequestV1 carries no row
        // version and a fresh Guid.NewGuid() was used for every adjustment
        // id regardless of the caller's own idempotency key — a network
        // retry of an identical request appended a second discount line.
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var body = new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer");

        using var first = await client.SendAsync(JsonRequest(
            HttpMethod.Post, $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount", cookie, body));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstResult = await first.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>();

        using var retry = await client.SendAsync(JsonRequest(
            HttpMethod.Post, $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount", cookie, body));
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var retryResult = await retry.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>();

        Assert.Equal("Applied", retryResult!.Status);
        Assert.Equal(firstResult!.AdjustmentId, retryResult.AdjustmentId);
        Assert.Equal(1L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    /// <summary>V1-WTR-020: bills.split (already held outright by cashier) records a tip directly, no grant escalation.</summary>
    [Fact]
    public async Task ARoleThatHoldsBillsSplitRecordsATipDirectly()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier", "bills.split");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var request = JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/tip",
            cookie,
            new ApplyBillTipRequestV1(Guid.NewGuid().ToString(), 50m));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ApplyBillTipResultV1>();
        Assert.NotEqual(Guid.Empty, body!.AdjustmentId);
        Assert.Equal(50m, body.Summary.TotalTips);
        Assert.Equal(
            body.Summary.OriginalPayableAmount + body.Summary.TotalTips,
            body.Summary.AdjustedPayableAmount);
    }

    [Fact]
    public async Task ADiscountAndATipWhoseAuditRecordCannotBeWrittenAreNotKept()
    {
        var (userId, _) = await _database.SeedSessionWithPermissionsAsync(Guid.NewGuid(), "supervisor", "bills.discount");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        var store = app.Services.GetRequiredService<BillingSplitStore>();
        var failing = new FailingAuditEventStore();

        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ApplyDiscountAsync(
            seeded.BillId, new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer"),
            userId, failing, "corr", cancellationToken: CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.ApplyTipAsync(
            seeded.BillId, new ApplyBillTipRequestV1(Guid.NewGuid().ToString(), 50m), userId, failing, "corr", CancellationToken.None));

        await using var source = NpgsqlDataSource.Create(_database.ConnectionString);
        await using var count = source.CreateCommand("SELECT count(*) FROM billing.bill_adjustments WHERE bill_id = @id;");
        count.Parameters.AddWithValue("id", seeded.BillId);
        Assert.Equal(0L, (long)(await count.ExecuteScalarAsync())!);
    }

    [Fact]
    public async Task ADiscountAndATipEachWriteOneAuditRecordAndARetryWritesNone()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount", "bills.split");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var discountKey = Guid.NewGuid().ToString();
        var tipKey = Guid.NewGuid().ToString();
        var billPath = $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}";

        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var discount = await client.SendAsync(JsonRequest(
                HttpMethod.Post, billPath + "/discount", cookie,
                new ApplyBillDiscountRequestV1(discountKey, "Percentage", 10m, "PromotionalOffer")));
            Assert.Equal(HttpStatusCode.OK, discount.StatusCode);
            using var tip = await client.SendAsync(JsonRequest(
                HttpMethod.Post, billPath + "/tip", cookie, new ApplyBillTipRequestV1(tipKey, 50m)));
            Assert.Equal(HttpStatusCode.OK, tip.StatusCode);
        }

        await using var source = NpgsqlDataSource.Create(_database.ConnectionString);
        await using var rows = source.CreateCommand(
            "SELECT event_name, count(*) FROM audit.audit_events WHERE aggregate_id = @id GROUP BY event_name ORDER BY event_name;");
        rows.Parameters.AddWithValue("id", seeded.BillId);
        await using var reader = await rows.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(("bill.discount.applied", 1L), (reader.GetString(0), reader.GetInt64(1)));
        Assert.True(await reader.ReadAsync());
        Assert.Equal(("bill.tip.applied", 1L), (reader.GetString(0), reader.GetInt64(1)));
        Assert.False(await reader.ReadAsync());
    }

    [Fact]
    public async Task ReplayingADiscountAfterTheBillWasPaidReturnsTheOriginalResultButANewKeyIsRefused()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var path = $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount";
        var body = new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer");

        using var first = await client.SendAsync(JsonRequest(HttpMethod.Post, path, cookie, body));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstResult = await first.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>();
        await _database.SetBillStatusAsync(seeded.BillId, "Paid");

        using var replay = await client.SendAsync(JsonRequest(HttpMethod.Post, path, cookie, body));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(firstResult!.AdjustmentId, (await replay.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>())!.AdjustmentId);

        var fresh = new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer");
        using var refused = await client.SendAsync(JsonRequest(HttpMethod.Post, path, cookie, fresh));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(1L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task ReplayingATipAfterTheBillWasPaidReturnsTheOriginalResultButANewKeyIsRefused()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier", "bills.split");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var path = $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/tip";
        var body = new ApplyBillTipRequestV1(Guid.NewGuid().ToString(), 25m);

        using var first = await client.SendAsync(JsonRequest(HttpMethod.Post, path, cookie, body));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstResult = await first.Content.ReadFromJsonAsync<ApplyBillTipResultV1>();
        await _database.SetBillStatusAsync(seeded.BillId, "Paid");

        using var replay = await client.SendAsync(JsonRequest(HttpMethod.Post, path, cookie, body));
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal(firstResult!.AdjustmentId, (await replay.Content.ReadFromJsonAsync<ApplyBillTipResultV1>())!.AdjustmentId);

        using var refused = await client.SendAsync(JsonRequest(
            HttpMethod.Post, path, cookie, new ApplyBillTipRequestV1(Guid.NewGuid().ToString(), 25m)));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(1L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task RetryingATipWithTheSameIdempotencyKeyDoesNotDuplicateTheAdjustment()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier", "bills.split");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var body = new ApplyBillTipRequestV1(Guid.NewGuid().ToString(), 25m);

        using var first = await client.SendAsync(JsonRequest(
            HttpMethod.Post, $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/tip", cookie, body));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstResult = await first.Content.ReadFromJsonAsync<ApplyBillTipResultV1>();

        using var retry = await client.SendAsync(JsonRequest(
            HttpMethod.Post, $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/tip", cookie, body));
        Assert.Equal(HttpStatusCode.OK, retry.StatusCode);
        var retryResult = await retry.Content.ReadFromJsonAsync<ApplyBillTipResultV1>();

        Assert.Equal(firstResult!.AdjustmentId, retryResult!.AdjustmentId);
        Assert.Equal(1L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task ARoleWithoutBillsSplitIsRejectedFromRecordingATip()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "waiter");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/tip",
            cookie,
            new ApplyBillTipRequestV1(Guid.NewGuid().ToString(), 20m)));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    /// <summary>
    /// V1-WTR-021: end-to-end across both endpoints this session added -
    /// a tip recorded through V1-WTR-020's endpoint shows up in the
    /// waiter's own shift summary the same UTC day, with the single waiter
    /// who served today taking the whole equal-pool share.
    /// </summary>
    [Fact]
    public async Task AVoluntaryTipTodayAppearsInTheServingWaitersShiftSummary()
    {
        var terminalId = Guid.NewGuid();
        var (waiterId, waiterCookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "waiter");
        var seeded = await _database.SeedBillAsync();
        await _database.SetOrderServingUserAsync(seeded.BillId, waiterId);
        var (_, cashierCookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier", "bills.split");
        await using var app = await StartAsyncWithOrders();
        using var client = CreateClient(app);

        using var tipResponse = await client.SendAsync(JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/tip",
            cashierCookie,
            new ApplyBillTipRequestV1(Guid.NewGuid().ToString(), 40m)));
        Assert.Equal(HttpStatusCode.OK, tipResponse.StatusCode);

        using var summaryResponse = await client.SendAsync(
            Request(HttpMethod.Get, $"/api/v1/terminals/{terminalId:D}/orders/my-shift-summary", waiterCookie));

        Assert.Equal(HttpStatusCode.OK, summaryResponse.StatusCode);
        var summary = await summaryResponse.Content.ReadFromJsonAsync<MyShiftSummaryV1>();
        Assert.True(summary!.SalesTotal > 0m);
        Assert.Equal(0m, summary.CompUsed);
        Assert.Equal(40m, summary.TipPoolTotal);
        Assert.Equal(1, summary.WaitersWorkedToday);
        Assert.Equal(40m, summary.TipPoolShare);
    }

    /// <summary>
    /// Found in an independent review (2026-09-11): the "how many waiters
    /// worked today" divisor counted every distinct serving_user_id
    /// regardless of order status, while the sales-total query (same
    /// response) excludes Cancelled orders - a waiter whose only order today
    /// was cancelled diluted every other waiter's tip-pool share despite not
    /// counting as "worked" anywhere else in this same response.
    /// </summary>
    [Fact]
    public async Task AWaiterWhoseOnlyOrderTodayWasCancelledDoesNotDiluteTheTipPool()
    {
        var terminalId = Guid.NewGuid();
        var (activeWaiterId, activeWaiterCookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "waiter");
        var activeBill = await _database.SeedBillAsync();
        await _database.SetOrderServingUserAsync(activeBill.BillId, activeWaiterId);

        var (cancelledWaiterId, _) = await _database.SeedSessionWithPermissionsAsync(Guid.NewGuid(), "waiter");
        var cancelledBill = await _database.SeedBillAsync();
        await _database.SetOrderServingUserAsync(cancelledBill.BillId, cancelledWaiterId);
        await _database.SetOrderStatusAsync(cancelledBill.BillId, "Cancelled");

        var (_, cashierCookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier", "bills.split");
        await using var app = await StartAsyncWithOrders();
        using var client = CreateClient(app);

        using var tipResponse = await client.SendAsync(JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{activeBill.BillId:D}/tip",
            cashierCookie,
            new ApplyBillTipRequestV1(Guid.NewGuid().ToString(), 40m)));
        Assert.Equal(HttpStatusCode.OK, tipResponse.StatusCode);

        using var summaryResponse = await client.SendAsync(
            Request(HttpMethod.Get, $"/api/v1/terminals/{terminalId:D}/orders/my-shift-summary", activeWaiterCookie));
        Assert.Equal(HttpStatusCode.OK, summaryResponse.StatusCode);
        var summary = await summaryResponse.Content.ReadFromJsonAsync<MyShiftSummaryV1>();

        // Only the active waiter counts - the cancelled-order waiter must
        // not appear in the divisor, so the full 40 TRY goes to the one
        // waiter who actually worked today, not split into 20/20.
        Assert.Equal(1, summary!.WaitersWorkedToday);
        Assert.Equal(40m, summary.TipPoolShare);
    }

    [Fact]
    public async Task ARoleWithoutBillsDiscountAndNoPolicyOrDelegationEscalatesToPending()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "waiter");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var request = JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount",
            cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer"));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>();
        Assert.Equal("Pending", body!.Status);
        Assert.NotNull(body.GrantId);
        Assert.Equal(0L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task APercentageDiscountRequestIsRaisedForTheCurrencyItWouldTakeOff()
    {
        // Limits and delegations are in currency: 10 (percent) used to be compared with a limit in lira.
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "waiter");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount",
            cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer")));

        var body = await response.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>();
        var payable = await _database.BillPayableAsync(seeded.BillId);
        var granted = await _database.GrantAmountAsync(body!.GrantId!.Value);
        Assert.True(payable > 100m);
        Assert.Equal(Math.Round(payable * 0.10m, 2, MidpointRounding.AwayFromZero), granted);
    }

    [Fact]
    public async Task AFixedAmountDiscountRequestKeepsItsOwnAmount()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "waiter");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount",
            cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "FixedAmount", 30m, "PromotionalOffer")));

        var body = await response.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>();
        Assert.Equal(30m, await _database.GrantAmountAsync(body!.GrantId!.Value));
    }

    [Fact]
    public async Task ResendingAnApprovedIdempotencyKeyWithATamperedAmountIsRejectedNotApplied()
    {
        // Found by an independent audit (2026-09-07): AuthorizationGrantService.
        // MatchesReplay compared permission/subject/requester only. A manager
        // approves the requested 10% here, but if the client (or an attacker
        // with the same key) resent the identical idempotency key carrying a
        // different Value, the replay lookup matched anyway and the endpoint
        // applied the *new*, never-reviewed amount below — not the 10% a
        // manager actually approved. It must now be refused outright.
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "waiter");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var idempotencyKey = Guid.NewGuid().ToString();
        var path = $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount";

        using var pendingResponse = await client.SendAsync(JsonRequest(
            HttpMethod.Post, path, cookie,
            new ApplyBillDiscountRequestV1(idempotencyKey, "Percentage", 10m, "PromotionalOffer")));
        var pendingBody = await pendingResponse.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>();
        Assert.Equal("Pending", pendingBody!.Status);
        await _database.ApproveGrantAsync(pendingBody.GrantId!.Value);

        using var tamperedResponse = await client.SendAsync(JsonRequest(
            HttpMethod.Post, path, cookie,
            new ApplyBillDiscountRequestV1(idempotencyKey, "Percentage", 95m, "PromotionalOffer")));

        Assert.Equal(HttpStatusCode.Conflict, tamperedResponse.StatusCode);
        var tamperedError = await tamperedResponse.Content.ReadFromJsonAsync<BillingSplitErrorEnvelope>();
        Assert.Equal("IDEMPOTENCY_KEY_REUSED", tamperedError!.Error.Code);
        Assert.Equal(0L, await _database.BillAdjustmentCountAsync(seeded.BillId));

        using var genuineRetry = await client.SendAsync(JsonRequest(
            HttpMethod.Post, path, cookie,
            new ApplyBillDiscountRequestV1(idempotencyKey, "Percentage", 10m, "PromotionalOffer")));

        Assert.Equal(HttpStatusCode.OK, genuineRetry.StatusCode);
        var genuineBody = await genuineRetry.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>();
        Assert.Equal("Applied", genuineBody!.Status);
        Assert.Equal(1L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    private const string ManagerPassword = "Mudur-Sifre-1";

    private async Task<(Guid Id, string Username)> SeedManagerAsync(params string[] permissions)
    {
        var (id, _) = await _database.SeedSessionWithPermissionsAsync(Guid.NewGuid(), "supervisor", permissions);
        await _database.SetPasswordAsync(id, ManagerPassword);
        return (id, "rmd103-api-" + id.ToString("N"));
    }

    private static HttpRequestMessage ApproveInPlace(
        Guid terminalId, Guid billId, Guid grantId, string cookie, string key, string username, string password)
        => JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{billId:D}/approvals/{grantId:D}/approve",
            cookie,
            new ApproveGrantInPlaceRequestV1(key, username, password));

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<BillingSplitErrorEnvelope>())?.Error.Code;

    private static async Task<BillingSplitError?> ReadErrorAsync(HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<BillingSplitErrorEnvelope>())?.Error;

    private async Task<(Guid TerminalId, string Cookie, Guid RequesterId, Guid BillId, string Key, Guid GrantId, string DiscountPath)> PendingDiscountAsync(
        HttpClient client, string role = "waiter", params string[] permissions)
    {
        var terminalId = Guid.NewGuid();
        var (requesterId, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, role, permissions);
        var seeded = await _database.SeedBillAsync();
        var key = Guid.NewGuid().ToString();
        var path = $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount";
        using var pending = await client.SendAsync(JsonRequest(
            HttpMethod.Post, path, cookie, new ApplyBillDiscountRequestV1(key, "Percentage", 10m, "PromotionalOffer")));
        var body = await pending.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>();
        Assert.Equal("Pending", body!.Status);
        return (terminalId, cookie, requesterId, seeded.BillId, key, body.GrantId!.Value, path);
    }

    [Fact]
    public async Task AManagerApprovesAWaitingDiscountAtTheTillAndItIsAppliedUnderTheirName()
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var waiting = await PendingDiscountAsync(client);
        var (managerId, username) = await SeedManagerAsync("bills.discount", "reports.view");

        using var approved = await client.SendAsync(ApproveInPlace(
            waiting.TerminalId, waiting.BillId, waiting.GrantId, waiting.Cookie, waiting.Key, username, ManagerPassword));
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var result = await approved.Content.ReadFromJsonAsync<GrantApprovedInPlaceV1>();
        Assert.Equal(managerId, result!.ApproverUserId);
        Assert.Equal(managerId, await _database.GrantApproverAsync(waiting.GrantId));

        using var applied = await client.SendAsync(JsonRequest(
            HttpMethod.Post, waiting.DiscountPath, waiting.Cookie,
            new ApplyBillDiscountRequestV1(waiting.Key, "Percentage", 10m, "PromotionalOffer")));
        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        Assert.Equal(1L, await _database.BillAdjustmentCountAsync(waiting.BillId));
        Assert.Equal(1L, await _database.AuditCountAsync("authorization.grant.approved", managerId, waiting.GrantId));
    }

    [Fact]
    public async Task AWrongPasswordOrUnknownManagerIsRefusedWithoutDecidingTheRequest()
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var waiting = await PendingDiscountAsync(client);
        var (_, username) = await SeedManagerAsync("bills.discount", "reports.view");

        foreach (var (name, password) in new[] { (username, "yanlis"), ("yok-" + Guid.NewGuid().ToString("N"), ManagerPassword) })
        {
            using var refused = await client.SendAsync(ApproveInPlace(
                waiting.TerminalId, waiting.BillId, waiting.GrantId, waiting.Cookie, waiting.Key, name, password));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal("MANAGER_CREDENTIAL_INVALID", await ErrorCodeAsync(refused));
        }

        Assert.Null(await _database.GrantApproverAsync(waiting.GrantId));
    }

    [Fact]
    public async Task ALockedManagerIsRefusedEvenWithTheCorrectPassword()
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var waiting = await PendingDiscountAsync(client);
        var (managerId, username) = await SeedManagerAsync("bills.discount", "reports.view");
        await _database.LockUserAsync(managerId);

        using var locked = await client.SendAsync(ApproveInPlace(
            waiting.TerminalId, waiting.BillId, waiting.GrantId, waiting.Cookie, waiting.Key, username, ManagerPassword));

        Assert.Equal(HttpStatusCode.Forbidden, locked.StatusCode);
        var error = await ReadErrorAsync(locked);
        Assert.Equal("MANAGER_LOCKED", error?.Code);
        Assert.Equal(
            $"Bu yönetici hesabı geçici olarak kilitlendi; en geç {(int)AuthenticationService.DefaultLockoutDuration.TotalMinutes} dakika sonra açılır. Yönetici kendi ekranından onaylayabilir.",
            error?.Message);
        Assert.Null(await _database.GrantApproverAsync(waiting.GrantId));
    }

    [Fact]
    public async Task ACashierIsStoppedAfterThreeWrongPasswordsBeforeTheManagerAccountLocksAndEveryFailureIsRecorded()
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var waiting = await PendingDiscountAsync(client);
        var (managerId, username) = await SeedManagerAsync("bills.discount", "reports.view");

        for (var attempt = 0; attempt < InPlaceApprovalThrottle.MaxFailures; attempt++)
        {
            using var wrong = await client.SendAsync(ApproveInPlace(
                waiting.TerminalId, waiting.BillId, waiting.GrantId, waiting.Cookie, waiting.Key, username, "yanlis"));
            Assert.Equal("MANAGER_CREDENTIAL_INVALID", await ErrorCodeAsync(wrong));
        }

        using var stopped = await client.SendAsync(ApproveInPlace(
            waiting.TerminalId, waiting.BillId, waiting.GrantId, waiting.Cookie, waiting.Key, username, ManagerPassword));
        Assert.Equal((HttpStatusCode)429, stopped.StatusCode);
        var error = await ReadErrorAsync(stopped);
        Assert.Equal("TOO_MANY_ATTEMPTS", error?.Code);
        Assert.Equal(
            $"Çok fazla hatalı deneme yapıldı. En geç {(int)InPlaceApprovalThrottle.Window.TotalMinutes} dakika sonra tekrar deneyin ya da yönetici kendi ekranından onaylasın.",
            error?.Message);
        Assert.Null(await _database.GrantApproverAsync(waiting.GrantId));
        Assert.Equal(3L, await _database.AuditCountAsync("bill.approval.in_place_failed", waiting.RequesterId, waiting.BillId));
        Assert.All(
            await _database.FailedApprovalUsernamesAsync(waiting.BillId),
            attempted => Assert.Equal(username[..2] + "***", attempted));
        Assert.False(await _database.IsLockedAsync(managerId));
    }

    [Fact]
    public async Task ARefusedApprovalWithACorrectPasswordDoesNotClearTheFailureCount()
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var waiting = await PendingDiscountAsync(client, "cashier", "bills.split", "reports.view");
        await _database.SetPasswordAsync(waiting.RequesterId, ManagerPassword);
        var ownName = "rmd103-api-" + waiting.RequesterId.ToString("N");

        for (var round = 0; round < 2; round++)
        {
            using var wrong = await client.SendAsync(ApproveInPlace(
                waiting.TerminalId, waiting.BillId, waiting.GrantId, waiting.Cookie, waiting.Key, "yok-" + round, "yanlis"));
            Assert.Equal("MANAGER_CREDENTIAL_INVALID", await ErrorCodeAsync(wrong));
            using var own = await client.SendAsync(ApproveInPlace(
                waiting.TerminalId, waiting.BillId, waiting.GrantId, waiting.Cookie, waiting.Key, ownName, ManagerPassword));
            Assert.Equal("SELF_APPROVAL_NOT_ALLOWED", await ErrorCodeAsync(own));
        }

        using var third = await client.SendAsync(ApproveInPlace(
            waiting.TerminalId, waiting.BillId, waiting.GrantId, waiting.Cookie, waiting.Key, "yok-2", "yanlis"));
        Assert.Equal("MANAGER_CREDENTIAL_INVALID", await ErrorCodeAsync(third));
        using var stopped = await client.SendAsync(ApproveInPlace(
            waiting.TerminalId, waiting.BillId, waiting.GrantId, waiting.Cookie, waiting.Key, "yok-3", "yanlis"));
        Assert.Equal("TOO_MANY_ATTEMPTS", await ErrorCodeAsync(stopped));
    }

    [Fact]
    public async Task ASecondCashierCannotKeepGuessingAtTheSameManagerPastThreeFailures()
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var first = await PendingDiscountAsync(client);
        var second = await PendingDiscountAsync(client);
        var (_, username) = await SeedManagerAsync("bills.discount", "reports.view");

        for (var attempt = 0; attempt < InPlaceApprovalThrottle.MaxFailures; attempt++)
        {
            using var wrong = await client.SendAsync(ApproveInPlace(
                first.TerminalId, first.BillId, first.GrantId, first.Cookie, first.Key, username, "yanlis"));
            Assert.Equal("MANAGER_CREDENTIAL_INVALID", await ErrorCodeAsync(wrong));
        }

        using var stopped = await client.SendAsync(ApproveInPlace(
            second.TerminalId, second.BillId, second.GrantId, second.Cookie, second.Key, username, ManagerPassword));
        Assert.Equal("TOO_MANY_ATTEMPTS", await ErrorCodeAsync(stopped));
    }

    [Fact]
    public async Task AFinishedApprovalClearsTheManagersFailureCountForEveryCashier()
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var first = await PendingDiscountAsync(client);
        var second = await PendingDiscountAsync(client);
        var (_, username) = await SeedManagerAsync("bills.discount", "reports.view");

        for (var attempt = 0; attempt < InPlaceApprovalThrottle.MaxFailures - 1; attempt++)
        {
            using var wrong = await client.SendAsync(ApproveInPlace(
                first.TerminalId, first.BillId, first.GrantId, first.Cookie, first.Key, username, "yanlis"));
            Assert.Equal("MANAGER_CREDENTIAL_INVALID", await ErrorCodeAsync(wrong));
        }
        using var approved = await client.SendAsync(ApproveInPlace(
            first.TerminalId, first.BillId, first.GrantId, first.Cookie, first.Key, username, ManagerPassword));
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);

        for (var attempt = 0; attempt < InPlaceApprovalThrottle.MaxFailures - 1; attempt++)
        {
            using var wrong = await client.SendAsync(ApproveInPlace(
                second.TerminalId, second.BillId, second.GrantId, second.Cookie, second.Key, username, "yanlis"));
            Assert.Equal("MANAGER_CREDENTIAL_INVALID", await ErrorCodeAsync(wrong));
        }
    }

    [Theory]
    [InlineData("", "x")]
    [InlineData("u", "")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "x")]
    public async Task AMissingOrOversizedUsernameOrPasswordIsABadRequestAndCostsNoAttempt(string username, string password)
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var waiting = await PendingDiscountAsync(client);

        using var refused = await client.SendAsync(ApproveInPlace(
            waiting.TerminalId, waiting.BillId, waiting.GrantId, waiting.Cookie, waiting.Key, username, password));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(0L, await _database.AuditCountAsync("bill.approval.in_place_failed", waiting.RequesterId, waiting.BillId));
    }

    [Fact]
    public void TheRequestNeverPrintsThePassword()
        => Assert.DoesNotContain("secret-pw", new ApproveGrantInPlaceRequestV1("k", "u", "secret-pw").ToString());

    [Fact]
    public async Task TheRequesterCannotApproveTheirOwnRequestWithTheirOwnPassword()
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var waiting = await PendingDiscountAsync(client, "cashier", "bills.split", "reports.view");
        await _database.SetPasswordAsync(waiting.RequesterId, ManagerPassword);

        using var refused = await client.SendAsync(ApproveInPlace(
            waiting.TerminalId, waiting.BillId, waiting.GrantId, waiting.Cookie, waiting.Key,
            "rmd103-api-" + waiting.RequesterId.ToString("N"), ManagerPassword));

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("SELF_APPROVAL_NOT_ALLOWED", await ErrorCodeAsync(refused));
        Assert.Null(await _database.GrantApproverAsync(waiting.GrantId));
    }

    [Theory]
    [InlineData("bills.discount")]
    [InlineData("reports.view")]
    public async Task AManagerWithoutTheRequestedPermissionOrTheManagerMarkerCannotApprove(string held)
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var waiting = await PendingDiscountAsync(client);
        var (_, username) = await SeedManagerAsync(held);

        using var refused = await client.SendAsync(ApproveInPlace(
            waiting.TerminalId, waiting.BillId, waiting.GrantId, waiting.Cookie, waiting.Key, username, ManagerPassword));

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("APPROVER_LACKS_PERMISSION", await ErrorCodeAsync(refused));
        Assert.Null(await _database.GrantApproverAsync(waiting.GrantId));
    }

    [Fact]
    public async Task OnlyTheRequestOfThisBillByThisCashierWithItsOwnKeyCanBeApprovedHere()
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var waiting = await PendingDiscountAsync(client);
        var other = await PendingDiscountAsync(client);
        var (_, username) = await SeedManagerAsync("bills.discount", "reports.view");

        // A bill of another till is already closed to this terminal; the other two attempts reach the request check.
        var attempts = new[]
        {
            (ApproveInPlace(waiting.TerminalId, other.BillId, waiting.GrantId, waiting.Cookie, waiting.Key, username, ManagerPassword), HttpStatusCode.Forbidden),
            (ApproveInPlace(waiting.TerminalId, waiting.BillId, other.GrantId, waiting.Cookie, other.Key, username, ManagerPassword), HttpStatusCode.NotFound),
            (ApproveInPlace(waiting.TerminalId, waiting.BillId, waiting.GrantId, waiting.Cookie, Guid.NewGuid().ToString(), username, ManagerPassword), HttpStatusCode.NotFound),
        };
        foreach (var (attempt, expected) in attempts)
        {
            using var refused = await client.SendAsync(attempt);
            Assert.Equal(expected, refused.StatusCode);
        }

        // Same till, same cashier, but the request belongs to another bill; and the same bill and till but another cashier's request.
        var secondBill = await _database.SeedBillAsync();
        var secondKey = Guid.NewGuid().ToString();
        using var secondPending = await client.SendAsync(JsonRequest(
            HttpMethod.Post, $"/api/v1/terminals/{waiting.TerminalId:D}/billing/bills/{secondBill.BillId:D}/discount", waiting.Cookie,
            new ApplyBillDiscountRequestV1(secondKey, "Percentage", 10m, "PromotionalOffer")));
        var secondGrant = (await secondPending.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>())!.GrantId!.Value;
        using var otherBill = await client.SendAsync(ApproveInPlace(
            waiting.TerminalId, waiting.BillId, secondGrant, waiting.Cookie, secondKey, username, ManagerPassword));
        Assert.Equal(HttpStatusCode.NotFound, otherBill.StatusCode);

        var (_, colleagueCookie) = await _database.SeedSessionWithPermissionsAsync(waiting.TerminalId, "waiter");
        using var otherCashier = await client.SendAsync(ApproveInPlace(
            waiting.TerminalId, waiting.BillId, waiting.GrantId, colleagueCookie, waiting.Key, username, ManagerPassword));
        Assert.Equal(HttpStatusCode.NotFound, otherCashier.StatusCode);
        Assert.Null(await _database.GrantApproverAsync(secondGrant));

        Assert.Null(await _database.GrantApproverAsync(waiting.GrantId));
        Assert.Null(await _database.GrantApproverAsync(other.GrantId));
    }

    [Fact]
    public async Task ARequestThatWasAlreadyDecidedIsReportedAsDecidedAndNoSessionIsRefused()
    {
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var waiting = await PendingDiscountAsync(client);
        var (_, username) = await SeedManagerAsync("bills.discount", "reports.view");
        await _database.ApproveGrantAsync(waiting.GrantId);

        using var decided = await client.SendAsync(ApproveInPlace(
            waiting.TerminalId, waiting.BillId, waiting.GrantId, waiting.Cookie, waiting.Key, username, ManagerPassword));
        Assert.Equal(HttpStatusCode.Conflict, decided.StatusCode);
        Assert.Equal("ALREADY_RESOLVED", await ErrorCodeAsync(decided));

        using var anonymous = await client.SendAsync(ApproveInPlace(
            waiting.TerminalId, waiting.BillId, waiting.GrantId, "", waiting.Key, username, ManagerPassword));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    private static async Task<HttpResponseMessage> SendCompAsync(
        HttpClient client, Guid terminalId, Guid billId, string cookie, ApplyBillCompRequestV1 body)
        => await client.SendAsync(JsonRequest(
            HttpMethod.Post, $"/api/v1/terminals/{terminalId:D}/billing/bills/{billId:D}/comp", cookie, body));

    private static ApplyBillCompRequestV1 Comp(decimal amount, string? key = null, string reason = "CustomerSatisfaction")
        => new(key ?? Guid.NewGuid().ToString(), amount, reason);

    [Fact]
    public async Task ACashierCompWithinTheConfiguredLimitIsAppliedAtOnceAndAboveItWaitsForAManager()
    {
        var terminalId = Guid.NewGuid();
        var (userId, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier");
        await _database.SetPolicyForRoleOfAsync(userId, "bills.comp", 50m, 5);
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var within = await SendCompAsync(client, terminalId, seeded.BillId, cookie, Comp(50m));
        Assert.Equal(HttpStatusCode.OK, within.StatusCode);
        var applied = await within.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>();
        Assert.Equal("Applied", applied!.Status);
        Assert.Equal(50m, applied.Summary!.TotalDiscounts);

        var key = Guid.NewGuid().ToString();
        using var above = await SendCompAsync(client, terminalId, seeded.BillId, cookie, Comp(50.01m, key));
        Assert.Equal(HttpStatusCode.Accepted, above.StatusCode);
        var pending = await above.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>();
        Assert.Equal("Pending", pending!.Status);
        Assert.Equal(1L, await _database.BillAdjustmentCountAsync(seeded.BillId));

        using var stillWaiting = await SendCompAsync(client, terminalId, seeded.BillId, cookie, Comp(50.01m, key));
        Assert.Equal(HttpStatusCode.Accepted, stillWaiting.StatusCode);

        await _database.ApproveGrantAsync(pending.GrantId!.Value);
        using var afterApproval = await SendCompAsync(client, terminalId, seeded.BillId, cookie, Comp(50.01m, key));
        Assert.Equal(HttpStatusCode.OK, afterApproval.StatusCode);
        Assert.Equal("Applied", (await afterApproval.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>())!.Status);
        Assert.Equal(2L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task ACashierCompIsLimitedByTheNumberOfAutoApprovalsInTheWindow()
    {
        var terminalId = Guid.NewGuid();
        var (userId, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier");
        await _database.SetPolicyForRoleOfAsync(userId, "bills.comp", 50m, 1);
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var first = await SendCompAsync(client, terminalId, seeded.BillId, cookie, Comp(5m));
        using var second = await SendCompAsync(client, terminalId, seeded.BillId, cookie, Comp(5m));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
    }

    [Fact]
    public async Task ACashierCompWithNoPolicyRowWaitsForAManagerAndARefusedOneAnswersInTurkish()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var request = Comp(10m);

        using var pending = await SendCompAsync(client, terminalId, seeded.BillId, cookie, request);
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        await _database.DenyGrantAsync((await pending.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>())!.GrantId!.Value);
        using var denied = await SendCompAsync(client, terminalId, seeded.BillId, cookie, request);

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var (code, message) = await ErrorOf(denied);
        Assert.Equal("GRANT_DENIED", code);
        Assert.Equal("İkram isteği reddedildi.", message);
        Assert.Equal(0L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task ARoleThatHoldsBillsCompAppliesAFullCompDirectlyAndTheBillCloses()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.comp");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await SendCompAsync(client, terminalId, seeded.BillId, cookie, Comp(250m, reason: "VIPGuest"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Paid", await _database.BillStatusAsync(seeded.BillId));
        Assert.Equal(0L, await _database.GrantCountAsync());
        await using var auditDataSource = NpgsqlDataSource.Create(_database.ConnectionString);
        var events = await new PostgresAuditEventStore(auditDataSource).GetByAggregateAsync("Bill", seeded.BillId);
        Assert.Equal("bill.comp.applied", Assert.Single(events).EventName);
    }

    [Fact]
    public async Task CompAndDiscountReasonsDoNotCrossAndAnImpossibleCompSpendsNoApproval()
    {
        var terminalId = Guid.NewGuid();
        var (userId, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier", "bills.discount");
        await _database.SetPolicyForRoleOfAsync(userId, "bills.comp", 50m, 5);
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var discountWithCompReason = await SendDiscountAsync(
            client, terminalId, seeded.BillId, cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "FixedAmount", 5m, "CustomerSatisfaction"));
        using var compWithDiscountReason = await SendCompAsync(
            client, terminalId, seeded.BillId, cookie, Comp(5m, reason: "PromotionalOffer"));
        using var wrongCase = await SendCompAsync(client, terminalId, seeded.BillId, cookie, Comp(5m, reason: "customersatisfaction"));
        using var tooMuch = await SendCompAsync(client, terminalId, seeded.BillId, cookie, Comp(250.01m));
        Assert.Equal(HttpStatusCode.BadRequest, wrongCase.StatusCode);

        Assert.Equal(HttpStatusCode.BadRequest, discountWithCompReason.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, compWithDiscountReason.StatusCode);
        Assert.Equal("İkram gerekçesi geçerli değil.", (await ErrorOf(compWithDiscountReason)).Message);
        Assert.Equal(HttpStatusCode.BadRequest, tooMuch.StatusCode);
        Assert.Equal("DISCOUNT_EXCEEDS_PAYABLE", (await ErrorOf(tooMuch)).Code);
        Assert.Equal(0L, await _database.GrantCountAsync());
        Assert.Equal(0L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    private static async Task<HttpResponseMessage> SendDiscountAsync(
        HttpClient client, Guid terminalId, Guid billId, string cookie, ApplyBillDiscountRequestV1 body)
        => await client.SendAsync(JsonRequest(
            HttpMethod.Post, $"/api/v1/terminals/{terminalId:D}/billing/bills/{billId:D}/discount", cookie, body));

    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    private static HttpRequestMessage UndoRequest(Guid terminalId, Guid billId, Guid adjustmentId, string cookie)
        => Request(HttpMethod.Post, $"/api/v1/terminals/{terminalId:D}/billing/bills/{billId:D}/adjustments/{adjustmentId:D}/undo", cookie);

    private static async Task<AdjustedBillSummaryV1> AdjustedSummaryAsync(HttpClient client, Guid terminalId, Guid billId, string cookie)
    {
        using var response = await client.SendAsync(Request(
            HttpMethod.Get, $"/api/v1/terminals/{terminalId:D}/billing/bills/{billId:D}/adjustments", cookie));
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("summary").Deserialize<AdjustedBillSummaryV1>(WebJson)!;
    }

    [Fact]
    public async Task UndoingADiscountRestoresThePayableAndTheAuditTrailKeepsTheRemovedRecord()
    {
        var terminalId = Guid.NewGuid();
        var (userId, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount", "bills.split");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        using var applied = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie,
            new(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer"));
        var discountId = (await applied.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>())!.AdjustmentId!.Value;
        Assert.Equal(225m, (await AdjustedSummaryAsync(client, terminalId, seeded.BillId, cookie)).AdjustedPayableAmount);

        using var undone = await client.SendAsync(UndoRequest(terminalId, seeded.BillId, discountId, cookie));

        Assert.Equal(HttpStatusCode.OK, undone.StatusCode);
        var result = (await undone.Content.ReadFromJsonAsync<UndoBillAdjustmentResultV1>())!;
        Assert.Equal(discountId, result.AdjustmentId);
        Assert.Equal(250m, result.Summary.AdjustedPayableAmount);
        Assert.Equal(0m, result.Summary.TotalDiscounts);
        Assert.Equal(0L, await _database.BillAdjustmentCountAsync(seeded.BillId));
        await using var source = NpgsqlDataSource.Create(_database.ConnectionString);
        var events = await new PostgresAuditEventStore(source).GetByAggregateAsync("Bill", seeded.BillId);
        var audit = Assert.Single(events, e => e.EventName == "bill.adjustment.undone");
        Assert.Equal(userId, audit.ActorId);
        using var before = JsonDocument.Parse(audit.BeforeStateJson!);
        Assert.Equal(discountId, before.RootElement.GetProperty("adjustmentId").GetGuid());
        Assert.Equal("DiscountPercentage", before.RootElement.GetProperty("adjustmentType").GetString());
        Assert.Equal(25m, before.RootElement.GetProperty("amount").GetDecimal());
        Assert.Equal("PromotionalOffer", before.RootElement.GetProperty("reason").GetString());
        using var after = JsonDocument.Parse(audit.AfterStateJson!);
        Assert.Equal(250m, after.RootElement.GetProperty("payableAmount").GetDecimal());
    }

    [Fact]
    public async Task UndoingATipLowersThePayableAndLeavesTheOtherAdjustmentAlone()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount", "bills.split");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        using var tip = await SendTipAsync(client, terminalId, seeded.BillId, cookie, new(Guid.NewGuid().ToString(), 10m));
        var tipId = (await tip.Content.ReadFromJsonAsync<ApplyBillTipResultV1>())!.AdjustmentId;
        using var discount = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie,
            new(Guid.NewGuid().ToString(), "FixedAmount", 20m, "PromotionalOffer"));
        Assert.Equal(HttpStatusCode.OK, discount.StatusCode);
        Assert.Equal(240m, (await AdjustedSummaryAsync(client, terminalId, seeded.BillId, cookie)).AdjustedPayableAmount);

        using var undone = await client.SendAsync(UndoRequest(terminalId, seeded.BillId, tipId, cookie));

        Assert.Equal(HttpStatusCode.OK, undone.StatusCode);
        var summary = await AdjustedSummaryAsync(client, terminalId, seeded.BillId, cookie);
        Assert.Equal(230m, summary.AdjustedPayableAmount);
        Assert.Equal(0m, summary.TotalTips);
        Assert.Equal(20m, summary.TotalDiscounts);
        Assert.Equal(1L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task UndoAnswersNotFoundForAMissingRepeatedOrForeignAdjustmentAndChangesNothing()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount", "bills.split");
        var seeded = await _database.SeedBillAsync();
        var other = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        using var tip = await SendTipAsync(client, terminalId, other.BillId, cookie, new(Guid.NewGuid().ToString(), 10m));
        var otherTipId = (await tip.Content.ReadFromJsonAsync<ApplyBillTipResultV1>())!.AdjustmentId;

        using var missing = await client.SendAsync(UndoRequest(terminalId, seeded.BillId, Guid.NewGuid(), cookie));
        using var foreign = await client.SendAsync(UndoRequest(terminalId, seeded.BillId, otherTipId, cookie));
        using var first = await client.SendAsync(UndoRequest(terminalId, other.BillId, otherTipId, cookie));
        using var repeat = await client.SendAsync(UndoRequest(terminalId, other.BillId, otherTipId, cookie));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        foreach (var refused in new[] { missing, foreign, repeat })
        {
            Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
            Assert.Equal("NOT_FOUND", (await ErrorOf(refused)).Code);
        }
        Assert.Equal(0L, await _database.BillAdjustmentCountAsync(other.BillId));
    }

    [Fact]
    public async Task AnUndoMovesTheBillVersionSoASplitSavedAgainstTheOlderOneIsRefused()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.split");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        using var tip = await SendTipAsync(client, terminalId, seeded.BillId, cookie, new(Guid.NewGuid().ToString(), 10m));
        var tipId = (await tip.Content.ReadFromJsonAsync<ApplyBillTipResultV1>())!.AdjustmentId;
        async Task<long> VersionAsync()
        {
            using var get = await client.SendAsync(Request(HttpMethod.Get, Path(terminalId, seeded.BillId), cookie));
            return (await get.Content.ReadFromJsonAsync<BillSplitDesignDto>())!.BillRowVersion;
        }
        var before = await VersionAsync();

        using var undone = await client.SendAsync(UndoRequest(terminalId, seeded.BillId, tipId, cookie));

        Assert.Equal(HttpStatusCode.OK, undone.StatusCode);
        Assert.True(await VersionAsync() > before);
    }

    [Fact]
    public async Task TheRepositoryNeverDeletesAnAdjustmentThatBelongsToAnotherBill()
    {
        var (userId, _) = await _database.SeedSessionWithPermissionsAsync(Guid.NewGuid(), "supervisor", "bills.split");
        var seeded = await _database.SeedBillAsync();
        var other = await _database.SeedBillAsync();
        var feeId = await _database.SeedServiceFeeAsync(seeded.BillId, userId);
        await using var source = NpgsqlDataSource.Create(_database.ConnectionString);
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var repository = new ALKAROS.Billing.Adjustments.PostgresBillAdjustmentRepository(source);

        Assert.False(await repository.DeleteAsync(other.BillId, feeId, connection, transaction));
        Assert.True(await repository.DeleteAsync(seeded.BillId, feeId, connection, transaction));
    }

    [Fact]
    public async Task OnlyDiscountsAndTipsCanBeUndone()
    {
        var terminalId = Guid.NewGuid();
        var (userId, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.split");
        var seeded = await _database.SeedBillAsync();
        var feeId = await _database.SeedServiceFeeAsync(seeded.BillId, userId);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var refused = await client.SendAsync(UndoRequest(terminalId, seeded.BillId, feeId, cookie));

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("ADJUSTMENT_NOT_UNDOABLE", (await ErrorOf(refused)).Code);
        Assert.Equal(1L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task UndoIsRefusedOnAPaidBillAndWhenItWouldDropThePayableBelowWhatWasCollected()
    {
        var terminalId = Guid.NewGuid();
        var (userId, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.split");
        var paid = await _database.SeedBillAsync();
        var collected = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        using var paidTip = await SendTipAsync(client, terminalId, paid.BillId, cookie, new(Guid.NewGuid().ToString(), 10m));
        var paidTipId = (await paidTip.Content.ReadFromJsonAsync<ApplyBillTipResultV1>())!.AdjustmentId;
        using var collectedTip = await SendTipAsync(client, terminalId, collected.BillId, cookie, new(Guid.NewGuid().ToString(), 10m));
        var collectedTipId = (await collectedTip.Content.ReadFromJsonAsync<ApplyBillTipResultV1>())!.AdjustmentId;
        await _database.SetBillStatusAsync(paid.BillId, "Paid");
        await _database.SeedCollectedAsync(collected.BillId, 255m, userId);

        using var onPaid = await client.SendAsync(UndoRequest(terminalId, paid.BillId, paidTipId, cookie));
        using var belowCollected = await client.SendAsync(UndoRequest(terminalId, collected.BillId, collectedTipId, cookie));

        Assert.Equal(HttpStatusCode.Conflict, onPaid.StatusCode);
        Assert.Equal("UNSUPPORTED_BILL_STATE", (await ErrorOf(onPaid)).Code);
        Assert.Equal(HttpStatusCode.Conflict, belowCollected.StatusCode);
        Assert.Equal("ADJUSTMENT_UNDO_BELOW_COLLECTED", (await ErrorOf(belowCollected)).Code);
        Assert.Equal(1L, await _database.BillAdjustmentCountAsync(paid.BillId));
        Assert.Equal(1L, await _database.BillAdjustmentCountAsync(collected.BillId));
    }

    [Fact]
    public async Task UndoNeedsASessionAndTheMutationPermission()
    {
        var terminalId = Guid.NewGuid();
        var mutable = await _database.SeedSessionAsync(terminalId, canMutate: true);
        var readOnly = await _database.SeedSessionAsync(terminalId, canMutate: false);
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        using var tip = await SendTipAsync(client, terminalId, seeded.BillId, mutable, new(Guid.NewGuid().ToString(), 10m));
        var tipId = (await tip.Content.ReadFromJsonAsync<ApplyBillTipResultV1>())!.AdjustmentId;

        using var anonymous = new HttpRequestMessage(HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/adjustments/{tipId:D}/undo");
        using var anonymousResponse = await client.SendAsync(anonymous);
        using var forbidden = await client.SendAsync(UndoRequest(terminalId, seeded.BillId, tipId, readOnly));

        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(1L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task AnUndoTellsTheCustomerDisplayAtOnceAndARefusedOneTellsNothing()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier", "bills.split");
        var seeded = await _database.SeedBillAsync();
        var hub = new RecordingHub();
        await using var app = await StartAsync(hub);
        using var client = CreateClient(app);
        using var tip = await SendTipAsync(client, terminalId, seeded.BillId, cookie, new(Guid.NewGuid().ToString(), 10m));
        var tipId = (await tip.Content.ReadFromJsonAsync<ApplyBillTipResultV1>())!.AdjustmentId;
        var pushesBefore = hub.Pushes.Count;

        using var refused = await client.SendAsync(UndoRequest(terminalId, seeded.BillId, Guid.NewGuid(), cookie));
        Assert.Equal(pushesBefore, hub.Pushes.Count);
        using var undone = await client.SendAsync(UndoRequest(terminalId, seeded.BillId, tipId, cookie));

        Assert.Equal(HttpStatusCode.OK, undone.StatusCode);
        Assert.Equal(pushesBefore + 1, hub.Pushes.Count);
        var push = hub.Pushes[^1];
        Assert.Equal(DualScreenApplication.TerminalGroup(terminalId), push.Group);
        Assert.Contains("PaymentChanged", push.Argument);
    }

    private static async Task<HttpResponseMessage> SendTipAsync(
        HttpClient client, Guid terminalId, Guid billId, string cookie, ApplyBillTipRequestV1 body)
        => await client.SendAsync(JsonRequest(
            HttpMethod.Post, $"/api/v1/terminals/{terminalId:D}/billing/bills/{billId:D}/tip", cookie, body));

    [Fact]
    public async Task ADiscountOrTipWithoutAKeyOrAboveTheLimitsIsRefusedAndWritesNothing()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(
            terminalId, "supervisor", "bills.discount", "bills.split");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var longNote = new string('x', BillingSplitStore.MaxNotesLength + 1);

        var refused = new[]
        {
            await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, new(" ", "Percentage", 10m, "PromotionalOffer")),
            await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, new(Guid.NewGuid().ToString(), "Percentage", 101m, "PromotionalOffer")),
            await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, new(Guid.NewGuid().ToString(), "FixedAmount", BillingSplitStore.MaxAdjustmentAmount + 1m, "PromotionalOffer")),
            await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, new(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer", longNote)),
            await SendTipAsync(client, terminalId, seeded.BillId, cookie, new(" ", 5m)),
            await SendTipAsync(client, terminalId, seeded.BillId, cookie, new(Guid.NewGuid().ToString(), BillingSplitStore.MaxAdjustmentAmount + 1m)),
            await SendTipAsync(client, terminalId, seeded.BillId, cookie, new(Guid.NewGuid().ToString(), 5m, longNote)),
        };

        Assert.All(refused, response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
        Assert.Equal(0L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task TheSameKeyWithAnotherBodyOrKindIsAConflictAndTheSameBodyReplays()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(
            terminalId, "supervisor", "bills.discount", "bills.split");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var tipKey = Guid.NewGuid().ToString();
        var discountKey = Guid.NewGuid().ToString();

        using var tip = await SendTipAsync(client, terminalId, seeded.BillId, cookie, new(tipKey, 5m));
        using var tipReplay = await SendTipAsync(client, terminalId, seeded.BillId, cookie, new(tipKey, 5m));
        using var tipOtherAmount = await SendTipAsync(client, terminalId, seeded.BillId, cookie, new(tipKey, 6m));
        using var discountOnTipKey = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, new(tipKey, "Percentage", 10m, "PromotionalOffer"));
        using var discount = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, new(discountKey, "Percentage", 10m, "PromotionalOffer"));
        using var discountReplay = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, new(discountKey, "Percentage", 10m, "PromotionalOffer"));
        using var discountOtherValue = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, new(discountKey, "Percentage", 20m, "PromotionalOffer"));
        using var tipOnDiscountKey = await SendTipAsync(client, terminalId, seeded.BillId, cookie, new(discountKey, 5m));

        Assert.All(new[] { tip, tipReplay, discount, discountReplay }, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        foreach (var conflict in new[] { tipOtherAmount, discountOnTipKey, discountOtherValue, tipOnDiscountKey })
        {
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            Assert.Equal("IDEMPOTENCY_KEY_REUSED", (await conflict.Content.ReadFromJsonAsync<BillingSplitErrorEnvelope>())!.Error.Code);
        }
        Assert.Equal(2L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task ADiscountRequestForAMissingBillOrABadValueOpensNoGrant()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "waiter");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var missingBill = await SendDiscountAsync(client, terminalId, Guid.NewGuid(), cookie, new(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer"));
        using var badValue = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, new(Guid.NewGuid().ToString(), "Percentage", 500m, "PromotionalOffer"));
        await _database.SetBillStatusAsync(seeded.BillId, "Paid");
        using var paidBill = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, new(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer"));

        Assert.Equal(HttpStatusCode.NotFound, missingBill.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badValue.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, paidBill.StatusCode);
        Assert.Equal(0L, await _database.GrantCountAsync());
    }

    [Fact]
    public async Task AGrantApprovedDiscountRecordsWhoApprovedItAndWhichGrant()
    {
        var terminalId = Guid.NewGuid();
        var (requesterId, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "waiter");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var request = new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer");

        using var pending = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, request);
        var grantId = (await pending.Content.ReadFromJsonAsync<ApplyBillDiscountResultV1>())!.GrantId!.Value;
        var approverId = await _database.ApproveGrantAsync(grantId);
        using var applied = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, request);

        Assert.Equal(HttpStatusCode.OK, applied.StatusCode);
        Assert.Equal(approverId, await _database.AdjustmentAuthorizedByAsync(seeded.BillId));
        await using var source = NpgsqlDataSource.Create(_database.ConnectionString);
        var events = await new PostgresAuditEventStore(source).GetByAggregateAsync("Bill", seeded.BillId);
        var audit = Assert.Single(events, e => e.EventName == "bill.discount.applied");
        Assert.Equal(requesterId, audit.ActorId);
        using var state = JsonDocument.Parse(audit.AfterStateJson!);
        Assert.Equal(approverId, state.RootElement.GetProperty("approverUserId").GetGuid());
        Assert.Equal(grantId, state.RootElement.GetProperty("grantId").GetGuid());
    }

    [Fact]
    public async Task ADiscountOrTipRefusesASplitSavedAgainstTheOlderBillVersion()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(
            terminalId, "supervisor", "bills.discount", "bills.split");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var split = new SaveEqualSplitRequest(
            seeded.BillRowVersion, [],
            [new SplitOwnerRequest("Seat", seeded.SeatId), new SplitOwnerRequest("Person", Guid.NewGuid())]);

        using var discount = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie, new(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer"));
        using var staleAfterDiscount = await client.SendAsync(JsonRequest(HttpMethod.Put, Path(terminalId, seeded.BillId) + "/equal", cookie, split));

        Assert.Equal(HttpStatusCode.OK, discount.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, staleAfterDiscount.StatusCode);
        Assert.Equal("CONCURRENT_MODIFICATION", (await staleAfterDiscount.Content.ReadFromJsonAsync<BillingSplitErrorEnvelope>())!.Error.Code);

        var fresh = await _database.SeedBillAsync();
        var freshSplit = split with { ExpectedBillRowVersion = fresh.BillRowVersion };
        using var tip = await SendTipAsync(client, terminalId, fresh.BillId, cookie, new(Guid.NewGuid().ToString(), 5m));
        using var staleAfterTip = await client.SendAsync(JsonRequest(HttpMethod.Put, Path(terminalId, fresh.BillId) + "/equal", cookie, freshSplit));

        Assert.Equal(HttpStatusCode.OK, tip.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, staleAfterTip.StatusCode);
    }

    [Fact]
    public async Task TheBillStateIsReadOnlyAfterTheLockSoAWaitingDiscountOrTipSeesAPaidBill()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(
            terminalId, "supervisor", "bills.discount", "bills.split");
        var discountBill = await _database.SeedBillAsync();
        var tipBill = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        await using var source = NpgsqlDataSource.Create(_database.ConnectionString);

        foreach (var (billId, send) in new (Guid, Func<Task<HttpResponseMessage>>)[]
        {
            (discountBill.BillId, () => SendDiscountAsync(client, terminalId, discountBill.BillId, cookie, new(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer"))),
            (tipBill.BillId, () => SendTipAsync(client, terminalId, tipBill.BillId, cookie, new(Guid.NewGuid().ToString(), 5m))),
        })
        {
            await using var holder = await source.OpenConnectionAsync();
            await using var transaction = await holder.BeginTransactionAsync();
            await using (var hold = new NpgsqlCommand("SELECT 1 FROM billing.bills WHERE bill_id = @id FOR UPDATE;", holder, transaction))
            {
                hold.Parameters.AddWithValue("id", billId);
                await hold.ExecuteScalarAsync();
            }

            var waiting = send();
            await Task.Delay(1500);
            await using (var pay = new NpgsqlCommand("UPDATE billing.bills SET status = 'Paid' WHERE bill_id = @id;", holder, transaction))
            {
                pay.Parameters.AddWithValue("id", billId);
                await pay.ExecuteNonQueryAsync();
            }
            await transaction.CommitAsync();

            using var response = await waiting;
            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal(0L, await _database.BillAdjustmentCountAsync(billId));
        }
    }

    [Fact]
    public async Task AnInvalidDiscountReasonCodeIsRejected()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var request = JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount",
            cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 10m, "NotARealReason"));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task ADiscountExceedingThePayableAmountIsRejectedAndNotPersisted()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var request = JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount",
            cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "FixedAmount", 100000m, "PromotionalOffer"));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task ADiscountOnAPaidBillIsRejected()
    {
        // Regression test for an independent audit finding (2026-09-06):
        // ApplyDiscountAsync never checked bill.Status, so money already
        // collected could be discounted after the fact.
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount");
        var seeded = await _database.SeedBillAsync();
        await _database.SetBillStatusAsync(seeded.BillId, "Paid");
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var request = JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount",
            cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer"));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(("UNSUPPORTED_BILL_STATE", "Bu hesap durumunda indirim ya da bahşiş uygulanamaz."), await ErrorOf(response));
        Assert.Equal(0L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task ADiscountThatLeavesExactlyWhatWasAlreadyCollectedIsAllowed()
    {
        var terminalId = Guid.NewGuid();
        var (userId, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount");
        var seeded = await _database.SeedBillAsync();
        await _database.SeedCollectedAsync(seeded.BillId, 225m, userId);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var exact = await SendDiscountAsync(client, terminalId, seeded.BillId, cookie,
            new(Guid.NewGuid().ToString(), "FixedAmount", 25m, "PromotionalOffer"));

        Assert.Equal(HttpStatusCode.OK, exact.StatusCode);
    }

    [Fact]
    public async Task ATipOnASettledBillIsRefusedAndRecordsNothing()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier", "bills.split");
        var seeded = await _database.SeedBillAsync();
        await _database.SetBillStatusAsync(seeded.BillId, "Paid");
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await SendTipAsync(client, terminalId, seeded.BillId, cookie, new(Guid.NewGuid().ToString(), 10m));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(("UNSUPPORTED_BILL_STATE", "Bu hesap durumunda indirim ya da bahşiş uygulanamaz."), await ErrorOf(response));
        Assert.Equal(0L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task ATipIsRefusedWhenTheDeploymentTurnedTheVoluntaryTipOff()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier", "bills.split");
        var seeded = await _database.SeedBillAsync();
        await _database.TurnOffTheVoluntaryTipAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await SendTipAsync(client, terminalId, seeded.BillId, cookie, new(Guid.NewGuid().ToString(), 10m));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("FEATURE_DISABLED", (await ErrorOf(response)).Code);
        Assert.Equal(0L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task ADiscountThatTakesThePayableToZeroClosesTheBill()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var request = JsonRequest(
            HttpMethod.Post,
            $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount",
            cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 100m, "PromotionalOffer"));
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Paid", await _database.BillStatusAsync(seeded.BillId));
    }

    [Fact]
    public async Task ConcurrentDiscountsOnTheSameBillDoNotExceedThePayableAmount()
    {
        // Regression test for an independent audit finding (2026-09-06): a
        // bare read-validate-write let two concurrent discount requests both
        // read the same (empty) adjustment set and both pass validation,
        // letting total discounts exceed the payable amount. Two requests
        // each individually valid (60% + 60%) but jointly invalid (120%)
        // must yield exactly one success and one rejection.
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount");
        var seeded = await _database.SeedBillAsync();
        await using var app = await StartAsync();
        using var firstClient = CreateClient(app);
        using var secondClient = CreateClient(app);
        var path = $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount";

        var responses = await Task.WhenAll(
            firstClient.SendAsync(JsonRequest(HttpMethod.Post, path, cookie,
                new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 60m, "PromotionalOffer"))),
            secondClient.SendAsync(JsonRequest(HttpMethod.Post, path, cookie,
                new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 60m, "PromotionalOffer"))));
        try
        {
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.OK);
            Assert.Single(responses, response => response.StatusCode == HttpStatusCode.BadRequest);
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }

        Assert.Equal(1L, await _database.BillAdjustmentCountAsync(seeded.BillId));
    }

    [Fact]
    public async Task ATipTellsTheCustomerDisplayAtOnce()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier", "bills.split");
        var seeded = await _database.SeedBillAsync();
        var hub = new RecordingHub();
        await using var app = await StartAsync(hub);
        using var client = CreateClient(app);

        using var response = await client.SendAsync(JsonRequest(
            HttpMethod.Post, $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/tip", cookie,
            new ApplyBillTipRequestV1(Guid.NewGuid().ToString(), 10m)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var push = Assert.Single(hub.Pushes);
        Assert.Equal(DualScreenApplication.TerminalGroup(terminalId), push.Group);
        Assert.Equal(CustomerDisplayHub.SnapshotChanged, push.Method);
        Assert.Contains("PaymentChanged", push.Argument);
    }

    [Fact]
    public async Task ARefusedTipTellsTheCustomerDisplayNothing()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "cashier", "bills.split");
        var seeded = await _database.SeedBillAsync();
        var hub = new RecordingHub();
        await using var app = await StartAsync(hub);
        using var client = CreateClient(app);

        using var response = await client.SendAsync(JsonRequest(
            HttpMethod.Post, $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/tip", cookie,
            new ApplyBillTipRequestV1(Guid.NewGuid().ToString(), 0m)));

        Assert.False(response.IsSuccessStatusCode);
        Assert.Empty(hub.Pushes);
    }

    [Theory]
    [InlineData(10, "PaymentChanged")]
    [InlineData(100, "BillSettled")]
    public async Task ADiscountTellsTheCustomerDisplayAtOnceWhetherOrNotItSettlesTheBill(int percentage, string kind)
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount");
        var seeded = await _database.SeedBillAsync();
        var hub = new RecordingHub();
        await using var app = await StartAsync(hub);
        using var client = CreateClient(app);

        using var response = await client.SendAsync(JsonRequest(
            HttpMethod.Post, $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount", cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", percentage, "PromotionalOffer")));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var push = Assert.Single(hub.Pushes);
        Assert.Equal(DualScreenApplication.TerminalGroup(terminalId), push.Group);
        Assert.Equal(CustomerDisplayHub.SnapshotChanged, push.Method);
        Assert.Contains(kind, push.Argument);
    }

    [Fact]
    public async Task ATipAndADiscountStillSucceedWhenTheCustomerDisplayCannotBeReached()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(
            terminalId, "supervisor", "bills.split", "bills.discount");
        var seeded = await _database.SeedBillAsync();
        var hub = new RecordingHub { Fails = true };
        await using var app = await StartAsync(hub);
        using var client = CreateClient(app);
        var billPath = $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}";

        using var tip = await client.SendAsync(JsonRequest(
            HttpMethod.Post, billPath + "/tip", cookie, new ApplyBillTipRequestV1(Guid.NewGuid().ToString(), 10m)));
        using var discount = await client.SendAsync(JsonRequest(
            HttpMethod.Post, billPath + "/discount", cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 10m, "PromotionalOffer")));

        Assert.Equal(HttpStatusCode.OK, tip.StatusCode);
        Assert.Equal(HttpStatusCode.OK, discount.StatusCode);
        Assert.Equal(2, hub.Pushes.Count);
    }

    [Fact]
    public async Task ARefusedDiscountTellsTheCustomerDisplayNothing()
    {
        var terminalId = Guid.NewGuid();
        var (_, cookie) = await _database.SeedSessionWithPermissionsAsync(terminalId, "supervisor", "bills.discount");
        var seeded = await _database.SeedBillAsync();
        var hub = new RecordingHub();
        await using var app = await StartAsync(hub);
        using var client = CreateClient(app);

        using var response = await client.SendAsync(JsonRequest(
            HttpMethod.Post, $"/api/v1/terminals/{terminalId:D}/billing/bills/{seeded.BillId:D}/discount", cookie,
            new ApplyBillDiscountRequestV1(Guid.NewGuid().ToString(), "Percentage", 150m, "PromotionalOffer")));

        Assert.False(response.IsSuccessStatusCode);
        Assert.Empty(hub.Pushes);
    }

    private sealed class RecordingHub : IHubContext<CustomerDisplayHub>
    {
        public List<(string Group, string Method, string Argument)> Pushes { get; } = [];

        public bool Fails { get; init; }

        public IHubClients Clients => new RecordingClients(Pushes, Fails);

        public IGroupManager Groups => throw new NotSupportedException();
    }

    private sealed class RecordingClients(List<(string Group, string Method, string Argument)> pushes, bool fails) : IHubClients
    {
        public IClientProxy Group(string groupName) => new RecordingProxy(groupName, pushes, fails);

        public IClientProxy All => throw new NotSupportedException();

        public IClientProxy AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();

        public IClientProxy Client(string connectionId) => throw new NotSupportedException();

        public IClientProxy Clients(IReadOnlyList<string> connectionIds) => throw new NotSupportedException();

        public IClientProxy GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();

        public IClientProxy Groups(IReadOnlyList<string> groupNames) => throw new NotSupportedException();

        public IClientProxy User(string userId) => throw new NotSupportedException();

        public IClientProxy Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
    }

    private sealed class RecordingProxy(string group, List<(string Group, string Method, string Argument)> pushes, bool fails) : IClientProxy
    {
        public Task SendCoreAsync(string method, object?[] args, CancellationToken cancellationToken = default)
        {
            pushes.Add((group, method, JsonSerializer.Serialize(args[0])));
            return fails ? throw new InvalidOperationException("The display connection is down.") : Task.CompletedTask;
        }
    }

    private async Task<WebApplication> StartAsync(IHubContext<CustomerDisplayHub>? hub = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(NpgsqlDataSource.Create(_database.ConnectionString));
        builder.Services.AddBillingSplitExperience();
        if (hub is not null)
            builder.Services.AddSingleton(hub);
        var app = builder.Build();
        app.MapBillingSplitApi();
        await app.StartAsync();
        return app;
    }

    /// <summary>
    /// V1-WTR-021: a second, test-local host composition that also maps
    /// OrderManagementApi (my-shift-summary reads across orders, identity
    /// and billing schemas — this project's own full-migration-directory
    /// fixture already has all three, unlike a per-file fixture-list
    /// project, so this is a self-contained addition here rather than a
    /// new test project). Deliberately separate from the shared
    /// <see cref="StartAsync"/> above so this does not touch the other 19
    /// tests that already depend on it.
    /// </summary>
    private async Task<WebApplication> StartAsyncWithOrders()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(NpgsqlDataSource.Create(_database.ConnectionString));
        builder.Services.AddBillingSplitExperience();
        builder.Services.AddOrderManagementExperience();
        var app = builder.Build();
        app.MapBillingSplitApi();
        app.MapOrderManagementApi();
        await app.StartAsync();
        return app;
    }

    private static List<AllocationVersionRequest> Versions(BillSplitDesignDto design)
        => design.Allocations.Select(allocation => new AllocationVersionRequest(allocation.AllocationId, allocation.RowVersion)).ToList();

    private static async Task<T> PutAsync<T>(HttpClient client, string path, string cookie, object body)
    {
        using var request = JsonRequest(HttpMethod.Put, path, cookie, body);
        using var response = await client.SendAsync(request);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task<T> PostAsync<T>(HttpClient client, string path, string cookie, object body)
    {
        using var request = JsonRequest(HttpMethod.Post, path, cookie, body);
        using var response = await client.SendAsync(request);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string cookie)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        return request;
    }

    private static HttpRequestMessage JsonRequest(HttpMethod method, string path, string cookie, object body)
    {
        var request = Request(method, path, cookie);
        request.Content = JsonContent.Create(body);
        return request;
    }

    private static HttpClient CreateClient(WebApplication app)
    {
        var server = app.Services.GetRequiredService<IServer>();
        var address = server.Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return new HttpClient { BaseAddress = new Uri(address) };
    }

    private static string Path(Guid terminalId, Guid billId)
        => $"/api/v1/terminals/{terminalId:D}/billing/bills/{billId:D}/split-design";
}

public sealed class BillingSplitRegistrationTests
{
    [Fact]
    public void RegistrationPublishesVersionedDesignOnlyRoutes()
    {
        using var dataSource = NpgsqlDataSource.Create("Host=localhost;Database=not_opened");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
        builder.Services.AddSingleton(dataSource);
        builder.Services.AddBillingSplitExperience();
        using var app = builder.Build();
        app.MapBillingSplitApi();

        Assert.IsType<PostgresBillRepository>(app.Services.GetRequiredService<IBillRepository>());
        var routes = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Select(endpoint => new
            {
                Route = endpoint.RoutePattern.RawText,
                Methods = endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? [],
            })
            .ToList();
        var prefix = "/api/v1/terminals/{terminalId:guid}/billing/bills/{billId:guid}/split-design";
        AssertRoute(routes, "GET", prefix);
        AssertRoute(routes, "PUT", prefix + "/equal");
        AssertRoute(routes, "PUT", prefix + "/items");
        AssertRoute(routes, "PUT", prefix + "/amounts");
        AssertRoute(routes, "PUT", prefix + "/custom");
        AssertRoute(routes, "POST", prefix + "/clear");
    }

    private static void AssertRoute(IEnumerable<dynamic> routes, string method, string pattern)
    {
        Assert.Contains(routes, route =>
            string.Equals(((string?)route.Route)?.TrimEnd('/'), pattern.TrimEnd('/'), StringComparison.Ordinal)
            && ((IReadOnlyList<string>)route.Methods).Contains(method, StringComparer.Ordinal));
    }
}

[CollectionDefinition("Billing split PostgreSQL HTTP", DisableParallelization = true)]
public sealed class BillingSplitPostgresqlDefinition;

internal sealed record SeededBill(
    Guid BillId,
    long BillRowVersion,
    Guid SeatId,
    Guid FirstItemId,
    Guid SecondItemId);

internal sealed class BillingSplitTestDatabase
{
    private readonly string _databaseName = "alkaros_rmd027_" + Guid.NewGuid().ToString("N")[..8];
    private NpgsqlDataSource? _dataSource;

    public string ConnectionString { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        var maintenanceConnection = new NpgsqlConnectionStringBuilder
        {
            Host = Environment.GetEnvironmentVariable("ALKAROS_TEST_PG_HOST") ?? "localhost",
            Port = int.TryParse(Environment.GetEnvironmentVariable("ALKAROS_TEST_PG_PORT"), out var port) ? port : 5432,
            Username = Environment.GetEnvironmentVariable("ALKAROS_TEST_PG_USER") ?? "postgres",
            Password = Environment.GetEnvironmentVariable("ALKAROS_TEST_PG_PASSWORD"),
            Database = "postgres",
        }.ConnectionString;
        await using (var maintenance = NpgsqlDataSource.Create(maintenanceConnection))
        {
            await ExecuteAsync(maintenance, $"DROP DATABASE IF EXISTS {_databaseName} WITH (FORCE);");
            await ExecuteAsync(maintenance, $"CREATE DATABASE {_databaseName};");
        }

        ConnectionString = new NpgsqlConnectionStringBuilder(maintenanceConnection) { Database = _databaseName }.ConnectionString;
        _dataSource = NpgsqlDataSource.Create(ConnectionString);
        await ApplyMigrationsAsync();
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
        {
            await _dataSource.DisposeAsync();
            _dataSource = null;
        }
        if (string.IsNullOrWhiteSpace(ConnectionString))
            return;
        var maintenanceConnection = new NpgsqlConnectionStringBuilder(ConnectionString) { Database = "postgres" }.ConnectionString;
        await using var maintenance = NpgsqlDataSource.Create(maintenanceConnection);
        await ExecuteAsync(maintenance, $"DROP DATABASE IF EXISTS {_databaseName} WITH (FORCE);");
    }

    public async Task<string> SeedSessionAsync(Guid terminalId, bool canMutate)
    {
        var userId = Guid.NewGuid();
        var suffix = userId.ToString("N");
        var (raw, hash) = DeviceSessionToken.Create();
        await ExecuteAsync(
            DataSource,
            """
            INSERT INTO identity.users (user_id, username, password_hash, display_name, active)
            VALUES (@user_id, @username, 'not-used', 'Billing API Test', true);
            INSERT INTO identity.device_sessions (session_id, user_id, device_id, token_hash, created_at, expires_at)
            VALUES (@session_id, @user_id, @device_id, @token_hash, now(), now() + interval '1 hour');
            """,
            ("user_id", userId),
            ("username", "billing-api-" + suffix),
            ("session_id", Guid.NewGuid()),
            ("device_id", $"cashier:{terminalId:D}"),
            ("token_hash", hash));

        if (canMutate)
        {
            var roleId = Guid.NewGuid();
            await ExecuteAsync(
                DataSource,
                """
                INSERT INTO identity.permissions (permission_id, code, name)
                VALUES (@permission_id, 'bills.split', 'Operational bill splitting') ON CONFLICT (code) DO NOTHING;
                INSERT INTO identity.roles (role_id, code, name) VALUES (@role_id, @role_code, 'Billing API Test Role');
                INSERT INTO identity.role_permissions (role_permission_id, role_id, permission_id)
                SELECT @role_permission_id, @role_id, permission_id FROM identity.permissions WHERE code = 'bills.split';
                INSERT INTO identity.user_roles (user_role_id, user_id, role_id)
                VALUES (@user_role_id, @user_id, @role_id);
                """,
                ("permission_id", Guid.NewGuid()),
                ("role_id", roleId),
                ("role_code", "billing-api-role-" + suffix),
                ("role_permission_id", Guid.NewGuid()),
                ("user_role_id", Guid.NewGuid()),
                ("user_id", userId));
        }

        return $"{DualScreenApplication.CashierCookieName}={raw}";
    }

    /// <summary>Seeds a cashier device session under the given role, with the given permission codes granted outright (mirrors OrderManagementCompTestDatabase's helper for V1-BIL-005).</summary>
    public async Task<(Guid UserId, string Cookie)> SeedSessionWithPermissionsAsync(
        Guid terminalId, string roleCode, params string[] permissionCodes)
    {
        var userId = Guid.NewGuid();
        var suffix = userId.ToString("N");
        var (raw, hash) = DeviceSessionToken.Create();

        await ExecuteAsync(
            DataSource,
            """
            INSERT INTO identity.users (user_id, username, password_hash, display_name, active)
            VALUES (@user_id, @username, 'not-used', 'Billing API Test', true);
            INSERT INTO identity.device_sessions (session_id, user_id, device_id, token_hash, created_at, expires_at)
            VALUES (@session_id, @user_id, @device_id, @token_hash, now(), now() + interval '1 hour');
            """,
            ("user_id", userId),
            ("username", "rmd103-api-" + suffix),
            ("session_id", Guid.NewGuid()),
            ("device_id", $"cashier:{terminalId:D}"),
            ("token_hash", hash));

        var roleId = Guid.NewGuid();
        await ExecuteAsync(
            DataSource,
            "INSERT INTO identity.roles (role_id, code, name) VALUES (@role_id, @role_code, 'Billing API Test Role');",
            ("role_id", roleId),
            ("role_code", roleCode + "-" + suffix));
        await ExecuteAsync(
            DataSource,
            "INSERT INTO identity.user_roles (user_role_id, user_id, role_id) VALUES (@id, @user_id, @role_id);",
            ("id", Guid.NewGuid()),
            ("user_id", userId),
            ("role_id", roleId));

        foreach (var code in permissionCodes)
        {
            await ExecuteAsync(
                DataSource,
                """
                INSERT INTO identity.role_permissions (role_permission_id, role_id, permission_id)
                SELECT @id, @role_id, permission_id FROM identity.permissions WHERE code = @code;
                """,
                ("id", Guid.NewGuid()),
                ("role_id", roleId),
                ("code", code));
        }

        return (userId, $"{DualScreenApplication.CashierCookieName}={raw}");
    }

    /// <summary>V1-RMD-410: records an approved payment allocated to the bill through the real repositories.</summary>
    public async Task SeedCollectedAsync(Guid billId, decimal amount, Guid cashierUserId)
    {
        var bill = await new PostgresBillRepository(DataSource).GetByIdAsync(billId)
            ?? throw new InvalidOperationException("Seeded bill not found.");
        var actor = cashierUserId;
        var payment = new ALKAROS.Payments.PaymentAggregate.Payment(Guid.NewGuid(), billId, amount)
            .Tender(amount, changedBy: actor)
            .Approve(amount, changedBy: actor);
        await new ALKAROS.Payments.PaymentAggregate.PostgresPaymentRepository(DataSource).AddAsync(payment);
        await new ALKAROS.Payments.Allocations.Persistence.PostgresPaymentAllocationRepository(
                DataSource, new ALKAROS.Billing.Adjustments.PostgresBillAdjustmentRepository(DataSource))
            .AllocateAsync(payment, bill, amount, "rmd410-" + Guid.NewGuid().ToString("N"));
    }

    /// <summary>Seeds a payment in the given status. Refunded ones were approved and allocated first; in-flight ones have no allocation.</summary>
    public async Task<Guid> SeedPaymentAsync(Guid billId, string status, decimal amount, Guid actor)
    {
        var payments = new ALKAROS.Payments.PaymentAggregate.PostgresPaymentRepository(DataSource);
        var tendered = new ALKAROS.Payments.PaymentAggregate.Payment(Guid.NewGuid(), billId, amount).Tender(amount, changedBy: actor);
        if (status is "Pending" or "Unknown" or "ReconciliationRequired")
        {
            var inFlight = status switch
            {
                "Pending" => tendered,
                "Unknown" => tendered.MarkUnknown(changedBy: actor),
                _ => tendered.MarkUnknown(changedBy: actor).RequestReconciliation(changedBy: actor),
            };
            await payments.AddAsync(inFlight);
            return inFlight.Id;
        }

        var approved = tendered.Approve(amount, changedBy: actor);
        await payments.AddAsync(approved);
        var bill = await new PostgresBillRepository(DataSource).GetByIdAsync(billId)
            ?? throw new InvalidOperationException("Seeded bill not found.");
        await new ALKAROS.Payments.Allocations.Persistence.PostgresPaymentAllocationRepository(
                DataSource, new ALKAROS.Billing.Adjustments.PostgresBillAdjustmentRepository(DataSource))
            .AllocateAsync(approved, bill, amount, "rmd737-" + Guid.NewGuid().ToString("N"));
        await payments.SaveAsync(approved.ApplyRefund(status == "Refunded" ? amount : amount / 2m, changedBy: actor), approved.RowVersion);
        return approved.Id;
    }

    public Task TurnOffTheVoluntaryTipAsync()
        => ExecuteAsync(
            DataSource,
            """
            INSERT INTO settings.settings (setting_id, setting_key, setting_value, data_type, scope, module_owner)
            VALUES (gen_random_uuid(), 'garson.voluntary_tip_enabled', 'false', 'Boolean', 'Global', 'waiter');
            """);

    public async Task<SeededBill> SeedBillAsync(decimal taxRate = 10m)
    {
        var zoneId = Guid.NewGuid();
        var tableId = Guid.NewGuid();
        var seatId = Guid.NewGuid();
        var firstProductId = Guid.NewGuid();
        var secondProductId = Guid.NewGuid();
        await ExecuteAsync(
            DataSource,
            """
            INSERT INTO table_mgmt.zones (zone_id, code, name) VALUES (@zone_id, @zone_code, 'Main Floor');
            INSERT INTO table_mgmt.tables (table_id, zone_id, table_number, capacity, current_status)
            VALUES (@table_id, @zone_id, @table_number, 2, 'Occupied');
            INSERT INTO table_mgmt.table_seats (seat_id, table_id, seat_number, label, x, y)
            VALUES (@seat_id, @table_id, 1, 'Seat 1', 0, 0);
            INSERT INTO catalog.products (product_id, sku, name, product_type, stock_mode, current_price)
            VALUES (@first_product_id, @first_sku, 'Main course', 1, 1, 100),
                   (@second_product_id, @second_sku, 'Drink', 1, 1, 50);
            """,
            ("zone_id", zoneId),
            ("zone_code", "ZONE-" + zoneId.ToString("N")),
            ("table_id", tableId),
            ("table_number", "T-" + tableId.ToString("N")[..6]),
            ("seat_id", seatId),
            ("first_product_id", firstProductId),
            ("first_sku", "SKU-" + firstProductId.ToString("N")[..8]),
            ("second_product_id", secondProductId),
            ("second_sku", "SKU-" + secondProductId.ToString("N")[..8]));

        var orderId = Guid.NewGuid();
        var firstOrderItem = new OrderItem(Guid.NewGuid(), orderId, firstProductId, "Main course", 2m, 100m, taxRate, status: OrderItemState.Active);
        var secondOrderItem = new OrderItem(Guid.NewGuid(), orderId, secondProductId, "Drink", 1m, 50m, taxRate, status: OrderItemState.Active);
        var order = new Order(
            orderId,
            OrderSource.Cashier,
            "ORD-" + orderId.ToString("N"),
            [firstOrderItem, secondOrderItem],
            tableId,
            status: OrderState.Submitted);
        await new PostgresOrderRepository(DataSource).AddAsync(order);

        var bill = Bill.FromOrder(Guid.NewGuid(), "BIL-" + orderId.ToString("N"), order);
        await new PostgresBillRepository(DataSource).AddAsync(bill);
        return new SeededBill(bill.Id, bill.RowVersion, seatId, bill.Items[0].Id, bill.Items[1].Id);
    }

    public async Task<Guid> SeedOrderWithoutBillAsync()
    {
        var productId = Guid.NewGuid();
        await ExecuteAsync(
            DataSource,
            """
            INSERT INTO catalog.products (product_id, sku, name, product_type, stock_mode, current_price)
            VALUES (@product_id, @sku, 'Main course', 1, 1, 100);
            """,
            ("product_id", productId),
            ("sku", "SKU-" + productId.ToString("N")[..8]));

        var orderId = Guid.NewGuid();
        var orderItem = new OrderItem(Guid.NewGuid(), orderId, productId, "Main course", 1m, 100m, 10m, status: OrderItemState.Active);
        var order = new Order(orderId, OrderSource.Cashier, "ORD-" + orderId.ToString("N"), [orderItem], status: OrderState.Submitted);
        await new PostgresOrderRepository(DataSource).AddAsync(order);
        return orderId;
    }

    public async Task<long> BillCountForOrderAsync(Guid orderId)
    {
        await using var command = DataSource.CreateCommand(
            "SELECT count(*) FROM billing.bills WHERE order_id = @order_id;");
        command.Parameters.AddWithValue("order_id", orderId);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    public async Task<decimal> BillPayableAsync(Guid billId)
    {
        await using var command = DataSource.CreateCommand("SELECT payable_amount FROM billing.bills WHERE bill_id = @bill_id;");
        command.Parameters.AddWithValue("bill_id", billId);
        return (decimal)(await command.ExecuteScalarAsync())!;
    }

    public Task SetPasswordAsync(Guid userId, string password)
        => ExecuteAsync(
            DataSource,
            "UPDATE identity.users SET password_hash = @hash WHERE user_id = @user_id;",
            ("user_id", userId),
            ("hash", new PasswordHasher().Hash(password)));

    public Task LockUserAsync(Guid userId)
        => ExecuteAsync(
            DataSource,
            "UPDATE identity.users SET locked_until = now() + interval '15 minutes' WHERE user_id = @user_id;",
            ("user_id", userId));

    public async Task<bool> IsLockedAsync(Guid userId)
    {
        await using var command = DataSource.CreateCommand("SELECT coalesce(locked_until > now(), false) FROM identity.users WHERE user_id = @user_id;");
        command.Parameters.AddWithValue("user_id", userId);
        return (bool)(await command.ExecuteScalarAsync())!;
    }

    public async Task<Guid?> GrantApproverAsync(Guid grantId)
    {
        await using var command = DataSource.CreateCommand("SELECT approver_user_id FROM identity.authorization_grants WHERE grant_id = @grant_id;");
        command.Parameters.AddWithValue("grant_id", grantId);
        return await command.ExecuteScalarAsync() is Guid approver ? approver : null;
    }

    public async Task<List<string>> FailedApprovalUsernamesAsync(Guid billId)
    {
        await using var command = DataSource.CreateCommand(
            "SELECT after_state_json::jsonb ->> 'attemptedUsername' FROM audit.audit_events WHERE event_name = 'bill.approval.in_place_failed' AND aggregate_id = @id;");
        command.Parameters.AddWithValue("id", billId);
        var names = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        return names;
    }

    public async Task<long> AuditCountAsync(string eventName, Guid actorId, Guid aggregateId)
    {
        await using var command = DataSource.CreateCommand(
            "SELECT count(*) FROM audit.audit_events WHERE event_name = @name AND actor_id = @actor AND aggregate_id = @aggregate;");
        command.Parameters.AddWithValue("name", eventName);
        command.Parameters.AddWithValue("actor", actorId);
        command.Parameters.AddWithValue("aggregate", aggregateId);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    public async Task<decimal> GrantAmountAsync(Guid grantId)
    {
        await using var command = DataSource.CreateCommand("SELECT amount FROM identity.authorization_grants WHERE grant_id = @grant_id;");
        command.Parameters.AddWithValue("grant_id", grantId);
        return (decimal)(await command.ExecuteScalarAsync())!;
    }

    public async Task<string> BillStatusAsync(Guid billId)
    {
        await using var command = DataSource.CreateCommand("SELECT status FROM billing.bills WHERE bill_id = @bill_id;");
        command.Parameters.AddWithValue("bill_id", billId);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    public async Task<long> BillAdjustmentCountAsync(Guid billId)
    {
        await using var command = DataSource.CreateCommand(
            "SELECT count(*) FROM billing.bill_adjustments WHERE bill_id = @bill_id;");
        command.Parameters.AddWithValue("bill_id", billId);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    public async Task<Guid> SeedServiceFeeAsync(Guid billId, Guid userId)
    {
        var id = Guid.NewGuid();
        await using var command = DataSource.CreateCommand(
            """
            INSERT INTO billing.bill_adjustments
                (bill_adjustment_id, bill_id, adjustment_type, calculation_type, amount, net_amount, gross_amount,
                 is_deduction, reason, authorized_by, created_at, created_by)
            VALUES (@id, @bill_id, 'ServiceFee', 'FixedAmount', 10, 10, 10, FALSE, 'SERVICE_FEE', @user, now(), @user);
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("bill_id", billId);
        command.Parameters.AddWithValue("user", userId);
        await command.ExecuteNonQueryAsync();
        return id;
    }

    public async Task<long> GrantCountAsync()
    {
        await using var command = DataSource.CreateCommand("SELECT count(*) FROM identity.authorization_grants;");
        return (long)(await command.ExecuteScalarAsync())!;
    }

    public async Task<Guid> OrderIdOfBillAsync(Guid billId)
    {
        await using var command = DataSource.CreateCommand("SELECT order_id FROM billing.bills WHERE bill_id = @id;");
        command.Parameters.AddWithValue("id", billId);
        return (Guid)(await command.ExecuteScalarAsync())!;
    }

    public async Task<IReadOnlyList<Guid>> AllocationIdsAsync(Guid billId)
    {
        await using var command = DataSource.CreateCommand(
            "SELECT bill_allocation_id FROM billing.bill_allocations WHERE bill_id = @bill_id ORDER BY created_at, bill_allocation_id;");
        command.Parameters.AddWithValue("bill_id", billId);
        var result = new List<Guid>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            result.Add(reader.GetGuid(0));
        return result;
    }

    public Task SetBillStatusAsync(Guid billId, string status)
        => ExecuteAsync(
            DataSource,
            "UPDATE billing.bills SET status = @status WHERE bill_id = @bill_id;",
            ("status", status),
            ("bill_id", billId));

    /// <summary>
    /// Stands in for a manager approving a pending grant via
    /// AuthorizationDecisionEndpoints — only the resolution fields move
    /// (identity.authorization_grants' own trigger forbids changing
    /// amount/reason_code once inserted, so this cannot itself introduce
    /// the tampering the caller is testing against).
    /// </summary>
    public async Task<Guid> ApproveGrantAsync(Guid grantId)
    {
        var approverId = Guid.NewGuid();
        await ExecuteAsync(
            DataSource,
            """
            INSERT INTO identity.users (user_id, username, password_hash, display_name, active)
            VALUES (@approver_id, @approver_username, 'not-used', 'Billing API Test Approver', true);
            UPDATE identity.authorization_grants
            SET status = 'granted', policy_path = 'manual',
                approver_user_id = @approver_id, resolved_at = now()
            WHERE grant_id = @grant_id;
            """,
            ("grant_id", grantId),
            ("approver_id", approverId),
            ("approver_username", "rmd103-approver-" + approverId.ToString("N")));
        return approverId;
    }

    /// <summary>Sets an auto_within approval policy for the role code SeedSessionWithPermissionsAsync gave this user.</summary>
    public Task SetPolicyForRoleOfAsync(Guid userId, string permissionCode, decimal limit, int maxCount)
        => ExecuteAsync(
            DataSource,
            """
            INSERT INTO identity.authorization_policies (permission_code, role_code, mode, limit_amount, max_count, window_seconds)
            SELECT @permission_code, r.code, 'auto_within', @limit, @max_count, 28800
            FROM identity.user_roles ur JOIN identity.roles r ON r.role_id = ur.role_id WHERE ur.user_id = @user_id;
            """,
            ("user_id", userId),
            ("permission_code", permissionCode),
            ("limit", limit),
            ("max_count", maxCount));

    public Task DenyGrantAsync(Guid grantId)
    {
        var approverId = Guid.NewGuid();
        return ExecuteAsync(
            DataSource,
            """
            INSERT INTO identity.users (user_id, username, password_hash, display_name, active)
            VALUES (@approver_id, @approver_username, 'not-used', 'Billing API Test Denier', true);
            UPDATE identity.authorization_grants
            SET status = 'denied', policy_path = 'manual',
                approver_user_id = @approver_id, resolved_at = now()
            WHERE grant_id = @grant_id;
            """,
            ("grant_id", grantId),
            ("approver_id", approverId),
            ("approver_username", "rmd733-denier-" + approverId.ToString("N")));
    }

    public async Task<Guid> AdjustmentAuthorizedByAsync(Guid billId)
    {
        await using var command = DataSource.CreateCommand(
            "SELECT authorized_by FROM billing.bill_adjustments WHERE bill_id = @id;");
        command.Parameters.AddWithValue("id", billId);
        return (Guid)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>V1-WTR-021: attributes a seeded bill's underlying order to a waiter for the shift-summary test.</summary>
    public Task SetOrderServingUserAsync(Guid billId, Guid waiterUserId)
        => ExecuteAsync(
            DataSource,
            """
            UPDATE orders.orders SET serving_user_id = @waiter_user_id
            WHERE order_id = (SELECT order_id FROM billing.bills WHERE bill_id = @bill_id);
            """,
            ("waiter_user_id", waiterUserId),
            ("bill_id", billId));

    /// <summary>V1-WTR-021 review fix: sets a seeded bill's underlying order's own status directly (bypassing the aggregate) for the shift-summary Cancelled-exclusion test.</summary>
    public Task SetOrderStatusByIdAsync(Guid orderId, string status)
        => ExecuteAsync(DataSource, "UPDATE orders.orders SET status = @status WHERE order_id = @id;", ("status", status), ("id", orderId));

    public Task SetOrderStatusAsync(Guid billId, string status)
        => ExecuteAsync(
            DataSource,
            """
            UPDATE orders.orders SET status = @status
            WHERE order_id = (SELECT order_id FROM billing.bills WHERE bill_id = @bill_id);
            """,
            ("status", status),
            ("bill_id", billId));

    private NpgsqlDataSource DataSource
        => _dataSource ?? throw new InvalidOperationException("Test database is not initialized.");

    private async Task ApplyMigrationsAsync()
    {
        var root = FindRepositoryRoot();
        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(
            System.IO.Path.Combine(root, "database", "MigrationComposition", "order.json")));
        var migrationRoot = System.IO.Path.Combine(root, "database", "migrations");
        foreach (var migration in manifest.RootElement.GetProperty("migrations").EnumerateArray())
        {
            var id = migration.GetProperty("id").GetString() ?? throw new InvalidOperationException("Migration ID is missing.");
            var files = Directory.GetFiles(migrationRoot, $"{id}-*.up.sql", SearchOption.AllDirectories);
            Assert.Single(files);
            await ExecuteAsync(DataSource, await File.ReadAllTextAsync(files[0]));
        }
    }

    private static async Task ExecuteAsync(
        NpgsqlDataSource dataSource,
        string sql,
        params (string Name, object Value)[] parameters)
    {
        await using var command = dataSource.CreateCommand(sql);
        foreach (var parameter in parameters)
            command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        await command.ExecuteNonQueryAsync();
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(System.IO.Path.Combine(directory.FullName, "database", "MigrationComposition", "order.json")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Repository root was not found from the test output directory.");
    }
}
