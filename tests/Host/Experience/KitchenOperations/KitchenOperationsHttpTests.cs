using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text;
using ALKAROS.Host.Experience.KitchenOperations;
using ALKAROS.Identity.Authorization.Catalog;
using ALKAROS.Settings.KitchenDenseModeThreshold;
using ALKAROS.Settings.KitchenLiveSync;
using ALKAROS.Settings.TypedSettings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace ALKAROS.Host.Experience.KitchenOperations.Tests;

[Collection("Kitchen operations PostgreSQL HTTP")]
public sealed class KitchenOperationsHttpTests : IAsyncLifetime
{
    private readonly KitchenOperationsTestDatabase _database = new();

    public Task InitializeAsync() => _database.InitializeAsync();

    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task SessionAndCapabilityBoundariesReturn401And403()
    {
        var terminalId = Guid.NewGuid();
        var readOnlyCookie = await _database.SeedSessionAsync(terminalId, []);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var missing = await client.GetAsync(Prefix(terminalId) + "/tickets?stationId=hot-line");
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);

        using var readableRequest = Request(
            HttpMethod.Get,
            Prefix(terminalId) + "/tickets?stationId=hot-line",
            readOnlyCookie);
        using var readable = await client.SendAsync(readableRequest);
        Assert.Equal(HttpStatusCode.OK, readable.StatusCode);

        var seed = await _database.SeedKitchenGraphAsync();
        using var deniedRequest = JsonRequest(
            HttpMethod.Post,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/transition",
            readOnlyCookie,
            new TransitionKitchenTicketV1("Accepted", 1));
        using var denied = await client.SendAsync(deniedRequest);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var error = await denied.Content.ReadFromJsonAsync<KitchenOperationsErrorEnvelopeV1>();
        Assert.Equal("FORBIDDEN", error!.Error.Code);
        // V1-IAM-028: a non-Cancelled ticket transition ("Accepted" here) now
        // checks kitchen.advance, not orders.send — the permission split's
        // whole point is that these are no longer the same check.
        Assert.Equal(
            1L,
            await _database.ScalarAsync<long>(
                "SELECT count(*) FROM identity.denial_events WHERE permission_code = 'kitchen.advance';"));
    }

    [Fact]
    public async Task TicketItemLifecycleUsesAuthoritativeVersionsAndRejectsStaleWrites()
    {
        var terminalId = Guid.NewGuid();
        // V1-IAM-028: every real FOH role holds both grants (orders.send for
        // cancel, kitchen.advance for forward progress) — this lifecycle test
        // exercises both kinds of transition, so it seeds a full session
        // rather than the narrow kitchen-staff one.
        var cookie = await _database.SeedSessionAsync(
            terminalId,
            [KitchenOperationsEndpoints.TicketMutationPermission, ApplicationPermissions.KitchenAdvance]);
        var seed = await _database.SeedKitchenGraphAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var tickets = await GetAsync<KitchenTicketV1[]>(
            client, Prefix(terminalId) + "/tickets?stationId=hot-line", cookie);
        var ticket = Assert.Single(tickets!);
        Assert.Equal(seed.TicketId, ticket.Id);
        Assert.Equal("Queued", ticket.Status);
        var ticketJson = await GetStringAsync(
            client, Prefix(terminalId) + $"/tickets/{seed.TicketId:D}", cookie);
        // The waiter-entered line note is a preparation instruction and is
        // exposed to the kitchen (PO:2026-09-01, V1-RMD-082).
        Assert.Contains("az tuz, acisiz", ticketJson, StringComparison.Ordinal);
        Assert.Contains("Extra herbs", ticketJson, StringComparison.Ordinal);
        // Sensitive kitchen resources still stay out of the ticket DTO.
        Assert.DoesNotContain("secret-payload", ticketJson, StringComparison.Ordinal);

        var accepted = await PostAsync<KitchenTicketV1>(
            client,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/transition",
            cookie,
            new TransitionKitchenTicketV1("Accepted", 1));
        Assert.Equal(2, accepted.RowVersion);
        // Regression assertion for an independent audit finding (2026-09-05):
        // a pure ticket-level transition does not touch any item, so the
        // item's own row_version must stay unchanged (was 1, not bumped to
        // 2) — PostgresKitchenTicketRepository.SaveAsync used to bump every
        // item's row_version on every save regardless of whether that item
        // actually changed.
        Assert.Equal(1, Assert.Single(accepted.Items).RowVersion);

        var preparing = await PostAsync<KitchenTicketV1>(
            client,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/items/{seed.ItemId:D}/transition",
            cookie,
            new TransitionKitchenItemV1("Preparing", 2, 1));
        Assert.Equal(3, preparing.RowVersion);
        Assert.Equal("Preparing", Assert.Single(preparing.Items).Status);
        Assert.Equal(2, Assert.Single(preparing.Items).RowVersion);

        using var staleRequest = JsonRequest(
            HttpMethod.Post,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/transition",
            cookie,
            new TransitionKitchenTicketV1("Ready", 2));
        using var stale = await client.SendAsync(staleRequest);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(
            "CONCURRENT_MODIFICATION",
            (await stale.Content.ReadFromJsonAsync<KitchenOperationsErrorEnvelopeV1>())!.Error.Code);

        var readyItem = await PostAsync<KitchenTicketV1>(
            client,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/items/{seed.ItemId:D}/transition",
            cookie,
            new TransitionKitchenItemV1("Ready", 3, 2));
        Assert.Equal(4, readyItem.RowVersion);

        var readyTicket = await PostAsync<KitchenTicketV1>(
            client,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/transition",
            cookie,
            new TransitionKitchenTicketV1("Ready", 4));
        Assert.Equal("Ready", readyTicket.Status);
    }

    // V1-KIT-007: kitchen staff no longer has to call the ticket-level
    // "Accepted" transition before advancing an item — starting the item
    // directly from a Queued ticket must implicitly accept the ticket in
    // the same request, not leave it stuck on "Queued" forever.
    //
    // V1-IAM-028: this session deliberately holds ONLY kitchen.advance (the
    // "Mutfak Personeli" line-cook grant), not orders.send — proving a
    // narrow session can advance an item forward but is refused a Cancelled
    // transition, which still requires orders.send (Mutfak Şefi/FOH roles).
    [Fact]
    public async Task KitchenAdvanceOnlySessionCanAdvanceButNotCancel()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(
            terminalId,
            [ApplicationPermissions.KitchenAdvance]);
        var seed = await _database.SeedKitchenGraphAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var ticket = await GetAsync<KitchenTicketV1>(
            client, Prefix(terminalId) + $"/tickets/{seed.TicketId:D}", cookie);
        Assert.Equal("Queued", ticket!.Status);

        var preparing = await PostAsync<KitchenTicketV1>(
            client,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/items/{seed.ItemId:D}/transition",
            cookie,
            new TransitionKitchenItemV1("Preparing", 1, 1));

        Assert.Equal("Preparing", preparing.Status);
        Assert.Equal("Preparing", Assert.Single(preparing.Items).Status);

        using var cancelRequest = JsonRequest(
            HttpMethod.Post,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/transition",
            cookie,
            new TransitionKitchenTicketV1("Cancelled", preparing.RowVersion));
        using var cancelDenied = await client.SendAsync(cancelRequest);
        Assert.Equal(HttpStatusCode.Forbidden, cancelDenied.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATicketWhoseItemsAreAllReadyStaysOnTheBoardUntilServedOnlyWithLiveSync(bool liveSync)
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, [ApplicationPermissions.KitchenAdvance]);
        var seed = await _database.SeedKitchenGraphAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        await GetAsync<LiveSyncStatusV1>(client, Prefix(terminalId) + "/operations/live-sync", cookie);
        if (liveSync)
        {
            var settings = new SettingsService(new PostgresSettingsRepository(_database.DataSource, new SettingValidator()));
            var record = await settings.GetRecordAsync(KitchenLiveSyncSetting.Key);
            await settings.SetValueAsync(KitchenLiveSyncSetting.Key, true, record!.RowVersion);
        }
        var board = Prefix(terminalId) + "/tickets?stationId=hot-line";

        var preparing = await PostAsync<KitchenTicketV1>(
            client, $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/items/{seed.ItemId:D}/transition", cookie,
            new TransitionKitchenItemV1("Preparing", 1, 1));
        var ready = await PostAsync<KitchenTicketV1>(
            client, $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/items/{seed.ItemId:D}/transition", cookie,
            new TransitionKitchenItemV1("Ready", preparing.RowVersion, Assert.Single(preparing.Items).RowVersion));
        Assert.Equal("Ready", ready.Status);

        var afterReady = await GetAsync<KitchenTicketV1[]>(client, board, cookie);
        Assert.Equal(liveSync ? new[] { seed.TicketId } : Array.Empty<Guid>(), afterReady!.Select(ticket => ticket.Id));

        var served = await PostAsync<KitchenTicketV1>(
            client, $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/items/{seed.ItemId:D}/transition", cookie,
            new TransitionKitchenItemV1("Served", ready.RowVersion, Assert.Single(ready.Items).RowVersion));
        Assert.Equal("Served", Assert.Single(served.Items).Status);
        Assert.Empty((await GetAsync<KitchenTicketV1[]>(client, board, cookie))!);
    }

    // Waiters rarely press "served", so a Ready ticket of a closed order must leave the live-sync board. A bill is
    // often paid before the kitchen is done (counter sales are paid at once), so a Completed order keeps the tickets
    // still being made for one shift; a Cancelled or Rejected order keeps nothing.
    [Theory]
    [InlineData("Completed", "Ready", 0, false)]
    [InlineData("Cancelled", "Ready", 0, false)]
    [InlineData("Rejected", "Ready", 0, false)]
    [InlineData("Submitted", "Ready", 0, true)]
    [InlineData("Completed", "Preparing", 0, true)]
    [InlineData("Completed", "Queued", 0, true)]
    [InlineData("Completed", "Queued", 13, false)]
    [InlineData("Completed", "Preparing", 13, false)]
    [InlineData("Completed", "Preparing", 11, true)]
    [InlineData("Cancelled", "Preparing", 0, false)]
    [InlineData("Rejected", "Preparing", 0, false)]
    [InlineData("Cancelled", "Queued", 0, false)]
    [InlineData("Rejected", "Queued", 0, false)]
    [InlineData("Submitted", "Queued", 13, true)]
    public async Task ATicketOfAClosedOrderLeavesTheLiveSyncBoardUnlessItIsStillBeingMade(string orderStatus, string stage, int ageHours, bool onBoard)
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, [ApplicationPermissions.KitchenAdvance]);
        var seed = await _database.SeedKitchenGraphAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        await GetAsync<LiveSyncStatusV1>(client, Prefix(terminalId) + "/operations/live-sync", cookie);
        var settings = new SettingsService(new PostgresSettingsRepository(_database.DataSource, new SettingValidator()));
        var record = await settings.GetRecordAsync(KitchenLiveSyncSetting.Key);
        await settings.SetValueAsync(KitchenLiveSyncSetting.Key, true, record!.RowVersion);
        var item = Prefix(terminalId) + $"/tickets/{seed.TicketId:D}/items/{seed.ItemId:D}/transition";
        if (stage != "Queued")
        {
            var preparing = await PostAsync<KitchenTicketV1>(client, item, cookie, new TransitionKitchenItemV1("Preparing", 1, 1));
            if (stage == "Ready")
                await PostAsync<KitchenTicketV1>(client, item, cookie,
                    new TransitionKitchenItemV1("Ready", preparing.RowVersion, Assert.Single(preparing.Items).RowVersion));
        }
        await _database.ScalarAsync<string>(
            $"UPDATE kitchen.kitchen_tickets SET created_at = now() - interval '{ageHours} hours' WHERE id = '{seed.TicketId:D}' RETURNING status;");
        await _database.ScalarAsync<string>(
            $"UPDATE orders.orders SET status = '{orderStatus}' WHERE order_id = '{seed.OrderId:D}' RETURNING status;");

        var board = await GetAsync<KitchenTicketV1[]>(client, Prefix(terminalId) + "/tickets?stationId=hot-line", cookie);

        Assert.Equal(onBoard ? new[] { seed.TicketId } : Array.Empty<Guid>(), board!.Select(ticket => ticket.Id));
    }

    [Fact]
    public async Task ClosingOneOrderRemovesOnlyItsReadyTicketAndItsFailedPrintJobFromTheBoardAndErrorStrip()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, [ApplicationPermissions.KitchenAdvance]);
        var closed = await _database.SeedKitchenGraphAsync();
        var openOrder = Guid.NewGuid();
        var openTicket = Guid.NewGuid();
        var openItem = Guid.NewGuid();
        var openJob = Guid.NewGuid();
        var orderItem = Guid.NewGuid();
        await _database.ScalarAsync<string>(
            $"""
            INSERT INTO orders.orders (order_id, source, status, confirmation_status, order_number, created_at, updated_at)
            VALUES ('{openOrder:D}', 'Cashier', 'Submitted', 'NotRequired', 'ORD-{openOrder:N}', now(), now()) RETURNING status;
            """);
        await _database.ScalarAsync<string>(
            $"""
            INSERT INTO orders.order_items (
                order_item_id, order_id, product_id, product_name_snapshot, quantity, unit_price,
                tax_rate, net_amount, gross_amount, status, kitchen_state, portion_reservation_status, created_at, updated_at)
            SELECT '{orderItem:D}', '{openOrder:D}', product_id, product_name_snapshot, quantity, unit_price,
                tax_rate, net_amount, gross_amount, status, kitchen_state, portion_reservation_status, now(), now()
            FROM orders.order_items WHERE order_id = '{closed.OrderId:D}' RETURNING status;
            """);
        await _database.ScalarAsync<string>(
            $"""
            INSERT INTO kitchen.kitchen_tickets (id, order_id, ticket_number, station_id, status, row_version, created_at)
            VALUES ('{openTicket:D}', '{openOrder:D}', 'KT-{openTicket:N}', 'hot-line', 'Queued', 1, now()) RETURNING status;
            """);
        await _database.ScalarAsync<string>(
            $"""
            INSERT INTO kitchen.kitchen_ticket_items (
                id, ticket_id, order_item_id, product_id, product_name_snapshot, quantity,
                modifiers_summary, notes, status, row_version, created_at)
            SELECT '{openItem:D}', '{openTicket:D}', '{orderItem:D}', product_id, product_name_snapshot, quantity,
                modifiers_summary, notes, 'Queued', 1, now()
            FROM kitchen.kitchen_ticket_items WHERE id = '{closed.ItemId:D}' RETURNING status;
            """);
        await _database.ScalarAsync<string>(
            $"""
            INSERT INTO kitchen.print_jobs (
                id, ticket_id, printer_id, idempotency_key, payload, status, attempt_count, max_attempts, next_attempt_at, row_version, created_at)
            VALUES ('{openJob:D}', '{openTicket:D}', '{closed.PrinterId:D}', 'open-{openJob:N}', 'x', 'Failed', 1, 5, now() + interval '1 day', 1, now()) RETURNING status;
            """);
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        await GetAsync<LiveSyncStatusV1>(client, Prefix(terminalId) + "/operations/live-sync", cookie);
        var settings = new SettingsService(new PostgresSettingsRepository(_database.DataSource, new SettingValidator()));
        var record = await settings.GetRecordAsync(KitchenLiveSyncSetting.Key);
        await settings.SetValueAsync(KitchenLiveSyncSetting.Key, true, record!.RowVersion);
        foreach (var (ticket, itemId) in new[] { (closed.TicketId, closed.ItemId), (openTicket, openItem) })
        {
            var item = Prefix(terminalId) + $"/tickets/{ticket:D}/items/{itemId:D}/transition";
            var preparing = await PostAsync<KitchenTicketV1>(client, item, cookie, new TransitionKitchenItemV1("Preparing", 1, 1));
            await PostAsync<KitchenTicketV1>(client, item, cookie,
                new TransitionKitchenItemV1("Ready", preparing.RowVersion, Assert.Single(preparing.Items).RowVersion));
        }
        await _database.ScalarAsync<string>(
            $"UPDATE kitchen.print_jobs SET status = 'Failed', attempt_count = 1, next_attempt_at = now() + interval '1 day' WHERE id = '{closed.PrintJobId:D}' RETURNING status;");
        await _database.ScalarAsync<string>(
            $"UPDATE orders.orders SET status = 'Completed' WHERE order_id = '{closed.OrderId:D}' RETURNING status;");

        var board = await GetAsync<KitchenTicketV1[]>(client, Prefix(terminalId) + "/tickets?stationId=hot-line", cookie);
        var failed = await GetAsync<PrintJobV1[]>(client, Prefix(terminalId) + "/print-jobs/failed?stationId=hot-line", cookie);

        Assert.Equal(new[] { openTicket }, board!.Select(ticket => ticket.Id));
        Assert.Equal(new[] { openJob }, failed!.Select(job => job.Id));
    }

    [Fact]
    public async Task OnlyTheReadyTicketOfAClosedOrderLeavesTheBoardNotItsTicketStillBeingMade()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, [ApplicationPermissions.KitchenAdvance]);
        var seed = await _database.SeedKitchenGraphAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        await GetAsync<LiveSyncStatusV1>(client, Prefix(terminalId) + "/operations/live-sync", cookie);
        var settings = new SettingsService(new PostgresSettingsRepository(_database.DataSource, new SettingValidator()));
        var record = await settings.GetRecordAsync(KitchenLiveSyncSetting.Key);
        await settings.SetValueAsync(KitchenLiveSyncSetting.Key, true, record!.RowVersion);
        var item = Prefix(terminalId) + $"/tickets/{seed.TicketId:D}/items/{seed.ItemId:D}/transition";
        var preparing = await PostAsync<KitchenTicketV1>(client, item, cookie, new TransitionKitchenItemV1("Preparing", 1, 1));
        await PostAsync<KitchenTicketV1>(client, item, cookie,
            new TransitionKitchenItemV1("Ready", preparing.RowVersion, Assert.Single(preparing.Items).RowVersion));
        var secondTicket = Guid.NewGuid();
        await _database.ScalarAsync<string>(
            $"""
            INSERT INTO kitchen.kitchen_tickets (id, order_id, ticket_number, station_id, status, row_version, created_at)
            VALUES ('{secondTicket:D}', '{seed.OrderId:D}', 'KT-{secondTicket:N}', 'hot-line', 'Queued', 1, now()) RETURNING status;
            """);
        await _database.ScalarAsync<string>(
            $"""
            INSERT INTO kitchen.kitchen_ticket_items (
                id, ticket_id, order_item_id, product_id, product_name_snapshot, quantity,
                modifiers_summary, notes, status, row_version, created_at)
            SELECT gen_random_uuid(), '{secondTicket:D}', order_item_id, product_id, product_name_snapshot, quantity,
                modifiers_summary, notes, 'Queued', 1, now()
            FROM kitchen.kitchen_ticket_items WHERE id = '{seed.ItemId:D}' RETURNING status;
            """);
        await _database.ScalarAsync<string>(
            $"UPDATE orders.orders SET status = 'Completed' WHERE order_id = '{seed.OrderId:D}' RETURNING status;");

        var board = await GetAsync<KitchenTicketV1[]>(client, Prefix(terminalId) + "/tickets?stationId=hot-line", cookie);

        Assert.Equal(new[] { secondTicket }, board!.Select(ticket => ticket.Id));
    }

    // V1-KIT-009: undo is a forward-step correction, not a cancel — a
    // kitchen-staff-only (kitchen.advance) session must be able to fix its
    // own misclick without needing orders.send.
    [Fact]
    public async Task KitchenAdvanceOnlySessionCanUndoItsOwnMistake()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(
            terminalId,
            [ApplicationPermissions.KitchenAdvance]);
        var seed = await _database.SeedKitchenGraphAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var preparing = await PostAsync<KitchenTicketV1>(
            client,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/items/{seed.ItemId:D}/transition",
            cookie,
            new TransitionKitchenItemV1("Preparing", 1, 1));
        var preparingItem = Assert.Single(preparing.Items);
        Assert.Equal("Preparing", preparingItem.Status);

        var undone = await PostAsync<KitchenTicketV1>(
            client,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/items/{seed.ItemId:D}/undo",
            cookie,
            new UndoKitchenItemV1(preparing.RowVersion, preparingItem.RowVersion));

        Assert.Equal("Queued", Assert.Single(undone.Items).Status);
    }

    [Fact]
    public async Task UndoFromQueuedIsRejectedThereIsNothingToReverse()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(
            terminalId,
            [ApplicationPermissions.KitchenAdvance]);
        var seed = await _database.SeedKitchenGraphAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var undoRequest = JsonRequest(
            HttpMethod.Post,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/items/{seed.ItemId:D}/undo",
            cookie,
            new UndoKitchenItemV1(1, 1));
        using var response = await client.SendAsync(undoRequest);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(
            "DOMAIN_CONFLICT",
            (await response.Content.ReadFromJsonAsync<KitchenOperationsErrorEnvelopeV1>())!.Error.Code);
    }

    // Independent review (2026-09-13): the permission gate's "is this a
    // Cancelled request" check and the domain's eventual enum parse
    // (Enum.TryParse, which documentedly trims whitespace) must agree — a
    // kitchen.advance-only session must not be able to bypass the
    // orders.send requirement for Cancelled just by padding the target
    // state with whitespace. A second independent review (2026-09-14)
    // found and proved the same class of bug survived in a different
    // representation: Enum.TryParse also accepts a raw numeric value, and
    // KitchenTicketState.Cancelled is ordinal 4 — "4" used to bypass the
    // gate exactly like " Cancelled" once did (empirically confirmed: a
    // request sending "4" returned 200 and actually cancelled the ticket
    // before the fix).
    [Theory]
    [InlineData("Cancelled ")]
    [InlineData(" Cancelled")]
    [InlineData("CANCELLED")]
    [InlineData("4")]
    public async Task KitchenAdvanceOnlySessionCannotCancelViaWhitespaceOrCaseVariants(string targetState)
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(
            terminalId,
            [ApplicationPermissions.KitchenAdvance]);
        var seed = await _database.SeedKitchenGraphAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var cancelRequest = JsonRequest(
            HttpMethod.Post,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/transition",
            cookie,
            new TransitionKitchenTicketV1(targetState, 1));
        using var cancelDenied = await client.SendAsync(cancelRequest);
        Assert.Equal(HttpStatusCode.Forbidden, cancelDenied.StatusCode);
    }

    // Same bypass class, item-level endpoint — it shares TicketTransitionPermission
    // with the ticket endpoint but is a separate call site; proves the fix
    // covers both, not just the one this bug was first found on.
    [Theory]
    [InlineData("Cancelled ")]
    [InlineData("4")]
    public async Task KitchenAdvanceOnlySessionCannotCancelAnItemViaWhitespaceOrNumericVariants(string targetState)
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(
            terminalId,
            [ApplicationPermissions.KitchenAdvance]);
        var seed = await _database.SeedKitchenGraphAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var cancelRequest = JsonRequest(
            HttpMethod.Post,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/items/{seed.ItemId:D}/transition",
            cookie,
            new TransitionKitchenItemV1(targetState, 1, 1));
        using var cancelDenied = await client.SendAsync(cancelRequest);
        Assert.Equal(HttpStatusCode.Forbidden, cancelDenied.StatusCode);
    }

    // The ticket row and the state event it produces commit together. With the event write made to
    // fail, the item must stay exactly as it was instead of moving on without telling the waiter.
    [Fact]
    public async Task AnItemTransitionIsRolledBackWhenItsStateEventCannotBeWritten()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, [ApplicationPermissions.KitchenAdvance]);
        var seed = await _database.SeedKitchenGraphAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        // Reading the status registers the setting (default off) the first time.
        await GetAsync<LiveSyncStatusV1>(client, Prefix(terminalId) + "/operations/live-sync", cookie);
        var settings = new SettingsService(new PostgresSettingsRepository(_database.DataSource, new SettingValidator()));
        var record = await settings.GetRecordAsync(KitchenLiveSyncSetting.Key);
        await settings.SetValueAsync(KitchenLiveSyncSetting.Key, true, record!.RowVersion);
        await PostAsync<KitchenTicketV1>(
            client,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/transition",
            cookie,
            new TransitionKitchenTicketV1("Accepted", 1));
        await FailKitchenItemEventWritesAsync();

        using var request = JsonRequest(
            HttpMethod.Post,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/items/{seed.ItemId:D}/transition",
            cookie,
            new TransitionKitchenItemV1("Preparing", 2, 1));
        using var response = await client.SendAsync(request);

        Assert.False(response.IsSuccessStatusCode);
        Assert.Equal(
            "Queued",
            await _database.ScalarAsync<string>(
                $"SELECT status FROM kitchen.kitchen_ticket_items WHERE id = '{seed.ItemId:D}';"));
        Assert.Equal(
            2L,
            await _database.ScalarAsync<long>(
                $"SELECT row_version FROM kitchen.kitchen_tickets WHERE id = '{seed.TicketId:D}';"));
    }

    [Fact]
    public async Task AnItemUndoIsRolledBackWhenItsStateEventCannotBeWritten()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, [ApplicationPermissions.KitchenAdvance]);
        var seed = await _database.SeedKitchenGraphAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        await GetAsync<LiveSyncStatusV1>(client, Prefix(terminalId) + "/operations/live-sync", cookie);
        var settings = new SettingsService(new PostgresSettingsRepository(_database.DataSource, new SettingValidator()));
        var record = await settings.GetRecordAsync(KitchenLiveSyncSetting.Key);
        await settings.SetValueAsync(KitchenLiveSyncSetting.Key, true, record!.RowVersion);
        await PostAsync<KitchenTicketV1>(
            client,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/transition",
            cookie,
            new TransitionKitchenTicketV1("Accepted", 1));
        var preparing = await PostAsync<KitchenTicketV1>(
            client,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/items/{seed.ItemId:D}/transition",
            cookie,
            new TransitionKitchenItemV1("Preparing", 2, 1));
        var preparingItem = Assert.Single(preparing.Items);
        await FailKitchenItemEventWritesAsync();

        using var request = JsonRequest(
            HttpMethod.Post,
            $"{Prefix(terminalId)}/tickets/{seed.TicketId:D}/items/{seed.ItemId:D}/undo",
            cookie,
            new UndoKitchenItemV1(preparing.RowVersion, preparingItem.RowVersion));
        using var response = await client.SendAsync(request);

        Assert.False(response.IsSuccessStatusCode);
        Assert.Equal(
            "Preparing",
            await _database.ScalarAsync<string>(
                $"SELECT status FROM kitchen.kitchen_ticket_items WHERE id = '{seed.ItemId:D}';"));
    }

    private Task<int> FailKitchenItemEventWritesAsync()
        => _database.ExecuteAsync(
            """
            CREATE FUNCTION fail_kitchen_item_event() RETURNS trigger AS $$
            BEGIN RAISE EXCEPTION 'event write failed'; END $$ LANGUAGE plpgsql;
            CREATE TRIGGER fail_kitchen_item_event BEFORE INSERT ON outbox_messages
                FOR EACH ROW WHEN (NEW.aggregate_type = 'kitchen_ticket_item')
                EXECUTE FUNCTION fail_kitchen_item_event();
            """);

    // V1-KIT-010: kitchen.live_sync_enabled silently changed behavior
    // (waiter ready-notifications, KitchenState mirroring) with no way for
    // the Kitchen screen itself to see it — an independent review
    // (2026-09-13) found this. GetLiveSyncStatusAsync must report the same
    // value TransitionItemAsync itself already reads before publishing.
    [Fact]
    public async Task LiveSyncStatusReflectsTheDeploymentSettingDefaultOffThenOn()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, []);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var initial = await GetAsync<LiveSyncStatusV1>(client, Prefix(terminalId) + "/operations/live-sync", cookie);
        Assert.False(initial!.Enabled);

        var settings = new SettingsService(new PostgresSettingsRepository(_database.DataSource, new SettingValidator()));
        var record = await settings.GetRecordAsync(KitchenLiveSyncSetting.Key);
        await settings.SetValueAsync(KitchenLiveSyncSetting.Key, true, record!.RowVersion);

        var afterEnabled = await GetAsync<LiveSyncStatusV1>(client, Prefix(terminalId) + "/operations/live-sync", cookie);
        Assert.True(afterEnabled!.Enabled);
    }

    /// <summary>
    /// V1-KIT-013: kitchen.dense_mode_threshold (V1-SET-005) rides the same
    /// response as live-sync — proves the default AND that an operator
    /// change is actually read from the setting, not defaulted (same
    /// independent-review lesson V1-KDS-004's own live-sync test learned).
    /// </summary>
    [Fact]
    public async Task LiveSyncStatusReflectsTheDeploymentsDenseModeThresholdDefaultThenChanged()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, []);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var initial = await GetAsync<LiveSyncStatusV1>(client, Prefix(terminalId) + "/operations/live-sync", cookie);
        Assert.Equal(9, initial!.DenseModeThreshold);

        var settings = new SettingsService(new PostgresSettingsRepository(_database.DataSource, new SettingValidator()));
        var record = await settings.GetRecordAsync(KitchenDenseModeThresholdSetting.Key);
        await settings.SetValueAsync(KitchenDenseModeThresholdSetting.Key, 15, record!.RowVersion);

        var afterChange = await GetAsync<LiveSyncStatusV1>(client, Prefix(terminalId) + "/operations/live-sync", cookie);
        Assert.Equal(15, afterChange!.DenseModeThreshold);
    }

    /// <summary>
    /// V1-RMD-339 (independent 2026-09-26 audit, orta seviye bulgu): before this,
    /// approving a reprint left the delivery permanently stuck at ReprintApproved -
    /// nothing anywhere ever called ExecuteApprovedReprintAsync, so the physical
    /// printer never actually received the reprint. The seeded printer here points
    /// at a REAL loopback TCP listener (same pattern TcpEscPosPrinterTransportTests
    /// uses), so this proves the reprint genuinely reaches a socket end to end, not
    /// just that a domain field flips.
    /// </summary>
    [Fact]
    public async Task UnknownDeliveryRequiresReasonedReprintApprovalAndTheApprovalActuallyReprintsIt()
    {
        // V1-RMD-339: the seeded printer also has a pending print_jobs row for the SAME
        // printer, which KitchenPrintDispatchHostedService's own background poll (started
        // by StartAsync() below, no fixed delay before its first tick) races to dispatch to
        // this same loopback listener before the reprint-approval HTTP call even fires -
        // this collects EVERY connection the listener receives during the test, not just one.
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var receivedConnections = new System.Collections.Concurrent.ConcurrentBag<byte[]>();
        using var acceptCts = new CancellationTokenSource();
        var acceptLoopTask = AcceptAllUntilCancelledAsync(listener, receivedConnections, acceptCts.Token);

        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(
            terminalId,
            [KitchenOperationsEndpoints.ReprintPermission]);
        var seed = await _database.SeedKitchenGraphAsync(IPAddress.Loopback.ToString(), port);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var unknown = await GetAsync<PhysicalPrintDeliveryV1[]>(
            client, Prefix(terminalId) + "/deliveries/unknown", cookie);
        var delivery = Assert.Single(unknown!);
        Assert.Equal(seed.DeliveryId, delivery.Id);
        Assert.Equal("Unknown", delivery.Status);
        var serialized = await GetStringAsync(
            client, Prefix(terminalId) + $"/deliveries/{seed.DeliveryId:D}", cookie);
        Assert.DoesNotContain("secret-payload", serialized, StringComparison.Ordinal);
        Assert.DoesNotContain("PayloadSnapshot", serialized, StringComparison.Ordinal);

        using var missingReason = JsonRequest(
            HttpMethod.Post,
            $"{Prefix(terminalId)}/deliveries/{seed.DeliveryId:D}/reprint-approval",
            cookie,
            new ReprintDecisionV1(""));
        using var invalid = await client.SendAsync(missingReason);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var approved = await PostAsync<PhysicalPrintDeliveryV1>(
            client,
            $"{Prefix(terminalId)}/deliveries/{seed.DeliveryId:D}/reprint-approval",
            cookie,
            new ReprintDecisionV1("Station checked; original ticket was not printed."));
        Assert.Equal("Reprinted", approved.Status);
        Assert.True(approved.IsReprint);
        Assert.Equal(
            "Reprinted",
            await _database.ScalarAsync<string>(
                "SELECT status FROM kitchen.physical_print_deliveries WHERE id = '" + seed.DeliveryId + "';"));

        // The accept loop picks up the reprint's own connection (it may race after the
        // background dispatcher's); wait for its text, then stop the loop and inspect everything
        // the listener actually received.
        var reprintText = "Station checked; original ticket was not printed.";
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!receivedConnections.ToArray().Any(bytes => Encoding.UTF8.GetString(bytes).Contains(reprintText, StringComparison.Ordinal))
               && DateTime.UtcNow < deadline)
            await Task.Delay(10);
        acceptCts.Cancel();
        try { await acceptLoopTask; } catch (OperationCanceledException) { }
        var allReceivedText = string.Join(
            "\n", receivedConnections.Select(bytes => Encoding.UTF8.GetString(bytes)));
        Assert.Contains("Station checked; original ticket was not printed.", allReceivedText, StringComparison.Ordinal);
    }

    /// <summary>
    /// V1-RMD-339: a printer that cannot be reached must not leave the manager's
    /// approval silently swallowed - the endpoint reports it (503) and the domain's
    /// own self-healing (MarkReprintUnknown) means a retry after fixing the printer
    /// is simply approving again, not a stuck record.
    /// </summary>
    [Fact]
    public async Task WhenThePrinterCannotBeReachedTheApprovalReportsItAndTheDeliveryGoesBackToUnknown()
    {
        using var refusedPortProbe = new TcpListener(IPAddress.Loopback, 0);
        refusedPortProbe.Start();
        var unreachablePort = ((IPEndPoint)refusedPortProbe.LocalEndpoint).Port;
        refusedPortProbe.Stop();

        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(
            terminalId,
            [KitchenOperationsEndpoints.ReprintPermission]);
        var seed = await _database.SeedKitchenGraphAsync(IPAddress.Loopback.ToString(), unreachablePort);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var response = await client.SendAsync(JsonRequest(
            HttpMethod.Post,
            $"{Prefix(terminalId)}/deliveries/{seed.DeliveryId:D}/reprint-approval",
            cookie,
            new ReprintDecisionV1("Station checked; original ticket was not printed.")));

        Assert.Equal((HttpStatusCode)503, response.StatusCode);
        Assert.Equal(
            "Unknown",
            await _database.ScalarAsync<string>(
                "SELECT status FROM kitchen.physical_print_deliveries WHERE id = '" + seed.DeliveryId + "';"));
    }

    /// <summary>Accepts every connection the listener receives until cancelled, reading each fully.</summary>
    private static async Task AcceptAllUntilCancelledAsync(
        TcpListener listener, System.Collections.Concurrent.ConcurrentBag<byte[]> received, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient connection;
            try
            {
                connection = await listener.AcceptTcpClientAsync(ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            _ = ReadOneConnectionAsync(connection, received, ct);
        }
    }

    private static async Task ReadOneConnectionAsync(
        TcpClient connection, System.Collections.Concurrent.ConcurrentBag<byte[]> received, CancellationToken ct)
    {
        using var owned = connection;
        using var stream = owned.GetStream();
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        try
        {
            int read;
            while ((read = await stream.ReadAsync(chunk.AsMemory(), ct)) > 0)
                buffer.Write(chunk, 0, read);
        }
        catch (IOException)
        {
            // The client (TcpEscPosPrinterTransport) closes the socket right after
            // writing, which can surface here as a reset instead of a clean EOF.
        }
        catch (OperationCanceledException)
        {
        }
        received.Add(buffer.ToArray());
    }

    [Fact]
    public async Task CategoriesAreReadableWithNoPermissionAtAllJustLikePrintersAndRoutes()
    {
        // V1-RMD-219: found by an independent audit (2026-09-16) - the
        // routing form's category dropdown used to call Catalog's own
        // manager-cookie-protected endpoint directly, which a real
        // kitchen-chef session (kitchen.routing.manage, never
        // catalog.manage) always got a 401 from. This new terminal-scoped
        // GET sits behind the same RequireReadAsync as /printers and
        // /routes - a plain authenticated session with NO permissions at
        // all must still be able to read it.
        var terminalId = Guid.NewGuid();
        var readOnlyCookie = await _database.SeedSessionAsync(terminalId, []);
        var categoryId = Guid.NewGuid();
        await _database.ExecuteAsync(
            "INSERT INTO catalog.categories (category_id, code, name) VALUES (@id, @code, @name);",
            ("id", categoryId),
            ("code", "cat-" + categoryId.ToString("N")),
            ("name", "Izgara"));
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var categories = await GetAsync<KitchenCategoryV1[]>(
            client, Prefix(terminalId) + "/categories", readOnlyCookie);

        Assert.Contains(categories!, category => category.Id == categoryId && category.Name == "Izgara");
    }

    [Fact]
    public async Task HealthBackupPrinterRouteAndAuditSurfacesAreMinimizedAndFailClosed()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(
            terminalId,
            [
                KitchenOperationsEndpoints.RoutingMutationPermission,
                KitchenOperationsEndpoints.BackupPermission,
                ApplicationPermissions.ReportsView,
            ]);
        var readOnlyCookie = await _database.SeedSessionAsync(terminalId, []);
        var seed = await _database.SeedKitchenGraphAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var health = await GetAsync<HealthSnapshotV1>(
            client, Prefix(terminalId) + "/operations/health/latest", cookie);
        Assert.Equal("Unhealthy", health!.DiskStatus);
        Assert.Equal("Unhealthy", health.LastBackupStatus);

        var backups = await GetAsync<BackupV1[]>(
            client, Prefix(terminalId) + "/operations/backups/recent", cookie);
        var backup = Assert.Single(backups!);
        Assert.Equal("Failed", backup.Status);
        var backupJson = await GetStringAsync(
            client, Prefix(terminalId) + "/operations/backups/recent", cookie);
        Assert.DoesNotContain("FilePath", backupJson, StringComparison.Ordinal);
        Assert.DoesNotContain("ChecksumSha256", backupJson, StringComparison.Ordinal);

        using var backupRequest = JsonRequest(
            HttpMethod.Post,
            Prefix(terminalId) + "/operations/backups",
            cookie,
            new StartBackupV1("Full"));
        using var backupResponse = await client.SendAsync(backupRequest);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, backupResponse.StatusCode);
        Assert.Equal(
            "BACKUP_NOT_CONFIGURED",
            (await backupResponse.Content.ReadFromJsonAsync<KitchenOperationsErrorEnvelopeV1>())!.Error.Code);

        var printers = await GetAsync<PrinterV1[]>(
            client, Prefix(terminalId) + "/printers", cookie);
        Assert.Contains(printers!, printer => printer.Id == seed.PrinterId);
        var routes = await GetAsync<PrinterRouteV1[]>(
            client, Prefix(terminalId) + "/routes", cookie);
        Assert.Contains(routes!, route => route.Id == seed.RouteId);

        // V1-RMD-116: the audit trail crosses every module's aggregates
        // (void/comp/discount decisions included), so a plain authenticated
        // read (no permission at all) must not reach it.
        using var deniedAggregateRequest = Request(
            HttpMethod.Get,
            Prefix(terminalId) + $"/audit/aggregate/KitchenTicket/{seed.TicketId:D}",
            readOnlyCookie);
        using var deniedAggregate = await client.SendAsync(deniedAggregateRequest);
        Assert.Equal(HttpStatusCode.Forbidden, deniedAggregate.StatusCode);

        var audit = await GetAsync<AuditEventV1[]>(
            client, Prefix(terminalId) + $"/audit/aggregate/KitchenTicket/{seed.TicketId:D}", cookie);
        var auditEvent = Assert.Single(audit!);
        Assert.Equal("KitchenTicketTransitioned", auditEvent.EventName);
        var auditJson = await GetStringAsync(
            client, Prefix(terminalId) + $"/audit/aggregate/KitchenTicket/{seed.TicketId:D}", cookie);
        Assert.DoesNotContain("beforeStateJson", auditJson, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", auditJson, StringComparison.Ordinal);

        using var deniedCorrelationRequest = Request(
            HttpMethod.Get,
            Prefix(terminalId) + $"/audit/correlation/{auditEvent.CorrelationId}",
            readOnlyCookie);
        using var deniedCorrelation = await client.SendAsync(deniedCorrelationRequest);
        Assert.Equal(HttpStatusCode.Forbidden, deniedCorrelation.StatusCode);

        var byCorrelation = await GetAsync<AuditEventV1[]>(
            client, Prefix(terminalId) + $"/audit/correlation/{auditEvent.CorrelationId}", cookie);
        Assert.Contains(byCorrelation!, e => e.Id == auditEvent.Id);
    }

    /// <summary>
    /// V1-WTR-025's E2E audit (2026-09-12): PUT /routes/{routeId} could only
    /// ever edit a route that already existed - nothing anywhere could
    /// create the first one, so a category-level route (e.g. "the whole
    /// Izgara group goes to the grill printer") could never actually be
    /// configured through the API at all.
    /// </summary>
    [Fact]
    public async Task CreatingACategoryRouteSucceedsAndIsThenListedAndEditable()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(
            terminalId,
            [KitchenOperationsEndpoints.RoutingMutationPermission]);
        var readOnlyCookie = await _database.SeedSessionAsync(terminalId, []);
        var seed = await _database.SeedKitchenGraphAsync();
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var routeId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();

        using var deniedRequest = JsonRequest(
            HttpMethod.Post,
            $"{Prefix(terminalId)}/routes/{routeId:D}",
            readOnlyCookie,
            new UpdatePrinterRouteV1("Category", seed.PrinterId, CategoryId: categoryId));
        using var denied = await client.SendAsync(deniedRequest);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var created = await PostAsync<PrinterRouteV1>(
            client,
            $"{Prefix(terminalId)}/routes/{routeId:D}",
            cookie,
            new UpdatePrinterRouteV1("Category", seed.PrinterId, CategoryId: categoryId));
        Assert.Equal("Category", created.RouteLevel);
        Assert.Equal(categoryId, created.CategoryId);
        Assert.True(created.IsActive);

        var routes = await GetAsync<PrinterRouteV1[]>(
            client, Prefix(terminalId) + "/routes", cookie);
        Assert.Contains(routes!, route => route.Id == routeId && route.CategoryId == categoryId);

        // The same endpoint that created it can still edit it afterwards -
        // deactivating, same as PUT already could for a pre-seeded route.
        var deactivated = await PutAsync<PrinterRouteV1>(
            client,
            $"{Prefix(terminalId)}/routes/{routeId:D}",
            cookie,
            new UpdatePrinterRouteV1("Category", seed.PrinterId, CategoryId: categoryId, IsActive: false));
        Assert.False(deactivated.IsActive);
    }

    [Fact]
    public async Task APrinterCanBeCreatedWithItsConnectionSettingsAndProfileThenEditedAndRetriedSafely()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, [KitchenOperationsEndpoints.RoutingMutationPermission]);
        var readOnlyCookie = await _database.SeedSessionAsync(terminalId, []);
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var printerId = Guid.NewGuid();
        var path = $"{Prefix(terminalId)}/printers/{printerId:D}";
        var request = new CreatePrinterV1("Bar yazicisi", "bar", "192.168.1.50", 9100, "Bixolon");

        using var denied = await client.SendAsync(JsonRequest(HttpMethod.Post, path, readOnlyCookie, request));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var created = await PostAsync<PrinterV1>(client, path, cookie, request);
        Assert.Equal(("192.168.1.50", 9100, "Bixolon", true), (created.IpAddress, created.Port, created.Profile, created.IsActive));
        var listed = Assert.Single(await GetAsync<PrinterV1[]>(client, Prefix(terminalId) + "/printers", cookie), p => p.Id == printerId);
        Assert.Equal("Bixolon", listed.Profile);

        var replay = await PostAsync<PrinterV1>(client, path, cookie, request);
        Assert.Equal((created.Id, created.IpAddress, created.Port, created.Profile), (replay.Id, replay.IpAddress, replay.Port, replay.Profile));
        Assert.Equal(1, await _database.ScalarAsync<long>($"SELECT count(*) FROM kitchen.printers WHERE id = '{printerId:D}';"));
        foreach (var different in new[]
        {
            request with { Port = 9101 }, request with { Name = "Baska ad" }, request with { StationId = "baska" },
            request with { IpAddress = "192.168.1.51" }, request with { Profile = "Star" }, request with { Profile = null },
        })
        {
            using var conflict = await client.SendAsync(JsonRequest(HttpMethod.Post, path, cookie, different));
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        }

        var moved = await PutAsync<PrinterV1>(client, path, cookie, new UpdatePrinterV1("Bar yazicisi", "bar", true, "10.0.0.7", 9200, "Star"));
        Assert.Equal(("10.0.0.7", 9200, "Star"), (moved.IpAddress, moved.Port, moved.Profile));
        var renamed = await PutAsync<PrinterV1>(client, path, cookie, new UpdatePrinterV1("Bar 2", "bar", false));
        Assert.Equal(("10.0.0.7", 9200, "Star", false), (renamed.IpAddress, renamed.Port, renamed.Profile, renamed.IsActive));
        var cleared = await PutAsync<PrinterV1>(client, path, cookie, new UpdatePrinterV1("Bar 2", "bar", false, Profile: "Default"));
        Assert.Null(cleared.Profile);
        Assert.Equal(1, await _database.ScalarAsync<long>($"SELECT count(*) FROM kitchen.printers WHERE id = '{printerId:D}' AND profile IS NULL;"));
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("10.255.255.254")]
    [InlineData("172.16.0.5")]
    [InlineData("172.31.255.254")]
    [InlineData("192.168.0.1")]
    [InlineData("192.168.255.254")]
    [InlineData("host.docker.internal")]
    [InlineData("kasa-yazici.lan")]
    [InlineData("printer.local")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public async Task EveryPrivateNetworkRangeIsAcceptedAsAPrinterAddress(string ipAddress)
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, [KitchenOperationsEndpoints.RoutingMutationPermission]);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var created = await PostAsync<PrinterV1>(
            client, $"{Prefix(terminalId)}/printers/{Guid.NewGuid():D}", cookie, new CreatePrinterV1("Test " + ipAddress, "bar", ipAddress, 65535));

        Assert.Equal((ipAddress, 65535), (created.IpAddress, created.Port));
    }

    [Theory]
    [InlineData("8.8.8.8", 9100, "Epson")]
    [InlineData("localhost", 9100, "Epson")]
    [InlineData("kasa yazici", 9100, "Epson")]
    [InlineData("11.0.0.1", 9100, "Epson")]
    [InlineData("9.255.255.255", 9100, "Epson")]
    [InlineData("172.15.255.255", 9100, "Epson")]
    [InlineData("192.167.1.1", 9100, "Epson")]
    [InlineData("192.169.1.1", 9100, "Epson")]
    [InlineData("1.2.3.4.5", 9100, "Epson")]
    [InlineData("193.168.1.1", 9100, "Epson")]
    [InlineData("200.168.0.1", 9100, "Epson")]
    [InlineData("192.168.1.50", -1, "Epson")]
    [InlineData("192.168.1.50", 65536, "Epson")]
    [InlineData("127.0.0.1", 9100, "Epson")]
    [InlineData("169.254.169.254", 9100, "Epson")]
    [InlineData("172.32.0.1", 9100, "Epson")]
    [InlineData("0x7f.0.0.1", 9100, "Epson")]
    [InlineData("0x7f000001", 9100, "Epson")]
    [InlineData("127.1", 9100, "Epson")]
    [InlineData("10.1", 9100, "Epson")]
    [InlineData("::1", 9100, "Epson")]
    [InlineData("010.0.0.1", 9100, "Epson")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", 9100, "Epson")]
    [InlineData("", 9100, "Epson")]
    [InlineData("192.168.1.50", 0, "Epson")]
    [InlineData("192.168.1.50", 70000, "Epson")]
    [InlineData("192.168.1.50", 9100, "Zebra")]
    [InlineData("192.168.1.50", 9100, "epson")]
    public async Task APrinterWithAnAddressPortOrProfileThatCannotBeRightIsRejected(string ipAddress, int port, string profile)
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, [KitchenOperationsEndpoints.RoutingMutationPermission]);
        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var printerId = Guid.NewGuid();

        using var response = await client.SendAsync(JsonRequest(
            HttpMethod.Post, $"{Prefix(terminalId)}/printers/{printerId:D}", cookie,
            new CreatePrinterV1("Test", "bar", ipAddress, port, profile)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await _database.ScalarAsync<long>($"SELECT count(*) FROM kitchen.printers WHERE id = '{printerId:D}';"));
    }

    [Fact]
    public async Task AReprintIsSentWithTheTurkishTableOfThePrintersOwnProfile()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var received = new System.Collections.Concurrent.ConcurrentBag<byte[]>();
        using var acceptCts = new CancellationTokenSource();
        var acceptLoop = AcceptAllUntilCancelledAsync(listener, received, acceptCts.Token);
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, [KitchenOperationsEndpoints.ReprintPermission]);
        var seed = await _database.SeedKitchenGraphAsync(IPAddress.Loopback.ToString(), port);
        await _database.ExecuteAsync($"UPDATE kitchen.printers SET profile = 'Star' WHERE id = '{seed.PrinterId:D}';");
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        await PostAsync<PhysicalPrintDeliveryV1>(
            client, $"{Prefix(terminalId)}/deliveries/{seed.DeliveryId:D}/reprint-approval", cookie,
            new ReprintDecisionV1("Station checked; original ticket was not printed."));
        // The background dispatcher also sends the seeded pending job to this printer; both connections must carry the table.
        for (var waited = 0; received.Count < 2 && waited < 100; waited++)
            await Task.Delay(100);
        acceptCts.Cancel();
        await Task.WhenAny(acceptLoop);

        byte[] starTable = [0x1B, 0x1D, 0x74, 12];
        Assert.True(received.Count >= 2, $"expected the dispatch and the reprint connection, got {received.Count}");
        Assert.All(received, bytes => Assert.True(bytes.AsSpan().IndexOf(starTable) >= 0));
    }

    /// <summary>
    /// V1-KIT-008: suspending a product that was still on active sale
    /// (IsAvailable = true) is this task's "plan aykırı" rule, and must
    /// write an already-resolved, informational identity.authorization_grants
    /// row so a manager can find it later — deliberately not a live push
    /// (see the task's Goal), so this is checked against the table directly
    /// rather than any notification endpoint.
    /// </summary>
    [Fact]
    public async Task SuspendingAnAvailableProductRequiresTheSuspendPermissionAndRaisesAPlanConflictGrant()
    {
        var terminalId = Guid.NewGuid();
        var suspendCookie = await _database.SeedSessionAsync(
            terminalId, [KitchenOperationsEndpoints.AvailabilitySuspendPermission]);
        // V1-IAM-028: kitchen.advance is a real, separate grant from
        // kitchen.availability.suspend — a line-cook-only session must not
        // be able to 86 a product just because it can advance tickets.
        var advanceOnlyCookie = await _database.SeedSessionAsync(
            terminalId, [ApplicationPermissions.KitchenAdvance]);
        var productId = await SeedProductAsync(isAvailable: true);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var deniedRequest = Request(
            HttpMethod.Post, $"{Prefix(terminalId)}/products/{productId:D}/suspend", advanceOnlyCookie);
        using var denied = await client.SendAsync(deniedRequest);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        using var suspendRequest = Request(
            HttpMethod.Post, $"{Prefix(terminalId)}/products/{productId:D}/suspend", suspendCookie);
        using var response = await client.SendAsync(suspendRequest);
        Assert.True(
            response.IsSuccessStatusCode,
            $"POST suspend returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        var result = await response.Content.ReadFromJsonAsync<ProductAvailabilitySuspendedV1>();
        Assert.NotNull(result);
        Assert.Equal(productId, result!.ProductId);
        Assert.False(result.IsAvailable);
        Assert.True(result.PlanConflict);

        Assert.False(await _database.ScalarAsync<bool>(
            $"SELECT is_available FROM catalog.products WHERE product_id = '{productId:D}';"));
        Assert.Equal(
            1L,
            await _database.ScalarAsync<long>(
                $"""
                SELECT count(*) FROM identity.authorization_grants
                WHERE subject_type = 'product' AND subject_id = '{productId:D}'
                  AND permission_code = 'kitchen.availability.suspend'
                  AND reason_code = 'kitchen.availability.suspend.plan-conflict'
                  AND status = 'granted' AND policy_path = 'auto'
                  AND approver_user_id IS NULL AND resolved_at IS NOT NULL;
                """));
    }

    /// <summary>
    /// V1-KIT-008 scope item 4: an already-suspended product being 86'd
    /// again (idempotent retry, e.g. a double-tap) is not a plan conflict —
    /// only the first, genuinely-conflicting suspend raises a grant row.
    /// </summary>
    [Fact]
    public async Task SuspendingAnAlreadySuspendedProductIsIdempotentAndRaisesNoSecondGrant()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(
            terminalId, [KitchenOperationsEndpoints.AvailabilitySuspendPermission]);
        var productId = await SeedProductAsync(isAvailable: false);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var request = Request(
            HttpMethod.Post, $"{Prefix(terminalId)}/products/{productId:D}/suspend", cookie);
        using var response = await client.SendAsync(request);
        Assert.True(
            response.IsSuccessStatusCode,
            $"POST suspend returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        var result = await response.Content.ReadFromJsonAsync<ProductAvailabilitySuspendedV1>();
        Assert.NotNull(result);
        Assert.False(result!.IsAvailable);
        Assert.False(result.PlanConflict);

        Assert.Equal(
            0L,
            await _database.ScalarAsync<long>(
                $"SELECT count(*) FROM identity.authorization_grants WHERE subject_id = '{productId:D}';"));
    }

    [Fact]
    public async Task SuspendingAMissingProductReturnsNotFound()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(
            terminalId, [KitchenOperationsEndpoints.AvailabilitySuspendPermission]);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var request = Request(
            HttpMethod.Post, $"{Prefix(terminalId)}/products/{Guid.NewGuid():D}/suspend", cookie);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>
    /// V1-KIT-012: the table label is resolved fresh from orders.orders +
    /// table_mgmt.tables, not stored on kitchen.kitchen_tickets — this
    /// proves the list endpoint (batched resolver) actually returns it.
    /// </summary>
    [Fact]
    public async Task ActiveTicketsIncludeTheRealTableNumberWhenTheOrderHasATable()
    {
        var terminalId = Guid.NewGuid();
        var tableId = Guid.NewGuid();
        var (ticketId, _, stationId) = await _database.SeedTicketAwaitingPrintJobAsync(tableId, "Masa 7");
        var cookie = await _database.SeedSessionAsync(terminalId, [ApplicationPermissions.KitchenAdvance]);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var tickets = await GetAsync<KitchenTicketV1[]>(
            client, Prefix(terminalId) + $"/tickets?stationId={Uri.EscapeDataString(stationId)}", cookie);
        var ticket = Assert.Single(tickets!, t => t.Id == ticketId);
        Assert.Equal(tableId, ticket.TableId);
        Assert.Equal("Masa 7", ticket.TableNumber);
    }

    [Fact]
    public async Task TicketItemsCarryTheirOptionsAsAListThatKeepsACommaInsideOneName()
    {
        var terminalId = Guid.NewGuid();
        var (ticketId, _, stationId) = await _database.SeedTicketAwaitingPrintJobAsync();
        var orderItemId = await _database.ScalarAsync<Guid>(
            $"SELECT order_item_id FROM kitchen.kitchen_ticket_items WHERE ticket_id = '{ticketId:D}' LIMIT 1;");
        var groupId = Guid.NewGuid();
        await _database.ScalarAsync<string>(
            $"""
            INSERT INTO catalog.modifier_groups (modifier_group_id, code, name, selection_type) VALUES ('{groupId:D}', 'MOD{groupId.ToString("N")[..10]}', 'Ekstra', 2) RETURNING code;
            """);
        var cheese = Guid.NewGuid();
        var spicy = Guid.NewGuid();
        await _database.ScalarAsync<string>(
            $"""
            INSERT INTO catalog.modifiers (modifier_id, modifier_group_id, code, name, price_delta) VALUES
                ('{cheese:D}', '{groupId:D}', 'C{cheese.ToString("N")[..10]}', 'Peynir, çift', 5), ('{spicy:D}', '{groupId:D}', 'S{spicy.ToString("N")[..10]}', 'Az acılı', 0) RETURNING 'x';
            """);
        await _database.ScalarAsync<string>(
            $"""
            INSERT INTO orders.order_item_modifiers (order_item_modifier_id, order_item_id, modifier_id, modifier_name_snapshot, price_delta, quantity) VALUES
                (gen_random_uuid(), '{orderItemId:D}', '{cheese:D}', 'Peynir, çift', 5, 2), (gen_random_uuid(), '{orderItemId:D}', '{spicy:D}', 'Az acılı', 0, 1) RETURNING 'x';
            """);
        await _database.ScalarAsync<string>(
            $"UPDATE kitchen.kitchen_ticket_items SET modifiers_summary = '2× Peynir, çift, Az acılı' WHERE ticket_id = '{ticketId:D}' RETURNING 'x';");
        var secondOrderItem = Guid.NewGuid();
        await _database.ScalarAsync<string>(
            $"""
            INSERT INTO orders.order_items (
                order_item_id, order_id, product_id, product_name_snapshot, quantity, unit_price,
                tax_rate, net_amount, gross_amount, status, kitchen_state, portion_reservation_status, created_at, updated_at)
            SELECT '{secondOrderItem:D}', order_id, product_id, product_name_snapshot, quantity, unit_price,
                tax_rate, net_amount, gross_amount, status, kitchen_state, portion_reservation_status, now(), now()
            FROM orders.order_items WHERE order_item_id = '{orderItemId:D}' RETURNING 'x';
            """);
        await _database.ScalarAsync<string>(
            $"""
            INSERT INTO kitchen.kitchen_ticket_items (id, ticket_id, order_item_id, product_id, product_name_snapshot, quantity, status, row_version, created_at)
            SELECT gen_random_uuid(), ticket_id, '{secondOrderItem:D}', product_id, product_name_snapshot, quantity, 'Queued', 1, now()
            FROM kitchen.kitchen_ticket_items WHERE order_item_id = '{orderItemId:D}' RETURNING 'x';
            """);
        await _database.ScalarAsync<string>(
            $"""
            INSERT INTO orders.order_item_modifiers (order_item_modifier_id, order_item_id, modifier_id, modifier_name_snapshot, price_delta, quantity)
            VALUES (gen_random_uuid(), '{secondOrderItem:D}', '{spicy:D}', 'Az acılı', 0, 1) RETURNING 'x';
            """);
        var cookie = await _database.SeedSessionAsync(terminalId, [ApplicationPermissions.KitchenAdvance]);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var board = await GetAsync<KitchenTicketV1[]>(client, Prefix(terminalId) + $"/tickets?stationId={Uri.EscapeDataString(stationId)}", cookie);
        var single = await GetAsync<KitchenTicketV1>(client, Prefix(terminalId) + $"/tickets/{ticketId:D}", cookie);
        var rowVersion = single!.RowVersion;
        var transitioned = await PostAsync<KitchenTicketV1>(
            client, Prefix(terminalId) + $"/tickets/{ticketId:D}/transition", cookie, new TransitionKitchenTicketV1("Accepted", rowVersion));

        foreach (var items in new[] { Assert.Single(board!, t => t.Id == ticketId).Items, single.Items, transitioned!.Items })
        {
            Assert.Equal(["Az acılı", "2× Peynir, çift"], Assert.Single(items, i => i.OrderItemId == orderItemId).ModifierNames);
            Assert.Equal(["Az acılı"], Assert.Single(items, i => i.OrderItemId == secondOrderItem).ModifierNames);
        }
        Assert.Equal("2× Peynir, çift, Az acılı", Assert.Single(single.Items, i => i.OrderItemId == orderItemId).Modifiers);
    }

    [Fact]
    public async Task ATicketItemWithoutOptionsHasNoOptionList()
    {
        var terminalId = Guid.NewGuid();
        var (ticketId, _, stationId) = await _database.SeedTicketAwaitingPrintJobAsync();
        var cookie = await _database.SeedSessionAsync(terminalId, [ApplicationPermissions.KitchenAdvance]);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var board = await GetAsync<JsonElement>(client, Prefix(terminalId) + $"/tickets?stationId={Uri.EscapeDataString(stationId)}", cookie);

        var ticket = Assert.Single(board.EnumerateArray(), t => t.GetProperty("id").GetGuid() == ticketId);
        Assert.False(Assert.Single(ticket.GetProperty("items").EnumerateArray()).TryGetProperty("modifierNames", out _));
    }

    /// <summary>
    /// V1-RMD-1054: one station-wide read returns only Failed/DeadLetter jobs of the station's open tickets;
    /// pending jobs and another station's failures stay out, and a session is still required.
    /// </summary>
    [Fact]
    public async Task FailedPrintJobsOfAStationComeFromOneReadAndStayInsideThatStation()
    {
        var terminalId = Guid.NewGuid();
        var seed = await _database.SeedKitchenGraphAsync();
        var (otherTicketId, otherPrinterId, otherStationId) = await _database.SeedTicketAwaitingPrintJobAsync();
        var deadJobId = Guid.NewGuid();
        var otherFailedId = Guid.NewGuid();
        var cancelledTicketId = Guid.NewGuid();
        await using (var command = _database.DataSource.CreateCommand(
            $"""
            INSERT INTO kitchen.print_jobs (id, ticket_id, printer_id, idempotency_key, payload, status, attempt_count, max_attempts, row_version, created_at)
            VALUES ('{deadJobId:D}', '{seed.TicketId:D}', '{seed.PrinterId:D}', 'dead-{deadJobId:N}', 'x', 'DeadLetter', 5, 5, 1, now()),
                   ('{otherFailedId:D}', '{otherTicketId:D}', '{otherPrinterId:D}', 'other-{otherFailedId:N}', 'x', 'Failed', 1, 5, 1, now());
            UPDATE kitchen.print_jobs SET next_attempt_at = now() + interval '1 day' WHERE id = '{otherFailedId:D}';
            INSERT INTO kitchen.kitchen_tickets (id, order_id, ticket_number, station_id, status, row_version, created_at)
            VALUES ('{cancelledTicketId:D}', '{seed.OrderId:D}', 'KT-{cancelledTicketId:N}', 'hot-line', 'Cancelled', 1, now());
            INSERT INTO kitchen.print_jobs (id, ticket_id, printer_id, idempotency_key, payload, status, attempt_count, max_attempts, next_attempt_at, row_version, created_at)
            VALUES ('{Guid.NewGuid():D}', '{cancelledTicketId:D}', '{seed.PrinterId:D}', 'cancelled-{Guid.NewGuid():N}', 'x', 'Failed', 1, 5, now() + interval '1 day', 1, now());
            UPDATE kitchen.print_jobs SET status = 'Failed', attempt_count = 1, next_attempt_at = now() + interval '1 day' WHERE id = '{seed.PrintJobId:D}';
            INSERT INTO kitchen.print_jobs (id, ticket_id, printer_id, idempotency_key, payload, status, attempt_count, max_attempts, next_attempt_at, row_version, created_at)
            VALUES ('{Guid.NewGuid():D}', '{seed.TicketId:D}', '{seed.PrinterId:D}', 'pending-{Guid.NewGuid():N}', 'x', 'Pending', 0, 5, now() + interval '1 day', 1, now()),
                   ('{Guid.NewGuid():D}', '{seed.TicketId:D}', '{seed.PrinterId:D}', 'printed-{Guid.NewGuid():N}', 'x', 'Printed', 1, 5, NULL, 1, now());
            """))
            await command.ExecuteNonQueryAsync();
        var cookie = await _database.SeedSessionAsync(terminalId, []);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var anonymous = await client.GetAsync(Prefix(terminalId) + "/print-jobs/failed?stationId=hot-line");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var jobs = await GetAsync<PrintJobV1[]>(client, Prefix(terminalId) + "/print-jobs/failed?stationId=hot-line", cookie);
        Assert.Equal(
            new[] { seed.PrintJobId, deadJobId }.OrderBy(id => id),
            jobs!.Select(job => job.Id).OrderBy(id => id));
        Assert.All(jobs, job => Assert.Equal(seed.TicketId, job.TicketId));

        var other = await GetAsync<PrintJobV1[]>(
            client, Prefix(terminalId) + $"/print-jobs/failed?stationId={Uri.EscapeDataString(otherStationId)}", cookie);
        Assert.Equal(otherFailedId, Assert.Single(other!).Id);

        using var missingStation = await client.SendAsync(Request(HttpMethod.Get, Prefix(terminalId) + "/print-jobs/failed", cookie));
        Assert.Equal(HttpStatusCode.BadRequest, missingStation.StatusCode);
    }

    /// <summary>
    /// V1-RMD-1080: the station-wide failed-job read refuses an expired cashier session, a session bound to
    /// another terminal (401) and a customer-display session (403).
    /// </summary>
    [Fact]
    public async Task FailedPrintJobsRefuseExpiredOtherTerminalAndDisplaySessions()
    {
        var terminalId = Guid.NewGuid();
        var expiredCookie = await _database.SeedSessionAsync(terminalId, [], expired: true);
        var otherTerminalCookie = await _database.SeedSessionAsync(Guid.NewGuid(), []);
        var (displayToken, displayHash) = ALKAROS.Host.DualScreen.DualScreenToken.Create("kitchen-test-");
        await using (var command = _database.DataSource.CreateCommand(
            """
            INSERT INTO customer_display.terminals (terminal_id, active_order_id, row_version, created_at, updated_at)
            VALUES (@terminal_id, NULL, 1, now(), now());
            INSERT INTO customer_display.display_sessions (session_id, display_id, terminal_id, token_hash, created_at, expires_at)
            VALUES (gen_random_uuid(), gen_random_uuid(), @terminal_id, @token_hash, now(), now() + interval '1 hour');
            """))
        {
            command.Parameters.AddWithValue("terminal_id", terminalId);
            command.Parameters.AddWithValue("token_hash", displayHash);
            await command.ExecuteNonQueryAsync();
        }

        await using var app = await StartAsync();
        using var client = CreateClient(app);
        var path = Prefix(terminalId) + "/print-jobs/failed?stationId=hot-line";

        foreach (var cookie in new[] { expiredCookie, otherTerminalCookie })
        {
            using var refused = await client.SendAsync(Request(HttpMethod.Get, path, cookie));
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        }

        using var display = await client.SendAsync(
            Request(HttpMethod.Get, path, $"{ALKAROS.Host.DualScreen.DualScreenApplication.DisplayCookieName}={displayToken}"));
        Assert.Equal(HttpStatusCode.Forbidden, display.StatusCode);
    }

    /// <summary>
    /// V1-RMD-1080: the failed-job read caps at the 500 newest jobs; the oldest one beyond the cap is left out.
    /// </summary>
    [Fact]
    public async Task FailedPrintJobsReadReturnsTheNewestFiveHundredAndDropsTheOldest()
    {
        var terminalId = Guid.NewGuid();
        var seed = await _database.SeedKitchenGraphAsync();
        var oldestId = Guid.NewGuid();
        await using (var command = _database.DataSource.CreateCommand(
            $"""
            INSERT INTO kitchen.print_jobs (id, ticket_id, printer_id, idempotency_key, payload, status, attempt_count, max_attempts, next_attempt_at, row_version, created_at)
            SELECT gen_random_uuid(), '{seed.TicketId:D}', '{seed.PrinterId:D}', 'cap-' || n, 'x', 'Failed', 1, 5, now() + interval '1 day', 1,
                   now() - n * interval '1 second'
            FROM generate_series(1, 500) AS n;
            INSERT INTO kitchen.print_jobs (id, ticket_id, printer_id, idempotency_key, payload, status, attempt_count, max_attempts, next_attempt_at, row_version, created_at)
            VALUES ('{oldestId:D}', '{seed.TicketId:D}', '{seed.PrinterId:D}', 'cap-oldest', 'x', 'Failed', 1, 5, now() + interval '1 day', 1,
                    now() - interval '1 hour');
            """))
            await command.ExecuteNonQueryAsync();
        var cookie = await _database.SeedSessionAsync(terminalId, []);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var jobs = await GetAsync<PrintJobV1[]>(client, Prefix(terminalId) + "/print-jobs/failed?stationId=hot-line", cookie);

        Assert.Equal(500, jobs!.Length);
        Assert.DoesNotContain(jobs, job => job.Id == oldestId);
    }

    /// <summary>
    /// V1-KIT-012: a table-less order (takeaway/bar tab — SeedKitchenGraphAsync
    /// never sets orders.orders.table_id) must not fabricate a table label.
    /// </summary>
    [Fact]
    public async Task ActiveTicketsHaveNullTableFieldsForATableLessOrder()
    {
        var terminalId = Guid.NewGuid();
        var seed = await _database.SeedKitchenGraphAsync();
        var cookie = await _database.SeedSessionAsync(terminalId, [ApplicationPermissions.KitchenAdvance]);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var tickets = await GetAsync<KitchenTicketV1[]>(
            client, Prefix(terminalId) + "/tickets?stationId=hot-line", cookie);
        var ticket = Assert.Single(tickets!, t => t.Id == seed.TicketId);
        Assert.Null(ticket.TableId);
        Assert.Null(ticket.TableNumber);
    }

    /// <summary>
    /// V1-KIT-012: the single-ticket GET and the transition endpoint's
    /// canonical response are separate code paths from the list endpoint —
    /// this proves both are wired, not just GetActiveTicketsAsync.
    /// </summary>
    [Fact]
    public async Task SingleTicketGetAndTransitionResponsesBothIncludeTheTableLabel()
    {
        var terminalId = Guid.NewGuid();
        var tableId = Guid.NewGuid();
        var (ticketId, _, _) = await _database.SeedTicketAwaitingPrintJobAsync(tableId, "Masa 12");
        var cookie = await _database.SeedSessionAsync(terminalId, [ApplicationPermissions.KitchenAdvance]);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var fetched = await GetAsync<KitchenTicketV1>(client, Prefix(terminalId) + $"/tickets/{ticketId:D}", cookie);
        Assert.Equal(tableId, fetched.TableId);
        Assert.Equal("Masa 12", fetched.TableNumber);

        var item = Assert.Single(fetched.Items);
        var transitioned = await PostAsync<KitchenTicketV1>(
            client,
            $"{Prefix(terminalId)}/tickets/{ticketId:D}/items/{item.Id:D}/transition",
            cookie,
            new TransitionKitchenItemV1("Preparing", fetched.RowVersion, item.RowVersion));
        Assert.Equal(tableId, transitioned.TableId);
        Assert.Equal("Masa 12", transitioned.TableNumber);
    }

    /// <summary>
    /// V1-KIT-014: proves the report's mean/median actually diverge and are
    /// computed correctly from real rows — 5/10/30 minute tickets give a
    /// mean of 15 but a median of 10; a report that only ever returned the
    /// mean twice would still pass a test that checked just one of them.
    /// </summary>
    [Fact]
    public async Task PerformanceReportComputesMeanMedianAndTargetOverrunPerStation()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, [ApplicationPermissions.ReportsView]);
        var windowStart = new DateTimeOffset(2026, 9, 14, 8, 0, 0, TimeSpan.Zero);
        await SeedCompletedTicketAsync("hot-line", windowStart.AddMinutes(0), TimeSpan.FromMinutes(5));
        await SeedCompletedTicketAsync("hot-line", windowStart.AddMinutes(20), TimeSpan.FromMinutes(10));
        await SeedCompletedTicketAsync("hot-line", windowStart.AddMinutes(40), TimeSpan.FromMinutes(30));
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var report = await GetAsync<KitchenPerformanceReportV1>(
            client,
            Prefix(terminalId) + $"/operations/performance-report?from={Uri.EscapeDataString(windowStart.ToString("O"))}&to={Uri.EscapeDataString(windowStart.AddHours(2).ToString("O"))}",
            cookie);
        var station = Assert.Single(report!.Stations);
        Assert.Equal("hot-line", station.StationId);
        Assert.Equal(3, station.CompletedTicketCount);
        Assert.Equal(15.0, station.AverageMinutes, precision: 3);
        Assert.Equal(10.0, station.MedianMinutes, precision: 3);
        Assert.Equal(15, station.TargetMinutes);
        // Only the 30-minute ticket busts the 15-minute target: 1/3.
        Assert.Equal(100.0 / 3.0, station.TargetOverrunPercentage, precision: 3);
    }

    [Fact]
    public async Task PerformanceReportGroupsCompletedTicketsByHour()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, [ApplicationPermissions.ReportsView]);
        var windowStart = new DateTimeOffset(2026, 9, 14, 8, 0, 0, TimeSpan.Zero);
        await SeedCompletedTicketAsync("hot-line", windowStart.AddMinutes(5), TimeSpan.FromMinutes(5));
        await SeedCompletedTicketAsync("hot-line", windowStart.AddMinutes(50), TimeSpan.FromMinutes(5));
        await SeedCompletedTicketAsync("hot-line", windowStart.AddHours(1).AddMinutes(10), TimeSpan.FromMinutes(5));
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var report = await GetAsync<KitchenPerformanceReportV1>(
            client,
            Prefix(terminalId) + $"/operations/performance-report?from={Uri.EscapeDataString(windowStart.ToString("O"))}&to={Uri.EscapeDataString(windowStart.AddHours(3).ToString("O"))}",
            cookie);
        Assert.Equal(2, report!.HourlyVolume.Count);
        Assert.Equal(2, report.HourlyVolume.Single(hour => hour.HourStart == windowStart).CompletedTicketCount);
        Assert.Equal(1, report.HourlyVolume.Single(hour => hour.HourStart == windowStart.AddHours(1)).CompletedTicketCount);
    }

    [Fact]
    public async Task PerformanceReportRequiresReportsViewNotJustAnyCashierSession()
    {
        var terminalId = Guid.NewGuid();
        var readOnlyCookie = await _database.SeedSessionAsync(terminalId, []);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        var now = DateTimeOffset.UtcNow;
        using var request = Request(
            HttpMethod.Get,
            Prefix(terminalId) + $"/operations/performance-report?from={Uri.EscapeDataString(now.AddHours(-1).ToString("O"))}&to={Uri.EscapeDataString(now.ToString("O"))}",
            readOnlyCookie);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PerformanceReportRejectsAMissingFromOrTo()
    {
        var terminalId = Guid.NewGuid();
        var cookie = await _database.SeedSessionAsync(terminalId, [ApplicationPermissions.ReportsView]);
        await using var app = await StartAsync();
        using var client = CreateClient(app);

        using var request = Request(
            HttpMethod.Get, Prefix(terminalId) + "/operations/performance-report?from=2026-09-14T00:00:00Z", cookie);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task CompletedTicketTimingIndexExistsForTheReportsRangeQuery()
    {
        // V1-RMD-224: found by an independent audit (2026-09-16) -
        // GetCompletedTicketTimingsAsync's WHERE created_at range + ready_at
        // IS NOT NULL filter was unsupported by kitchen_tickets' two
        // existing indexes (order_id; station_id, status), forcing a full
        // sequential scan as the table accumulates months of tickets.
        var indexExists = await _database.ScalarAsync<bool>(
            """
            SELECT EXISTS (
                SELECT 1 FROM pg_indexes
                WHERE schemaname = 'kitchen'
                  AND tablename = 'kitchen_tickets'
                  AND indexname = 'ix_kitchen_tickets_completed_timing'
            );
            """);
        Assert.True(indexExists, "ix_kitchen_tickets_completed_timing must exist on kitchen.kitchen_tickets.");
    }

    private async Task SeedCompletedTicketAsync(string stationId, DateTimeOffset createdAt, TimeSpan duration)
    {
        var orderId = Guid.NewGuid();
        var ticketId = Guid.NewGuid();
        await using var command = _database.DataSource.CreateCommand(
            $"""
            INSERT INTO orders.orders (
                order_id, source, status, confirmation_status, order_number, created_at, updated_at)
            VALUES ('{orderId:D}', 'Cashier', 'Submitted', 'NotRequired', 'ORD-{orderId:N}', '{createdAt:O}', '{createdAt:O}');

            INSERT INTO kitchen.kitchen_tickets (
                id, order_id, ticket_number, station_id, status, row_version, created_at, ready_at)
            VALUES ('{ticketId:D}', '{orderId:D}', 'KT-{ticketId:N}', '{stationId}', 'Ready', 1, '{createdAt:O}', '{(createdAt + duration):O}');
            """);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<Guid> SeedProductAsync(bool isAvailable)
    {
        var productId = Guid.NewGuid();
        await using var command = _database.DataSource.CreateCommand(
            $"""
            INSERT INTO catalog.products (product_id, sku, name, product_type, stock_mode, current_price, is_available)
            VALUES ('{productId:D}', 'SKU-{productId:N}', '86 test product', 1, 1, 30.00, {(isAvailable ? "TRUE" : "FALSE")});
            """);
        await command.ExecuteNonQueryAsync();
        return productId;
    }

    private async Task<WebApplication> StartAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(_database.DataSource);
        builder.Services.AddKitchenOperationsExperience();
        var app = builder.Build();
        app.MapKitchenOperationsApi();
        await app.StartAsync();
        return app;
    }

    private static async Task<TResponse> PostAsync<TResponse>(
        HttpClient client,
        string path,
        string cookie,
        object body)
    {
        using var request = JsonRequest(HttpMethod.Post, path, cookie, body);
        using var response = await client.SendAsync(request);
        Assert.True(
            response.IsSuccessStatusCode,
            $"POST {path} returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<TResponse>())!;
    }

    private static async Task<TResponse> PutAsync<TResponse>(
        HttpClient client,
        string path,
        string cookie,
        object body)
    {
        using var request = JsonRequest(HttpMethod.Put, path, cookie, body);
        using var response = await client.SendAsync(request);
        Assert.True(
            response.IsSuccessStatusCode,
            $"PUT {path} returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<TResponse>())!;
    }

    private static async Task<TResponse> GetAsync<TResponse>(
        HttpClient client,
        string path,
        string cookie)
    {
        using var request = Request(HttpMethod.Get, path, cookie);
        using var response = await client.SendAsync(request);
        Assert.True(
            response.IsSuccessStatusCode,
            $"GET {path} returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<TResponse>())!;
    }

    private static async Task<string> GetStringAsync(
        HttpClient client,
        string path,
        string cookie)
    {
        using var request = Request(HttpMethod.Get, path, cookie);
        using var response = await client.SendAsync(request);
        Assert.True(
            response.IsSuccessStatusCode,
            $"GET {path} returned {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadAsStringAsync();
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string cookie)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.TryAddWithoutValidation("Cookie", cookie);
        return request;
    }

    private static HttpRequestMessage JsonRequest(
        HttpMethod method,
        string path,
        string cookie,
        object body)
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

    private static string Prefix(Guid terminalId)
        => $"/api/v1/terminals/{terminalId:D}/kitchen-operations";
}

[CollectionDefinition("Kitchen operations PostgreSQL HTTP", DisableParallelization = true)]
public sealed class KitchenOperationsPostgresqlDefinition;
