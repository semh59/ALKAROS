using System.Net;
using System.Net.Sockets;
using ALKAROS.Audit.EventStore;
using ALKAROS.Host.DualScreen;
using ALKAROS.Host.Experience.Catalog;
using ALKAROS.Host.Experience.WaiterNotifications;
using ALKAROS.Host.Experience.WebPush;
using ALKAROS.Identity.Authorization.Grants;
using ALKAROS.Kitchen.OrderItemStateSync;
using ALKAROS.Kitchen.PhysicalPrintRecovery;
using ALKAROS.Kitchen.PrintQueue;
using ALKAROS.Kitchen.Routing;
using ALKAROS.Kitchen.TicketLifecycle;
using ALKAROS.Messaging;
using ALKAROS.Operations.BackupHealth;
using ALKAROS.Orders.OrderAggregate;
using ALKAROS.Settings.KitchenDenseModeThreshold;
using ALKAROS.Settings.KitchenLiveSync;
using ALKAROS.Settings.TypedSettings;
using Microsoft.AspNetCore.SignalR;
using Npgsql;
using NpgsqlTypes;

namespace ALKAROS.Host.Experience.KitchenOperations;

public sealed class KitchenOperationsStore
{
    private readonly IKitchenTicketRepository _tickets;
    private readonly IPrinterRepository _printers;
    private readonly IPrinterRouteRepository _routes;
    private readonly IPrintQueueRepository _printJobs;
    private readonly IPhysicalPrintRecoveryRepository _deliveries;
    private readonly IBackupHealthService _backupHealth;
    private readonly IAuditEventStore _audit;
    private readonly ISettingsService _settings;
    private readonly IOrderRepository _orders;
    private readonly IHubContext<WaiterOrderStatusHub> _waiterHub;
    private readonly WaiterPresenceTracker _waiterPresence;
    private readonly WebPushDispatchService? _push;
    private readonly NpgsqlDataSource _dataSource;
    private readonly CatalogManagementStore _catalog;
    private readonly IAuthorizationGrantRepository _grants;
    private readonly IPhysicalPrintRecoveryService _recovery;
    private readonly IPrinterTransport _printerTransport;

    public KitchenOperationsStore(
        IKitchenTicketRepository tickets,
        IPrinterRepository printers,
        IPrinterRouteRepository routes,
        IPrintQueueRepository printJobs,
        IPhysicalPrintRecoveryRepository deliveries,
        IBackupHealthService backupHealth,
        IAuditEventStore audit,
        ISettingsService settings,
        IOrderRepository orders,
        IHubContext<WaiterOrderStatusHub> waiterHub,
        WaiterPresenceTracker waiterPresence,
        NpgsqlDataSource dataSource,
        CatalogManagementStore catalog,
        IAuthorizationGrantRepository grants,
        IPhysicalPrintRecoveryService recovery,
        IPrinterTransport printerTransport,
        WebPushDispatchService? push = null)
    {
        _tickets = tickets ?? throw new ArgumentNullException(nameof(tickets));
        _printers = printers ?? throw new ArgumentNullException(nameof(printers));
        _routes = routes ?? throw new ArgumentNullException(nameof(routes));
        _printJobs = printJobs ?? throw new ArgumentNullException(nameof(printJobs));
        _deliveries = deliveries ?? throw new ArgumentNullException(nameof(deliveries));
        _backupHealth = backupHealth ?? throw new ArgumentNullException(nameof(backupHealth));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        // V1-KIT-005: publishes the item's new state for Orders to mirror,
        // gated by kitchen.live_sync_enabled (V1-SET-002, default off).
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        // V1-WTR-009: broadcasts "ready" to every connected waiter device,
        // same gate.
        _orders = orders ?? throw new ArgumentNullException(nameof(orders));
        _waiterHub = waiterHub ?? throw new ArgumentNullException(nameof(waiterHub));
        // V1-RMD-203: lets the "ready" push decide per-channel whether the
        // order's ServingUserId is actually reachable before targeting it.
        _waiterPresence = waiterPresence ?? throw new ArgumentNullException(nameof(waiterPresence));
        // V1-WTR-011: the same "ready" announcement, for a device whose app is
        // closed. Optional so the standalone KitchenOperations test harness
        // keeps constructing this store without a push stack — the same shape
        // NfcOrderingStore already uses for IPendingOrderAnnouncer.
        _push = push;
        // V1-KIT-008: SuspendProductAvailabilityAsync reads catalog.products
        // directly (same precedent as KitchenOrderSubmissionDispatcher's own
        // age-restriction/category lookups — V1-RMD-137/V1-KIT-006) rather
        // than adding a new cross-module port, and reuses Catalog's own
        // write path (CatalogManagementStore) instead of touching
        // Product.cs/PostgresProductRepository at all.
        _dataSource = dataSource ?? throw new ArgumentNullException(nameof(dataSource));
        _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        _grants = grants ?? throw new ArgumentNullException(nameof(grants));
        // V1-RMD-339 (independent 2026-09-26 audit, orta seviye bulgu): ApproveReprintAsync/
        // RejectReprintAsync used to duplicate IPhysicalPrintRecoveryService's own domain
        // transitions directly against _deliveries instead of calling the service - and nothing
        // anywhere ever called ExecuteApprovedReprintAsync, so an approved reprint had no way to
        // actually reach the printer. See ApproveReprintAsync's own doc comment.
        _recovery = recovery ?? throw new ArgumentNullException(nameof(recovery));
        _printerTransport = printerTransport ?? throw new ArgumentNullException(nameof(printerTransport));
    }

    public async Task<IReadOnlyList<KitchenTicketV1>> GetActiveTicketsAsync(
        string stationId,
        CancellationToken cancellationToken)
    {
        var normalizedStation = RequireText(stationId, 100, nameof(stationId));
        var tickets = await GetBoardTicketsAsync(normalizedStation, cancellationToken);
        // V1-KIT-012: one batched query for every distinct order on this
        // station's board, not one query per ticket — several tickets
        // (different stations) can share the same orderId.
        var labels = await ResolveTableLabelsAsync(
            tickets.Select(ticket => ticket.OrderId).ToArray(), cancellationToken);
        var optionNames = await ResolveOptionNamesAsync(tickets, cancellationToken);
        return tickets.Select(ticket => ToDto(ticket, ResolveLabel(labels, ticket.OrderId), optionNames)).ToArray();
    }

    public async Task<KitchenTicketV1> GetTicketAsync(Guid ticketId, CancellationToken cancellationToken)
    {
        EnsureId(ticketId, nameof(ticketId));
        var ticket = await _tickets.GetByIdAsync(ticketId, cancellationToken)
            ?? throw new KitchenOperationsNotFoundException("Kitchen ticket was not found.");
        return await ToTicketDtoAsync(ticket, cancellationToken);
    }

    public async Task<KitchenTicketV1> TransitionTicketAsync(
        Guid ticketId,
        TransitionKitchenTicketV1 request,
        CancellationToken cancellationToken)
    {
        EnsureId(ticketId, nameof(ticketId));
        ArgumentNullException.ThrowIfNull(request);
        EnsureVersion(request.ExpectedRowVersion, nameof(request.ExpectedRowVersion));
        var target = ParseEnum<KitchenTicketState>(request.TargetState, nameof(request.TargetState));
        var ticket = await _tickets.GetByIdAsync(ticketId, cancellationToken)
            ?? throw new KitchenOperationsNotFoundException("Kitchen ticket was not found.");
        EnsureVersion(ticket.RowVersion, request.ExpectedRowVersion, "kitchen ticket");

        if (ticket.Status == target)
        {
            return await ToTicketDtoAsync(ticket, cancellationToken);
        }

        // V1-RMD-158: InvalidKitchenTransitionException comes from
        // ticket.TransitionTo itself, above SaveAsync, and means the target
        // state is unreachable from the current one (e.g. Ready -> Accepted)
        // — a domain rule violation, not a race. It used to be caught here
        // and rethrown as KitchenOperationsConcurrencyException, which told
        // the client "someone else changed this, re-fetch and retry" even
        // though a retry can never succeed: the transition is simply
        // illegal. The endpoint filter already has its own correct mapping
        // for InvalidKitchenTransitionException (DOMAIN_CONFLICT, distinct
        // from CONCURRENT_MODIFICATION) — letting it propagate reaches that
        // mapping instead of being masked here.
        KitchenTicket transitioned;
        try
        {
            transitioned = ticket.TransitionTo(target, NormalizeReason(request.Reason));
            await _tickets.SaveAsync(transitioned, request.ExpectedRowVersion, cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            await ThrowConcurrencyOrNotFoundAsync(ticketId, request.ExpectedRowVersion, exception, cancellationToken);
            throw;
        }

        var canonical = await _tickets.GetByIdAsync(ticketId, cancellationToken)
            ?? throw new KitchenOperationsNotFoundException("Kitchen ticket was not found after transition.");
        return await ToTicketDtoAsync(canonical, cancellationToken);
    }

    public async Task<KitchenTicketV1> TransitionItemAsync(
        Guid ticketId,
        Guid itemId,
        TransitionKitchenItemV1 request,
        CancellationToken cancellationToken)
    {
        EnsureId(ticketId, nameof(ticketId));
        EnsureId(itemId, nameof(itemId));
        ArgumentNullException.ThrowIfNull(request);
        EnsureVersion(request.ExpectedTicketRowVersion, nameof(request.ExpectedTicketRowVersion));
        EnsureVersion(request.ExpectedItemRowVersion, nameof(request.ExpectedItemRowVersion));
        var target = ParseEnum<KitchenTicketItemState>(request.TargetState, nameof(request.TargetState));
        var ticket = await _tickets.GetByIdAsync(ticketId, cancellationToken)
            ?? throw new KitchenOperationsNotFoundException("Kitchen ticket was not found.");
        EnsureVersion(ticket.RowVersion, request.ExpectedTicketRowVersion, "kitchen ticket");
        var item = ticket.Items.FirstOrDefault(value => value.Id == itemId)
            ?? throw new KitchenOperationsNotFoundException("Kitchen ticket item was not found.");
        EnsureVersion(item.RowVersion, request.ExpectedItemRowVersion, "kitchen ticket item");

        try
        {
            var transitioned = ticket.UpdateItemStatus(itemId, target, NormalizeReason(request.Reason));
            var transitionedItem = transitioned.Items.First(value => value.Id == itemId);
            var liveSyncEnabled = await SaveItemChangeAsync(
                transitioned, request.ExpectedTicketRowVersion, transitionedItem, cancellationToken);
            if (liveSyncEnabled && transitionedItem.Status == KitchenTicketItemState.Ready)
                await NotifyWaitersItemIsReadyAsync(transitioned.OrderId, transitionedItem, cancellationToken);
            var canonical = await _tickets.GetByIdAsync(ticketId, cancellationToken)
                ?? throw new KitchenOperationsNotFoundException("Kitchen ticket was not found after transition.");
            return await ToTicketDtoAsync(canonical, cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            await ThrowConcurrencyOrNotFoundAsync(ticketId, request.ExpectedTicketRowVersion, exception, cancellationToken);
            throw;
        }
    }

    /// <summary>
    /// V1-KIT-009: reverses an item's most recent transition within its
    /// short undo window. Reuses exactly the same post-save path
    /// (state-sync publish + ready notification) as
    /// <see cref="TransitionItemAsync"/> — the reverted status is
    /// published like any other status, and if undoing Served back to
    /// Ready lands the item on Ready again, the waiter is re-notified the
    /// same way a fresh Ready transition would (correct: it really is
    /// ready again).
    /// </summary>
    public async Task<KitchenTicketV1> UndoItemAsync(
        Guid ticketId,
        Guid itemId,
        UndoKitchenItemV1 request,
        CancellationToken cancellationToken)
    {
        EnsureId(ticketId, nameof(ticketId));
        EnsureId(itemId, nameof(itemId));
        ArgumentNullException.ThrowIfNull(request);
        EnsureVersion(request.ExpectedTicketRowVersion, nameof(request.ExpectedTicketRowVersion));
        EnsureVersion(request.ExpectedItemRowVersion, nameof(request.ExpectedItemRowVersion));
        var ticket = await _tickets.GetByIdAsync(ticketId, cancellationToken)
            ?? throw new KitchenOperationsNotFoundException("Kitchen ticket was not found.");
        EnsureVersion(ticket.RowVersion, request.ExpectedTicketRowVersion, "kitchen ticket");
        var item = ticket.Items.FirstOrDefault(value => value.Id == itemId)
            ?? throw new KitchenOperationsNotFoundException("Kitchen ticket item was not found.");
        EnsureVersion(item.RowVersion, request.ExpectedItemRowVersion, "kitchen ticket item");

        try
        {
            var undone = ticket.UndoItemStatus(itemId);
            var undoneItem = undone.Items.First(value => value.Id == itemId);
            var liveSyncEnabled = await SaveItemChangeAsync(
                undone, request.ExpectedTicketRowVersion, undoneItem, cancellationToken);
            if (liveSyncEnabled && undoneItem.Status == KitchenTicketItemState.Ready)
                await NotifyWaitersItemIsReadyAsync(undone.OrderId, undoneItem, cancellationToken);
            var canonical = await _tickets.GetByIdAsync(ticketId, cancellationToken)
                ?? throw new KitchenOperationsNotFoundException("Kitchen ticket was not found after undo.");
            return await ToTicketDtoAsync(canonical, cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            await ThrowConcurrencyOrNotFoundAsync(ticketId, request.ExpectedTicketRowVersion, exception, cancellationToken);
            throw;
        }
    }

    /// <summary>
    /// Saves the ticket and queues the item's state event in one transaction, so a failure of either leaves
    /// neither behind.
    /// </summary>
    /// <returns>Whether live sync is on (the caller notifies waiters only then).</returns>
    private async Task<bool> SaveItemChangeAsync(
        KitchenTicket ticket, long expectedRowVersion, KitchenTicketItem item, CancellationToken cancellationToken)
    {
        var liveSyncEnabled = await KitchenLiveSyncSetting.IsEnabledAsync(_settings, cancellationToken);
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await _tickets.SaveAsync(ticket, expectedRowVersion, connection, transaction, cancellationToken);
        await KitchenOrderItemStateSyncPublisher.PublishAsync(
            ticket.OrderId, item, liveSyncEnabled, connection, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return liveSyncEnabled;
    }

    /// <summary>
    /// V1-WTR-009/V1-RMD-201: a missing order is tolerated (the
    /// ticket/order pairing is normally guaranteed, but a notification is
    /// best-effort, not a correctness path — it must never fail the
    /// transition itself). Targeting itself lives in
    /// <see cref="DispatchItemReadyNotificationAsync"/> so it can be
    /// exercised without a full store.
    /// </summary>
    private async Task NotifyWaitersItemIsReadyAsync(
        Guid orderId, KitchenTicketItem item, CancellationToken cancellationToken)
    {
        var tableNumber = _push is null ? null : (await ResolveTableLabelAsync(orderId, cancellationToken)).TableNumber;
        await DispatchItemReadyNotificationAsync(
            _waiterHub, _waiterPresence, _push, _orders, orderId, item, cancellationToken, tableNumber);
    }

    /// <summary>
    /// V1-RMD-201: an order with a known <see cref="Order.ServingUserId"/>
    /// (V1-RMD-111) is notified only on that waiter; an order with none
    /// (e.g. a quick-sale ticket, or data from before V1-RMD-111) keeps the
    /// previous flat broadcast so nobody misses it. Takes its collaborators
    /// as parameters, rather than reading instance fields, so the targeting
    /// decision is testable on its own.
    ///
    /// V1-RMD-209: the actual per-channel targeting/fallback logic moved to
    /// <see cref="WaiterNotificationDispatch.SendAsync"/>, shared with
    /// <c>SignalRPendingOrderAnnouncer</c> — this method's own job is just
    /// building this event's payload and push wording.
    /// </summary>
    public static async Task DispatchItemReadyNotificationAsync(
        IHubContext<WaiterOrderStatusHub> waiterHub,
        WaiterPresenceTracker waiterPresence,
        WebPushDispatchService? push,
        IOrderRepository orders,
        Guid orderId,
        KitchenTicketItem item,
        CancellationToken cancellationToken,
        string? tableNumber = null)
    {
        var order = await orders.GetByIdAsync(orderId, cancellationToken);
        var servingUserId = order?.ServingUserId;
        var payload = new OrderItemReadyV1(orderId, order?.TableId, item.OrderItemId, item.ProductNameSnapshot);
        // V1-WTR-011: SignalR only reaches a device whose app is open, which
        // is exactly the case a plated dish is not in — the waiter is on the
        // floor with the phone pocketed. One tag per item, so two dishes ready together show two notifications.
        var pushMessage = push is null ? null : ItemReadyPushMessage(item, tableNumber);

        await WaiterNotificationDispatch.SendAsync(
            waiterHub, waiterPresence, push, servingUserId,
            WaiterOrderStatusHub.OrderItemReady, payload, pushMessage, cancellationToken);
    }

    /// <summary>One tag per item, so two dishes ready together show two notifications instead of one replacing the other.</summary>
    public static WebPushMessage ItemReadyPushMessage(KitchenTicketItem item, string? tableNumber)
        => new(
            "Sipariş hazır",
            tableNumber is null ? $"{item.ProductNameSnapshot} hazır" : $"{tableNumber} masası: {item.ProductNameSnapshot} hazır",
            $"alkaros-order-ready-{item.OrderItemId}");

    /// <summary>
    /// V1-RMD-219: found by an independent audit (2026-09-16) - the
    /// routing form's category dropdown used to call Catalog's own
    /// manager-cookie-protected endpoint directly (catalog.manage), which
    /// kitchen-chef (kitchen.routing.manage, deliberately never
    /// catalog.manage - V1-IAM-029) never holds; the request 401'd and the
    /// dropdown stayed silently empty. This reads the same rows a terminal
    /// session already may (this endpoint sits behind RequireReadAsync,
    /// same as GetRoutesAsync right below) - a category NAME is not a
    /// catalog-management decision, only creating/editing one is.
    /// </summary>
    public async Task<IReadOnlyList<KitchenCategoryV1>> GetCategoriesAsync(CancellationToken cancellationToken)
    {
        await using var command = _dataSource.CreateCommand(
            "SELECT category_id, name FROM catalog.categories WHERE active ORDER BY sort_order, name;");
        var results = new List<KitchenCategoryV1>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            results.Add(new KitchenCategoryV1(reader.GetGuid(0), reader.GetString(1)));
        return results;
    }

    public async Task<IReadOnlyList<PrinterV1>> GetPrintersAsync(CancellationToken cancellationToken)
        => (await _printers.GetAllAsync(cancellationToken)).Select(ToDto).ToArray();

    public async Task<PrinterV1> UpdatePrinterAsync(
        Guid printerId,
        UpdatePrinterV1 request,
        CancellationToken cancellationToken)
    {
        EnsureId(printerId, nameof(printerId));
        ArgumentNullException.ThrowIfNull(request);
        var current = await _printers.GetByIdAsync(printerId, cancellationToken)
            ?? throw new KitchenOperationsNotFoundException("Printer was not found.");
        var updated = new Printer(
            printerId,
            RequireText(request.Name, 200, nameof(request.Name)),
            RequireText(request.StationId, 100, nameof(request.StationId)),
            request.IpAddress is null ? current.IpAddress : RequirePrivateAddress(request.IpAddress),
            request.Port is null ? current.Port : RequirePort(request.Port.Value),
            request.IsActive,
            current.CreatedAt,
            DateTimeOffset.UtcNow,
            request.Profile is null ? current.Profile : ParseProfile(request.Profile));
        await _printers.SaveAsync(updated, cancellationToken);
        return ToDto(updated);
    }

    public async Task<PrinterV1> CreatePrinterAsync(
        Guid printerId,
        CreatePrinterV1 request,
        CancellationToken cancellationToken)
    {
        EnsureId(printerId, nameof(printerId));
        ArgumentNullException.ThrowIfNull(request);
        var name = RequireText(request.Name, 200, nameof(request.Name));
        var stationId = RequireText(request.StationId, 100, nameof(request.StationId));
        var ipAddress = RequirePrivateAddress(request.IpAddress);
        var port = RequirePort(request.Port);
        var profile = ParseProfile(request.Profile);
        if (await _printers.GetByIdAsync(printerId, cancellationToken) is { } existing)
        {
            // The id is client generated, so a retry after a lost response repeats the same request and must get the same answer.
            return existing.Name == name && existing.StationId == stationId && existing.IpAddress == ipAddress
                && existing.Port == port && existing.Profile == profile
                ? ToDto(existing)
                : throw new KitchenOperationsConcurrencyException("Printer already exists with different values.");
        }

        var created = new Printer(printerId, name, stationId, ipAddress, port, isActive: true, profile: profile);
        await _printers.SaveAsync(created, cancellationToken);
        return ToDto(created);
    }

    /// <summary>Printers sit on the restaurant LAN; a public, loopback or named address is a mistake (or an attempt to reach another service).</summary>
    private static string RequirePrivateAddress(string? ipAddress)
    {
        var text = RequireText(ipAddress, 45, nameof(ipAddress));
        if (text.Count(c => c == '.') != 3 || !IPAddress.TryParse(text, out var address) || address.AddressFamily != AddressFamily.InterNetwork)
            throw new ArgumentException("IpAddress must be a dotted IPv4 address.", nameof(ipAddress));
        var b = address.GetAddressBytes();
        if (!(b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168)))
            throw new ArgumentException("IpAddress must be a private network address.", nameof(ipAddress));
        return address.ToString();
    }

    private static int RequirePort(int port) =>
        port is >= 1 and <= 65535 ? port : throw new ArgumentException("Port must be between 1 and 65535.", nameof(port));

    private static PrinterProfile? ParseProfile(string? profileName)
    {
        if (string.IsNullOrWhiteSpace(profileName) || profileName == "Default")
            return null;
        return Enum.TryParse<PrinterProfile>(profileName, ignoreCase: false, out var profile) && Enum.IsDefined(profile)
            ? profile
            : throw new ArgumentException("Profile is not a known printer family.", nameof(profileName));
    }

    public async Task<IReadOnlyList<PrinterRouteV1>> GetRoutesAsync(CancellationToken cancellationToken)
        => (await _routes.GetAllAsync(cancellationToken)).Select(ToDto).ToArray();

    /// <summary>
    /// Found while wiring category-level printer routing end to end
    /// (2026-09-12): <see cref="UpdateRouteAsync"/> requires the route to
    /// already exist, but nothing anywhere ever created one — the manage
    /// endpoint could edit a route, never make a new one. The repository's
    /// own <c>SaveRouteAsync</c> is already an upsert (<c>ON CONFLICT (id)
    /// DO UPDATE</c>); <paramref name="routeId"/> is caller-generated, the
    /// same client-generated-id convention this codebase already uses
    /// elsewhere (an order line's own id, for one).
    /// </summary>
    public async Task<PrinterRouteV1> CreateRouteAsync(
        Guid routeId,
        UpdatePrinterRouteV1 request,
        CancellationToken cancellationToken)
    {
        EnsureId(routeId, nameof(routeId));
        ArgumentNullException.ThrowIfNull(request);
        var level = ParseEnum<RouteLevel>(request.RouteLevel, nameof(request.RouteLevel));
        var created = new PrinterRoute(
            routeId,
            level,
            request.PrinterId,
            request.ItemId,
            request.ProductId,
            request.CategoryId,
            request.SpecialDate,
            request.IsActive);
        await _routes.SaveRouteAsync(created, cancellationToken);
        return ToDto(created);
    }

    public async Task<PrinterRouteV1> UpdateRouteAsync(
        Guid routeId,
        UpdatePrinterRouteV1 request,
        CancellationToken cancellationToken)
    {
        EnsureId(routeId, nameof(routeId));
        ArgumentNullException.ThrowIfNull(request);
        var current = await _routes.GetByIdAsync(routeId, cancellationToken)
            ?? throw new KitchenOperationsNotFoundException("Printer route was not found.");
        var level = ParseEnum<RouteLevel>(request.RouteLevel, nameof(request.RouteLevel));
        var updated = new PrinterRoute(
            routeId,
            level,
            request.PrinterId,
            request.ItemId,
            request.ProductId,
            request.CategoryId,
            request.SpecialDate,
            request.IsActive,
            current.CreatedAt,
            DateTimeOffset.UtcNow);
        await _routes.SaveRouteAsync(updated, cancellationToken);
        return ToDto(updated);
    }

    public async Task<IReadOnlyList<PrintJobV1>> GetPrintJobsAsync(
        Guid ticketId,
        CancellationToken cancellationToken)
    {
        EnsureId(ticketId, nameof(ticketId));
        return (await _printJobs.GetByTicketIdAsync(ticketId, cancellationToken)).Select(ToDto).ToArray();
    }

    /// <summary>
    /// V1-RMD-1054: Failed/DeadLetter jobs of the station's open tickets in one query, so the board
    /// polls once per station instead of once per ticket.
    /// </summary>
    public async Task<IReadOnlyList<PrintJobV1>> GetFailedPrintJobsAsync(
        string stationId,
        CancellationToken cancellationToken)
    {
        var normalizedStation = RequireText(stationId, 100, nameof(stationId));
        var tickets = await GetBoardTicketsAsync(normalizedStation, cancellationToken);
        if (tickets.Count == 0) return [];
        await using var command = _dataSource.CreateCommand(
            """
            SELECT id, ticket_id, printer_id, status, attempt_count, max_attempts, next_attempt_at,
                   lease_expires_at, printed_at, failed_at, created_at, updated_at
            FROM kitchen.print_jobs
            WHERE ticket_id = ANY(@ticket_ids) AND status IN ('Failed', 'DeadLetter', 'Expired')
            ORDER BY created_at DESC
            LIMIT 500;
            """);
        command.Parameters.AddWithValue("ticket_ids", tickets.Select(ticket => ticket.Id).ToArray());
        var jobs = new List<PrintJobV1>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            jobs.Add(new PrintJobV1(
                reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetString(3), reader.GetInt32(4),
                reader.GetInt32(5), reader.IsDBNull(6) ? null : reader.GetFieldValue<DateTimeOffset>(6),
                reader.IsDBNull(7) ? null : reader.GetFieldValue<DateTimeOffset>(7),
                reader.IsDBNull(8) ? null : reader.GetFieldValue<DateTimeOffset>(8),
                reader.IsDBNull(9) ? null : reader.GetFieldValue<DateTimeOffset>(9),
                reader.GetFieldValue<DateTimeOffset>(10),
                reader.IsDBNull(11) ? null : reader.GetFieldValue<DateTimeOffset>(11)));
        return jobs;
    }

    public async Task<PrintJobV1> GetPrintJobAsync(Guid jobId, CancellationToken cancellationToken)
    {
        EnsureId(jobId, nameof(jobId));
        var job = await _printJobs.GetByIdAsync(jobId, cancellationToken)
            ?? throw new KitchenOperationsNotFoundException("Print job was not found.");
        return ToDto(job);
    }

    public async Task<IReadOnlyList<PhysicalPrintDeliveryV1>> GetUnknownDeliveriesAsync(CancellationToken cancellationToken)
        => (await _deliveries.GetPendingUnknownDeliveriesAsync(cancellationToken)).Select(ToDto).ToArray();

    public async Task<PhysicalPrintDeliveryV1> GetDeliveryAsync(Guid deliveryId, CancellationToken cancellationToken)
    {
        EnsureId(deliveryId, nameof(deliveryId));
        var delivery = await _deliveries.GetByIdAsync(deliveryId, cancellationToken)
            ?? throw new KitchenOperationsNotFoundException("Physical print delivery was not found.");
        return ToDto(delivery);
    }

    /// <summary>
    /// V1-RMD-339 (independent 2026-09-26 audit, orta seviye bulgu): this used to call
    /// <c>delivery.ApproveReprint(...)</c> and <c>_deliveries.SaveAsync(...)</c> directly - the
    /// exact same domain transition <see cref="IPhysicalPrintRecoveryService.ApproveOperatorReprintAsync"/>
    /// already existed to do, just duplicated here. Worse: nothing anywhere ever called
    /// <see cref="IPhysicalPrintRecoveryService.ExecuteApprovedReprintAsync"/>, so a manager's
    /// approval moved the delivery to ReprintApproved and then dead-ended there forever - no
    /// code path ever actually sent the reprint to the printer. Approval and execution now
    /// happen together: a transport failure marks the delivery back to Unknown (the domain's
    /// own self-healing transition, see PhysicalPrintDelivery.MarkReprintUnknown) so a manager
    /// can simply approve again once the printer is reachable, rather than getting stuck.
    /// </summary>
    public async Task<PhysicalPrintDeliveryV1> ApproveReprintAsync(
        Guid deliveryId,
        ReprintDecisionV1 request,
        Guid operatorId,
        CancellationToken cancellationToken)
    {
        EnsureId(deliveryId, nameof(deliveryId));
        EnsureId(operatorId, nameof(operatorId));
        ArgumentNullException.ThrowIfNull(request);
        var reason = RequireText(request.Reason, 500, nameof(request.Reason));
        PhysicalPrintDelivery approved;
        try
        {
            approved = await _recovery.ApproveOperatorReprintAsync(
                deliveryId, operatorId.ToString("D"), reason, cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            throw new KitchenOperationsNotFoundException("Physical print delivery was not found.", exception);
        }

        var printer = await _printers.GetByIdAsync(approved.PrinterId, cancellationToken)
            ?? throw new PrinterUnreachableException($"Printer '{approved.PrinterId}' is no longer configured.");

        var executed = await _recovery.ExecuteApprovedReprintAsync(
            deliveryId,
            async payload =>
            {
                await _printerTransport.SendAsync(
                    printer.IpAddress ?? string.Empty, printer.Port ?? 0, payload, printer.Profile, cancellationToken);
                return true;
            },
            cancellationToken);
        return ToDto(executed);
    }

    public async Task<PhysicalPrintDeliveryV1> RejectReprintAsync(
        Guid deliveryId,
        ReprintDecisionV1 request,
        Guid operatorId,
        CancellationToken cancellationToken)
    {
        EnsureId(deliveryId, nameof(deliveryId));
        EnsureId(operatorId, nameof(operatorId));
        ArgumentNullException.ThrowIfNull(request);
        var reason = RequireText(request.Reason, 500, nameof(request.Reason));
        PhysicalPrintDelivery rejected;
        try
        {
            rejected = await _recovery.RejectOperatorReprintAsync(
                deliveryId, operatorId.ToString("D"), reason, cancellationToken);
        }
        catch (InvalidOperationException exception)
        {
            throw new KitchenOperationsNotFoundException("Physical print delivery was not found.", exception);
        }

        return ToDto(rejected);
    }

    public async Task<HealthSnapshotV1?> GetLatestHealthAsync(CancellationToken cancellationToken)
        => (await _backupHealth.GetLatestHealthSnapshotAsync(cancellationToken)) is { } value ? ToDto(value) : null;

    // V1-KIT-010: kitchen.live_sync_enabled silently changes behavior
    // (ready-item waiter notifications, KitchenState mirroring to Orders)
    // but was never readable from the Kitchen HTTP surface — an
    // independent review (2026-09-13) found this makes the setting's
    // effect invisible on the screen it actually changes. This is the
    // same flag TransitionItemAsync already reads before publishing.
    // V1-KIT-013: kitchen.dense_mode_threshold (V1-SET-005) rides the same
    // response — both are silent per-deployment behavior toggles the
    // screen's one already-fetched-on-every-load GET should be honest about.
    public async Task<LiveSyncStatusV1> GetLiveSyncStatusAsync(CancellationToken cancellationToken)
        => new(
            await KitchenLiveSyncSetting.IsEnabledAsync(_settings, cancellationToken),
            await KitchenDenseModeThresholdSetting.GetThresholdAsync(_settings, cancellationToken));

    /// <summary>
    /// V1-KIT-014: research-grounded (docs/engineering/kitchen-allday-view-
    /// and-performance-report-research.md) station performance report,
    /// built entirely from kitchen.kitchen_tickets' own existing
    /// created_at/ready_at columns. Reports mean AND median per station —
    /// a real vendor's own docs (Fresh KDS) warn an average alone can hide
    /// extreme values. "Target" is honestly the fixed global default
    /// (KitchenTicket.DefaultTargetPrepMinutes), not a per-product
    /// estimate; a ticket that never reached Ready in the window is not
    /// counted at all (it is not yet a completed data point).
    /// </summary>
    public async Task<KitchenPerformanceReportV1> GetPerformanceReportAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        if (to <= from)
            throw new ArgumentException("'to' must be after 'from'.", nameof(to));

        var rows = await _tickets.GetCompletedTicketTimingsAsync(from, to, cancellationToken);

        var stations = rows
            .GroupBy(row => row.StationId, StringComparer.Ordinal)
            .Select(group =>
            {
                var minutes = group
                    .Select(row => (row.ReadyAt - row.CreatedAt).TotalMinutes)
                    .OrderBy(value => value)
                    .ToArray();
                var overrunCount = minutes.Count(value => value > KitchenTicket.DefaultTargetPrepMinutes);
                return new StationPerformanceV1(
                    group.Key,
                    minutes.Length,
                    minutes.Average(),
                    Median(minutes),
                    KitchenTicket.DefaultTargetPrepMinutes,
                    (double)overrunCount / minutes.Length * 100.0);
            })
            .OrderBy(station => station.StationId, StringComparer.Ordinal)
            .ToArray();

        var hourlyVolume = rows
            .GroupBy(row => new DateTimeOffset(
                row.CreatedAt.UtcDateTime.Year, row.CreatedAt.UtcDateTime.Month, row.CreatedAt.UtcDateTime.Day,
                row.CreatedAt.UtcDateTime.Hour, 0, 0, TimeSpan.Zero))
            .Select(group => new HourlyVolumeV1(group.Key, group.Count()))
            .OrderBy(hour => hour.HourStart)
            .ToArray();

        return new KitchenPerformanceReportV1(from, to, stations, hourlyVolume);
    }

    private static double Median(double[] sortedValues)
    {
        var count = sortedValues.Length;
        if (count == 0)
            return 0;
        var mid = count / 2;
        return count % 2 == 0 ? (sortedValues[mid - 1] + sortedValues[mid]) / 2.0 : sortedValues[mid];
    }

    /// <summary>
    /// V1-KIT-008: 86 a product from the Kitchen screen itself. Reuses
    /// Catalog's own write path (<see cref="CatalogManagementStore.SetProductAvailabilityAsync"/>)
    /// — the domain (Product.cs, PostgresProductRepository) is untouched, and
    /// the existing row_version optimistic-concurrency check there is what
    /// rejects the loser of two concurrent 86 calls on the same product with
    /// <see cref="KitchenOperationsConcurrencyException"/> (mapped to 409 by
    /// the endpoint filter), not a new mechanism invented here.
    ///
    /// "Plan conflict" detection (this task's scope, item 3): the simple,
    /// false-positive-tolerant first rule is whether the product was still
    /// on active sale (IsAvailable = true) the instant before this call — an
    /// already-suspended product being 86'd again (idempotent retry) is not
    /// a conflict. When it is, an already-resolved, informational
    /// identity.authorization_grants row is written directly via
    /// <see cref="IAuthorizationGrantRepository.InsertAsync"/> — deliberately
    /// bypassing <c>IAuthorizationGrantService.RequestAsync</c>, whose
    /// idempotency/own-check/policy/escalation pipeline exists to gate an
    /// action the requester does NOT hold outright and ends in a *blocking*
    /// Pending state; a chef who already holds kitchen.availability.suspend
    /// outright needs the opposite — the suspend must take effect
    /// immediately, and this row is a durable, queryable notification a
    /// manager can find (reporting.authorization_grant_daily and a manual
    /// query both already read granted rows this way), not a live push
    /// (out of scope here — see the task's Goal for why not
    /// WaiterOrderStatusHub). InsertAsync's own contract explicitly allows
    /// this: "must be Pending... or a terminal status with Path set".
    /// </summary>
    public async Task<ProductAvailabilitySuspendedV1> SuspendProductAvailabilityAsync(
        Guid productId,
        KitchenOperationsPrincipal principal,
        CancellationToken cancellationToken)
    {
        EnsureId(productId, nameof(productId));
        ArgumentNullException.ThrowIfNull(principal);

        var wasAvailable = await IsProductAvailableAsync(productId, cancellationToken)
            ?? throw new KitchenOperationsNotFoundException("Product was not found.");

        ProductV1 suspended;
        try
        {
            suspended = await _catalog.SetProductAvailabilityAsync(
                productId, new SetProductAvailabilityV1(false), cancellationToken)
                ?? throw new KitchenOperationsNotFoundException("Product was not found.");
        }
        catch (InvalidOperationException)
        {
            throw new KitchenOperationsConcurrencyException(
                $"Product {productId} was updated concurrently; retry the 86.");
        }

        var planConflict = wasAvailable;
        if (planConflict)
            await RaisePlanConflictGrantAsync(productId, principal, cancellationToken);

        return new ProductAvailabilitySuspendedV1(suspended.Id, suspended.IsAvailable, planConflict);
    }

    private async Task<bool?> IsProductAvailableAsync(Guid productId, CancellationToken cancellationToken)
    {
        await using var command = _dataSource.CreateCommand(
            "SELECT is_available FROM catalog.products WHERE product_id = @id;");
        command.Parameters.AddWithValue("id", productId);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result is bool value ? value : null;
    }

    private async Task RaisePlanConflictGrantAsync(
        Guid productId, KitchenOperationsPrincipal principal, CancellationToken cancellationToken)
    {
        var roleCode = await GetPrimaryRoleCodeAsync(principal.UserId, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        // This bypasses IAuthorizationGrantService.RequestAsync entirely (see
        // the method doc-comment), so idempotency_key is not consulted for
        // command replay here — it only needs to satisfy the table's own
        // uniqueness constraint. Each real 86 is its own event, so a fresh
        // random key per call is correct, not a fabricated stand-in.
        var grant = new AuthorizationGrant(
            GrantId: Guid.NewGuid(),
            IdempotencyKey: $"kitchen.availability.suspend.plan-conflict:{Guid.NewGuid():N}",
            PermissionCode: KitchenOperationsEndpoints.AvailabilitySuspendPermission,
            RequesterUserId: principal.UserId,
            RequesterRoleCode: roleCode,
            SubjectType: "product",
            SubjectId: productId,
            SubjectServingUserId: null,
            Amount: 0m,
            ReasonCode: "kitchen.availability.suspend.plan-conflict",
            RequestedAt: now,
            Status: GrantStatus.Granted,
            Path: PolicyPath.Auto,
            ApproverUserId: null,
            ResolvedAt: now);
        await _grants.InsertAsync(grant, cancellationToken);
    }

    private async Task<string> GetPrimaryRoleCodeAsync(Guid userId, CancellationToken cancellationToken)
    {
        await using var command = _dataSource.CreateCommand(
            """
            SELECT r.code
            FROM identity.user_roles ur
            JOIN identity.roles r ON r.role_id = ur.role_id
            WHERE ur.user_id = @user_id
            ORDER BY r.code
            LIMIT 1;
            """);
        command.Parameters.AddWithValue("user_id", userId);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        return result as string ?? "unknown";
    }

    public async Task<IReadOnlyList<BackupV1>> GetRecentBackupsAsync(
        int limit,
        CancellationToken cancellationToken)
    {
        if (limit is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(limit), "Limit must be between 1 and 100.");
        return (await _backupHealth.GetRecentBackupsAsync(limit, cancellationToken)).Select(ToDto).ToArray();
    }

    public async Task<BackupV1> ExecuteBackupAsync(
        StartBackupV1 request,
        ProductionBackupOptions options,
        IProductionBackupPayloadProvider? payloadProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(options);
        var backupType = ParseEnum<BackupType>(request.BackupType, nameof(request.BackupType));
        if (request.RetentionDays is < 1 or > 3650)
            throw new ArgumentOutOfRangeException(nameof(request), "RetentionDays must be between 1 and 3650.");
        if (payloadProvider is null)
            throw new BackupProviderUnavailableException();
        var destination = string.IsNullOrWhiteSpace(options.BackupDirectory)
            ? throw new BackupProviderUnavailableException()
            : RequireText(options.BackupDirectory, 500, nameof(options.BackupDirectory));

        var payload = await payloadProvider.CreatePayloadAsync(backupType, cancellationToken);
        if (payload.Length == 0)
            throw new BackupProviderUnavailableException();
        try
        {
            var record = await _backupHealth.ExecuteBackupAsync(
                new StartBackupCommand(backupType, destination, request.RetentionDays),
                payload,
                cancellationToken);
            return ToDto(record);
        }
        catch (BackupExecutionException)
        {
            throw;
        }
    }

    public async Task<IReadOnlyList<AuditEventV1>> GetAuditByAggregateAsync(
        string aggregateType,
        Guid aggregateId,
        CancellationToken cancellationToken)
    {
        var normalizedType = RequireText(aggregateType, 100, nameof(aggregateType));
        EnsureId(aggregateId, nameof(aggregateId));
        return (await _audit.GetByAggregateAsync(normalizedType, aggregateId, cancellationToken)).Select(ToDto).ToArray();
    }

    public async Task<IReadOnlyList<AuditEventV1>> GetAuditByCorrelationAsync(
        string correlationId,
        CancellationToken cancellationToken)
    {
        var normalized = RequireText(correlationId, 200, nameof(correlationId));
        return (await _audit.GetByCorrelationIdAsync(normalized, cancellationToken)).Select(ToDto).ToArray();
    }

    private async Task ThrowConcurrencyOrNotFoundAsync(
        Guid ticketId,
        long expected,
        InvalidOperationException original,
        CancellationToken cancellationToken)
    {
        var actual = await _tickets.GetByIdAsync(ticketId, cancellationToken);
        if (actual is null)
            throw new KitchenOperationsNotFoundException("Kitchen ticket was not found.");
        throw new KitchenOperationsConcurrencyException(
            $"Kitchen ticket row version {actual.RowVersion} does not match expected version {expected}.");
    }

    /// <summary>
    /// V1-KIT-012: one batched read for every ticket's table label, resolved
    /// fresh from orders.orders + table_mgmt.tables — never stored on
    /// kitchen.kitchen_tickets. A LEFT JOIN so a table-less order (no
    /// orders.orders.table_id) still returns the order id with a null table
    /// number, rather than dropping the row. Independent review (2026-09-14)
    /// found the up-front claim here overstated: orders.orders.table_id has
    /// an ON DELETE RESTRICT foreign key to table_mgmt.tables, so a table a
    /// live order still points at can never actually be deleted — the "a
    /// table row was deleted out from under an order" case this LEFT JOIN
    /// was also written to guard against cannot occur in this schema. The
    /// join stays (no reason to make this read fail closed on a NULL
    /// table_id), the claim is just narrowed to what is real.
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, (Guid? TableId, string? TableNumber)>> ResolveTableLabelsAsync(
        IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, (Guid? TableId, string? TableNumber)>();
        var distinctOrderIds = orderIds.Distinct().ToArray();
        if (distinctOrderIds.Length == 0)
            return result;

        await using var command = _dataSource.CreateCommand(
            """
            SELECT o.order_id, o.table_id, t.table_number
            FROM orders.orders o
            LEFT JOIN table_mgmt.tables t ON t.table_id = o.table_id
            WHERE o.order_id = ANY(@order_ids);
            """);
        command.Parameters.Add("order_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid).Value = distinctOrderIds;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            result[reader.GetGuid(0)] = (
                reader.IsDBNull(1) ? null : reader.GetGuid(1),
                reader.IsDBNull(2) ? null : reader.GetString(2));
        }
        return result;
    }

    // A bill is often paid before the kitchen is done (a counter sale is paid at once), so a Completed order keeps
    // the tickets still being made for one shift; Ready and stale tickets of it, and every ticket of a Cancelled or
    // Rejected order, would otherwise sit on the board (and in the error strip) forever because waiters rarely mark
    // items served.
    private static readonly TimeSpan PaidFirstWindow = TimeSpan.FromHours(12);

    private async Task<IReadOnlyList<KitchenTicket>> GetBoardTicketsAsync(string stationId, CancellationToken cancellationToken)
    {
        var liveSync = await KitchenLiveSyncSetting.IsEnabledAsync(_settings, cancellationToken);
        var tickets = await _tickets.GetActiveByStationAsync(stationId, liveSync, cancellationToken);
        var closed = await ClosedOrderStatusesAsync(tickets.Select(ticket => ticket.OrderId).Distinct().ToArray(), cancellationToken);
        var staleBefore = DateTimeOffset.UtcNow - PaidFirstWindow;
        return tickets.Where(ticket => !closed.TryGetValue(ticket.OrderId, out var orderStatus)
            || (orderStatus == "Completed"
                && ticket.Status is KitchenTicketState.Queued or KitchenTicketState.Accepted or KitchenTicketState.Preparing
                && ticket.CreatedAt >= staleBefore)).ToArray();
    }

    private async Task<Dictionary<Guid, string>> ClosedOrderStatusesAsync(Guid[] orderIds, CancellationToken cancellationToken)
    {
        var closed = new Dictionary<Guid, string>();
        if (orderIds.Length == 0)
            return closed;

        await using var command = _dataSource.CreateCommand(
            "SELECT order_id, status FROM orders.orders WHERE order_id = ANY(@order_ids) AND status IN ('Completed', 'Cancelled', 'Rejected');");
        command.Parameters.Add("order_ids", NpgsqlDbType.Array | NpgsqlDbType.Uuid).Value = orderIds;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            closed[reader.GetGuid(0)] = reader.GetString(1);
        return closed;
    }

    private async Task<(Guid? TableId, string? TableNumber)> ResolveTableLabelAsync(
        Guid orderId, CancellationToken cancellationToken)
    {
        var labels = await ResolveTableLabelsAsync([orderId], cancellationToken);
        return ResolveLabel(labels, orderId);
    }

    private static (Guid? TableId, string? TableNumber) ResolveLabel(
        IReadOnlyDictionary<Guid, (Guid? TableId, string? TableNumber)> labels, Guid orderId)
        => labels.TryGetValue(orderId, out var label) ? label : (null, null);

    private async Task<KitchenTicketV1> ToTicketDtoAsync(KitchenTicket ticket, CancellationToken cancellationToken)
        => ToDto(
            ticket,
            await ResolveTableLabelAsync(ticket.OrderId, cancellationToken),
            await ResolveOptionNamesAsync([ticket], cancellationToken));

    /// <summary>The options of every item on the given tickets as a list per order line, read from the order's own recorded options.</summary>
    private async Task<IReadOnlyDictionary<Guid, IReadOnlyList<LineOptionV1>>> ResolveOptionNamesAsync(
        IEnumerable<KitchenTicket> tickets, CancellationToken cancellationToken)
    {
        var orderItemIds = tickets.SelectMany(ticket => ticket.Items.Select(item => item.OrderItemId)).Distinct().ToArray();
        if (orderItemIds.Length == 0)
            return new Dictionary<Guid, IReadOnlyList<LineOptionV1>>();
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        return await DualScreenStore.LoadLineOptionsAsync(connection, null, orderItemIds, cancellationToken);
    }

    private static KitchenTicketV1 ToDto(
        KitchenTicket value,
        (Guid? TableId, string? TableNumber) tableLabel = default,
        IReadOnlyDictionary<Guid, IReadOnlyList<LineOptionV1>>? optionNames = null)
        => new(
            value.Id,
            value.OrderId,
            value.TicketNumber,
            value.StationId,
            value.Status.ToString(),
            value.RowVersion,
            value.CreatedAt,
            value.UpdatedAt,
            value.AcceptedAt,
            value.ReadyAt,
            value.CancelledAt,
            value.TargetPrepMinutes,
            value.Items.Select(item => ToDto(item, optionNames)).ToArray(),
            tableLabel.TableId,
            tableLabel.TableNumber);

    private static KitchenTicketItemV1 ToDto(KitchenTicketItem value, IReadOnlyDictionary<Guid, IReadOnlyList<LineOptionV1>>? optionNames = null)
        => new(
            value.Id,
            value.OrderItemId,
            value.ProductId,
            value.ProductNameSnapshot,
            value.Quantity,
            value.ModifiersSummary,
            value.Notes,
            value.Status.ToString(),
            value.RowVersion,
            value.CreatedAt,
            value.UpdatedAt,
            value.ReadyAt,
            value.ServedAt,
            value.CancelledAt,
            value.IsAgeRestricted,
            value.IsHeld,
            optionNames is not null && optionNames.TryGetValue(value.OrderItemId, out var options) ? options.Select(option => option.Name).ToArray() : null);

    private static PrinterV1 ToDto(Printer value)
        => new(value.Id, value.Name, value.StationId, value.IsActive, value.CreatedAt, value.UpdatedAt,
            value.IpAddress, value.Port, value.Profile?.ToString());

    private static PrinterRouteV1 ToDto(PrinterRoute value)
        => new(value.Id, value.RouteLevel.ToString(), value.PrinterId, value.ItemId, value.ProductId,
            value.CategoryId, value.SpecialDate, value.IsActive, value.CreatedAt, value.UpdatedAt);

    private static PrintJobV1 ToDto(PrintJob value)
        => new(value.Id, value.TicketId, value.PrinterId, value.Status.ToString(), value.AttemptCount,
            value.MaxAttempts, value.NextAttemptAt, value.LeaseExpiresAt, value.PrintedAt, value.FailedAt,
            value.CreatedAt, value.UpdatedAt);

    private static PhysicalPrintDeliveryV1 ToDto(PhysicalPrintDelivery value)
        => new(value.Id, value.PrintJobId, value.TicketId, value.PrinterId, value.Status.ToString(),
            value.AttemptNumber, value.IsReprint, value.OperatorReason, value.CrashWindowReason,
            value.CreatedAt, value.DeliveredAt, value.ResolvedAt, value.RowVersion);

    private static BackupV1 ToDto(BackupRecord value)
        => new(value.BackupId, value.BackupType.ToString(), value.FileSizeBytes, value.Status.ToString(),
            value.ErrorMessage, value.StartedAt, value.CompletedAt, value.RetentionDays);

    private static HealthSnapshotV1 ToDto(SystemHealthSnapshotRecord value)
        => new(value.SnapshotId, value.DatabaseStatus.ToString(), value.DiskStatus.ToString(),
            value.LastBackupStatus.ToString(), value.FreeDiskBytes, value.DatabaseSizeBytes, value.CapturedAt);

    private static AuditEventV1 ToDto(AuditEvent value)
        => new(value.Id, value.EventName, value.AggregateType, value.AggregateId, value.ActorType,
            value.Reason, value.CorrelationId, value.OccurredAt);

    private static T ParseEnum<T>(string? value, string parameterName) where T : struct, Enum
    {
        if (!Enum.TryParse<T>(value, true, out var parsed) || !Enum.IsDefined(parsed))
            throw new ArgumentException($"{parameterName} is not a supported value.", parameterName);
        return parsed;
    }

    private static string RequireText(string? value, int maxLength, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException($"{parameterName} is required.", parameterName);
        var normalized = value.Trim();
        if (normalized.Length > maxLength)
            throw new ArgumentException($"{parameterName} is too long.", parameterName);
        return normalized;
    }

    private static string? NormalizeReason(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : RequireText(value, 500, nameof(value));

    private static void EnsureId(Guid value, string parameterName)
    {
        if (value == Guid.Empty)
            throw new ArgumentException($"{parameterName} cannot be empty.", parameterName);
    }

    private static void EnsureVersion(long value, string parameterName)
    {
        if (value <= 0)
            throw new ArgumentOutOfRangeException(parameterName, "Row version must be positive.");
    }

    private static void EnsureVersion(long actual, long expected, string resource)
    {
        if (actual != expected)
            throw new KitchenOperationsConcurrencyException($"The {resource} was changed by another operation.");
    }
}

public sealed class BackupProviderUnavailableException : Exception
{
    public BackupProviderUnavailableException()
        : base("A verified production backup payload provider is not configured.") { }
}
