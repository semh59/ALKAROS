using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ALKAROS.Host.Experience.Orders;
using ALKAROS.Host.Experience.Orders.TableDraft;
using ALKAROS.Identity.DeviceSessions;
using ALKAROS.Orders.OrderAggregate;
using Npgsql;
using NpgsqlTypes;

namespace ALKAROS.Host.DualScreen;

public sealed partial class DualScreenStore
{
    public Task<StartOrderResponse> StartOrderAsync(Guid terminalId, Guid servingUserId, CancellationToken cancellationToken)
        => StartOrderAsync(terminalId, servingUserId, new StartOrderRequest(), cancellationToken);

    public async Task<StartOrderResponse> StartOrderAsync(
        Guid terminalId,
        Guid servingUserId,
        StartOrderRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.TableId is null && request.ExpectedTableRowVersion is not null)
            throw new ArgumentException("A table row version requires a table id.", nameof(request));
        if (request.ExpectedTableRowVersion is <= 0)
            throw new ArgumentOutOfRangeException(nameof(request), "Expected table row version must be positive.");

        await EnsureTerminalAsync(terminalId, cancellationToken);
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        Guid? activeOrderId;
        await using (var lockTerminal = CreateCommand(connection, transaction,
            "SELECT active_order_id FROM customer_display.terminals WHERE terminal_id = @terminal_id FOR UPDATE;"))
        {
            lockTerminal.Parameters.AddWithValue("terminal_id", terminalId);
            var result = await lockTerminal.ExecuteScalarAsync(cancellationToken);
            activeOrderId = result is null or DBNull ? null : (Guid)result;
        }

        var resumesOwnTableOrder = false;
        if (activeOrderId is { } existingId)
        {
            string? status;
            Guid? activeOrderTableId;
            await using (var statusCommand = CreateCommand(connection, transaction,
                "SELECT status, table_id FROM orders.orders WHERE order_id = @order_id;"))
            {
                statusCommand.Parameters.AddWithValue("order_id", existingId);
                await using var statusReader = await statusCommand.ExecuteReaderAsync(cancellationToken);
                var found = await statusReader.ReadAsync(cancellationToken);
                status = found ? statusReader.GetString(0) : null;
                activeOrderTableId = found && !statusReader.IsDBNull(1) ? statusReader.GetGuid(1) : null;
            }

            // A quick-sale draft its cashier emptied, or one another cashier never sent, cannot block the next order.
            if (status == "Draft" && activeOrderTableId is null)
            {
                var draft = await PostgresOrderRepository.GetByIdAsync(existingId, connection, transaction, cancellationToken);
                var foreign = await IsAnotherUsersQuickDraftAsync(connection, existingId, servingUserId, cancellationToken);
                if (draft is not null && (foreign || !draft.Items.Any(i => i.Status is OrderItemState.Draft or OrderItemState.Active or OrderItemState.Complimentary)))
                {
                    var reason = foreign
                        ? "Başka kullanıcının gönderilmemiş taslağı yeni sipariş açılırken bırakıldı."
                        : "Boş taslak yeni sipariş açılırken bırakıldı.";
                    await _orderRepository.SaveAsync(
                        draft.CancelWhole(reason, servingUserId), draft.RowVersion, connection, transaction, cancellationToken);
                    status = "Cancelled";
                }
            }
            // The till's own draft for the very table being asked for is resumed below, not refused.
            resumesOwnTableOrder = request.TableId is not null && activeOrderTableId == request.TableId && status is "Draft" or "Submitted";
            if (status is not ("Submitted" or "Completed" or "Cancelled" or "Rejected") && !resumesOwnTableOrder)
                throw new DualScreenConflictException("Terminal already has an active order.", TerminalHoldsDraftMessage);
        }

        if (request.TableId is { } tableId)
        {
            string tableStatus;
            bool tableActive;
            Guid? tableOrderId;
            Guid? tableBillId;
            await using (var lockTable = CreateCommand(connection, transaction,
                """
                SELECT active, current_status, current_order_id, current_bill_id
                FROM table_mgmt.tables
                WHERE table_id = @table_id
                FOR UPDATE;
                """))
            {
                lockTable.Parameters.AddWithValue("table_id", tableId);
                await using var reader = await lockTable.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                    throw new DualScreenNotFoundException("Table was not found.");
                tableActive = reader.GetBoolean(0);
                tableStatus = reader.GetString(1);
                tableOrderId = reader.IsDBNull(2) ? null : reader.GetGuid(2);
                tableBillId = reader.IsDBNull(3) ? null : reader.GetGuid(3);
            }

            // ExpectedTableRowVersion is accepted for API compatibility but is no
            // longer a gate (V1-RMD-090). The row is held FOR UPDATE and the
            // decision to seat is made from the fresh state below: an inactive
            // table, an open bill, an existing non-editable order, an order active
            // on another terminal, or a non-Available status each reject with a
            // specific error, and the final bind UPDATE re-checks
            // (current_status = 'Available' AND current_order_id IS NULL AND
            // current_bill_id IS NULL) atomically. A stale version on an otherwise
            // seatable table no longer forces a spurious "refresh".
            if (!tableActive)
                throw new DualScreenConflictException("Inactive tables cannot receive an order.");
            await using (var mergeCheck = CreateCommand(connection, transaction,
                "SELECT EXISTS (SELECT 1 FROM table_mgmt.table_merges WHERE merged_table_id = @table_id AND status = 'Active');"))
            {
                mergeCheck.Parameters.AddWithValue("table_id", tableId);
                if ((bool)(await mergeCheck.ExecuteScalarAsync(cancellationToken))!)
                    throw new DualScreenConflictException("Table is merged into another table's check.", "Bu masa başka bir masayla birleştirilmiş; sipariş birleşik masanın hesabına açılır.");
            }
            // A resumed draft must be the order the table itself points at; anything else would leave the till's old draft orphaned.
            if (resumesOwnTableOrder && tableOrderId != activeOrderId)
                throw new DualScreenConflictException("Terminal's draft is not the table's order.", TerminalHoldsDraftMessage);
            if (tableBillId is not null)
                throw new DualScreenConflictException("Table already has an active bill.", "Bu masanın hesabı açık; ürün eklenemez. Hesabı iptal etmeden masaya yeni sipariş açılamaz.");

            if (tableOrderId is { } existingTableOrderId)
            {
                string existingStatus;
                string existingOrderNumber;
                long existingRevision;
                Guid? existingOrderTableId;
                await using (var lockOrder = CreateCommand(connection, transaction,
                    """
                    SELECT status, order_number, row_version, table_id
                    FROM orders.orders
                    WHERE order_id = @order_id
                    FOR UPDATE;
                    """))
                {
                    lockOrder.Parameters.AddWithValue("order_id", existingTableOrderId);
                    await using var reader = await lockOrder.ExecuteReaderAsync(cancellationToken);
                    if (!await reader.ReadAsync(cancellationToken))
                        throw new DualScreenConflictException("Table order pointer is stale.");
                    existingStatus = reader.GetString(0);
                    existingOrderNumber = reader.GetString(1);
                    existingRevision = reader.GetInt64(2);
                    existingOrderTableId = reader.IsDBNull(3) ? null : reader.GetGuid(3);
                }

                if (existingOrderTableId != tableId || existingStatus is not ("Draft" or "Submitted"))
                    throw new DualScreenConflictException("Table already has a non-editable order.");

                await using (var activeTerminal = CreateCommand(connection, transaction,
                    """
                    SELECT EXISTS(
                        SELECT 1
                        FROM customer_display.terminals
                        WHERE active_order_id = @order_id AND terminal_id <> @terminal_id);
                    """))
                {
                    activeTerminal.Parameters.AddWithValue("order_id", existingTableOrderId);
                    activeTerminal.Parameters.AddWithValue("terminal_id", terminalId);
                    if ((bool)(await activeTerminal.ExecuteScalarAsync(cancellationToken) ?? false))
                        throw new DualScreenConflictException("Table order is active on another terminal.");
                }

                await using (var bindExisting = CreateCommand(connection, transaction,
                    """
                    UPDATE customer_display.terminals
                    SET active_order_id = @order_id, row_version = row_version + 1, updated_at = now()
                    WHERE terminal_id = @terminal_id;
                    """))
                {
                    bindExisting.Parameters.AddWithValue("order_id", existingTableOrderId);
                    bindExisting.Parameters.AddWithValue("terminal_id", terminalId);
                    await bindExisting.ExecuteNonQueryAsync(cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
                return new StartOrderResponse(existingTableOrderId, existingOrderNumber, existingRevision);
            }

            if (tableStatus is not ("Available" or "Occupied"))
                throw new DualScreenConflictException("Only an available or seated table can receive a new order.");
        }

        var orderId = Guid.NewGuid();
        var orderNumber = OrderNumber(DateTimeOffset.UtcNow, orderId);
        // V1-RMD-120: was a raw INSERT hand-duplicating the Order aggregate's
        // own defaults (Draft/NotRequired/TRY/zeroed totals/row_version 1)
        // instead of going through it — found by an independent audit
        // (2026-09-07, boundary wave) alongside AddItemAsync/MutateExistingItemAsync
        // below: this channel's order-write path never touched Order/OrderItem
        // at all, so a future domain rule change (tax, rounding, state guards)
        // would silently apply to the Waiter/table-draft channel
        // (OrderManagementStore) but not this one. The connection/transaction
        // overload keeps the insert inside this method's existing lock/commit.
        // V1-CUI-011: found by that task's own real-browser E2E suite - every
        // walk-in Cashier sale created here (Order.ServingUserId left null)
        // failed with a 500 at submit time, since
        // OrderSubmissionStockDispatcher.DispatchAsync requires it ("Every
        // Cashier/Waiter order is created with one; a null here means an
        // order was constructed outside that path"). The table-draft channel
        // (OrderManagementStore, the vanilla Cashier client) already
        // threaded the authenticated actor through correctly - this
        // endpoint's own `new Order(...)` call had simply never been
        // updated to do the same.
        var order = new Order(orderId, OrderSource.Cashier, orderNumber, Array.Empty<OrderItem>(), tableId: request.TableId, servingUserId: servingUserId);
        await _orderRepository.AddAsync(order, connection, transaction, cancellationToken);

        if (request.TableId is { } createdTableId)
        {
            await using var bindTable = CreateCommand(connection, transaction,
                """
                UPDATE table_mgmt.tables
                SET current_order_id = @order_id,
                    current_status = 'Occupied',
                    row_version = row_version + 1
                WHERE table_id = @table_id
                  AND current_status IN ('Available', 'Occupied')
                  AND current_order_id IS NULL
                  AND current_bill_id IS NULL;
                """);
            bindTable.Parameters.AddWithValue("order_id", orderId);
            bindTable.Parameters.AddWithValue("table_id", createdTableId);
            if (await bindTable.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new DualScreenConflictException("Table changed before the order could be bound.");
        }

        await using (var bindTerminal = CreateCommand(connection, transaction,
            """
            UPDATE customer_display.terminals
            SET active_order_id = @order_id, row_version = row_version + 1, updated_at = now()
            WHERE terminal_id = @terminal_id;
            """))
        {
            bindTerminal.Parameters.AddWithValue("order_id", orderId);
            bindTerminal.Parameters.AddWithValue("terminal_id", terminalId);
            await bindTerminal.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new StartOrderResponse(orderId, orderNumber, 1);
    }

    /// <summary>The till's reading of its order: a cashier does not see a quick-sale draft another cashier left behind.</summary>
    public async Task<CustomerDisplaySnapshotDto> GetCashierSnapshotAsync(
        Guid displayId, Guid terminalId, Guid userId, CancellationToken cancellationToken)
    {
        var snapshot = await GetSnapshotAsync(displayId, terminalId, cancellationToken, includeLineIds: true);
        if (snapshot.OrderId is not { } orderId)
            return snapshot;

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        return await IsAnotherUsersQuickDraftAsync(connection, orderId, userId, cancellationToken)
            ? IdleSnapshot(displayId, terminalId)
            : snapshot;
    }

    // A draft with a bill is money already being handled, so it is never treated as left behind.
    private static async Task<bool> IsAnotherUsersQuickDraftAsync(
        NpgsqlConnection connection, Guid orderId, Guid userId, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT EXISTS (
                SELECT 1 FROM orders.orders o
                WHERE o.order_id = @order_id AND o.status = 'Draft' AND o.table_id IS NULL
                  AND o.serving_user_id IS DISTINCT FROM @user_id
                  AND NOT EXISTS (SELECT 1 FROM billing.bills b WHERE b.order_id = o.order_id));
            """;
        command.Parameters.AddWithValue("order_id", orderId);
        command.Parameters.AddWithValue("user_id", userId);
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    /// <summary>Longest line note the till may send; the till screen's input limit is locked to this number.</summary>
    public const int MaxSpecialInstructionsLength = 200;

    private const string TerminalHoldsDraftMessage = "Bu kasada başka bir siparişin taslağı açık; önce satış ekranında onu gönderin ya da içindeki ürünleri kaldırın.";

    private static readonly TimeZoneInfo RestaurantTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    /// <summary>The order number carries the restaurant's local date and time; uniqueness comes from the id part.</summary>
    public static string OrderNumber(DateTimeOffset utcNow, Guid orderId)
        => $"POS-{TimeZoneInfo.ConvertTime(utcNow, RestaurantTimeZone):yyyyMMdd-HHmmss}-{orderId:N}"[..32].ToUpperInvariant();

    /// <summary>The trimmed note, or null when blank; a note too long or with a control character (it would break the kitchen ticket) is refused.</summary>
    private static string? NormalizeLineNote(string? specialInstructions)
    {
        var note = specialInstructions?.Trim();
        if (note is { Length: > MaxSpecialInstructionsLength })
            throw new ArgumentOutOfRangeException(nameof(specialInstructions), note.Length, $"A line note may have at most {MaxSpecialInstructionsLength} characters.");
        if (note?.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.LineSeparator or System.Globalization.UnicodeCategory.ParagraphSeparator or System.Globalization.UnicodeCategory.Format) == true)
            throw new ArgumentException("A line note cannot contain control or line-separator characters.", nameof(specialInstructions));
        return string.IsNullOrEmpty(note) ? null : note;
    }

    public async Task<OrderMutationResult> AddItemAsync(
        Guid terminalId,
        Guid orderId,
        AddOrderItemRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Quantity <= 0 || request.Quantity > 999)
            throw new ArgumentOutOfRangeException(nameof(request), request.Quantity, "Quantity must be between 0 and 999.");
        if (request.Modifiers is { } selections
            && (selections.Count > TableDraftService.MaximumModifiersPerItem
                || selections.Any(s => s.Quantity > TableDraftService.MaximumOrderQuantity)))
            throw new ArgumentOutOfRangeException(nameof(request), "Too many options or an option quantity is too large.");
        var note = NormalizeLineNote(request.SpecialInstructions);

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await LockDraftOrderAsync(connection, transaction, terminalId, orderId, request.ExpectedRevision, cancellationToken);

        ProductRow product;
        await using (var productCommand = CreateCommand(connection, transaction,
            """
            SELECT p.sku, p.name, p.current_price, COALESCE(t.vat_rate, 0), p.allows_half_portion
            FROM catalog.products p
            LEFT JOIN catalog.tax_profiles t ON t.tax_profile_id = p.tax_profile_id AND t.active
            WHERE p.product_id = @product_id AND p.active AND p.is_available AND p.current_price IS NOT NULL;
            """))
        {
            productCommand.Parameters.AddWithValue("product_id", request.ProductId);
            await using var reader = await productCommand.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
                throw new DualScreenNotFoundException("Product was not found or has no active price.");
            product = new ProductRow(reader.GetString(0), reader.GetString(1), reader.GetDecimal(2), reader.GetDecimal(3), reader.GetBoolean(4));
        }
        OrderQuantityRule.Require(request.Quantity, product.AllowsHalfPortion, request.ProductId);

        // V1-RMD-120: was a raw SELECT ... FOR UPDATE on the single
        // order_items row plus a hand-computed net/tax/gross and either an
        // UPDATE or INSERT — a second, independent implementation of
        // Order.AddItem/OrderItem's own amount computation. The row-level
        // FOR UPDATE was redundant once LockDraftOrderAsync above already
        // serializes every mutation of this order (a concurrent racer blocks
        // on that lock, not this one) — the two concurrency tests in
        // DualScreenStoreTests cover exactly this.
        var order = await PostgresOrderRepository.GetByIdAsync(orderId, connection, transaction, cancellationToken)
            ?? throw new DualScreenNotFoundException("Active order was not found for this terminal.");

        // Same option rules the waiter path enforces: names and prices come from the catalog, and a required group
        // cannot be skipped.
        var draft = new OrderItemDraftDto(Guid.NewGuid(), request.ProductId, product.Name, request.Quantity, product.UnitPrice, request.Modifiers);
        var modifierCatalog = await TableDraftService.ResolveModifiersAsync(connection, transaction, [draft], cancellationToken);
        var applicableGroups = await TableDraftService.ResolveApplicableModifierGroupsAsync(
            connection, transaction, [request.ProductId], cancellationToken);
        List<OrderItemModifier>? modifiers;
        try
        {
            modifiers = TableDraftService.BuildModifiers(draft, modifierCatalog);
        }
        catch (KeyNotFoundException exception)
        {
            throw new DualScreenNotFoundException(exception.Message);
        }
        TableDraftService.ValidateModifierGroupSelections(draft, modifierCatalog, applicableGroups);

        // Only a bare line of the same product at today's price takes the extra quantity; a line with modifiers, a
        // note, a seat, a course or a discount is a different line and would pass its extras on to the new portions.
        var existing = modifiers is not null || note is not null ? null : order.Items.FirstOrDefault(i =>
            i.ProductId == request.ProductId
            && i.Status == OrderItemState.Draft
            && i.Modifiers.Count == 0
            && string.IsNullOrWhiteSpace(i.Notes)
            && i.SeatId is null
            && i.CourseNumber is null
            && i.DiscountAmount == 0m
            && i.UnitPrice == product.UnitPrice);

        Order updated;
        if (existing is not null)
        {
            var quantity = existing.Quantity + request.Quantity;
            if (quantity > 999)
                throw new ArgumentOutOfRangeException(nameof(request), quantity, "Cumulative quantity must not exceed 999.");
            OrderQuantityRule.Require(quantity, product.AllowsHalfPortion, request.ProductId);
            updated = order.ChangeItemQuantity(existing.Id, quantity);
        }
        else
        {
            var newItem = new OrderItem(
                draft.Id, orderId, request.ProductId, product.Name, request.Quantity, product.UnitPrice, product.TaxRate,
                skuSnapshot: product.Sku, modifiers: modifiers, notes: note);
            updated = order.AddRound([newItem]);
        }

        var revision = await _orderRepository.SaveAsync(updated, order.RowVersion, connection, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new OrderMutationResult(orderId, revision);
    }

    private static async Task EnsureQuantityAllowedAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid productId, decimal quantity, CancellationToken cancellationToken)
    {
        await using var command = CreateCommand(connection, transaction,
            "SELECT allows_half_portion FROM catalog.products WHERE product_id = @product_id;");
        command.Parameters.AddWithValue("product_id", productId);
        OrderQuantityRule.Require(quantity, await command.ExecuteScalarAsync(cancellationToken) is true, productId);
    }

    public Task<OrderMutationResult> ChangeItemQuantityAsync(
        Guid terminalId,
        Guid orderId,
        Guid itemId,
        ChangeOrderItemQuantityRequest request,
        CancellationToken cancellationToken)
        => MutateExistingItemAsync(terminalId, orderId, itemId, request.ExpectedRevision, request.Quantity, false, cancellationToken);

    public Task<OrderMutationResult> RemoveItemAsync(
        Guid terminalId,
        Guid orderId,
        Guid itemId,
        long expectedRevision,
        CancellationToken cancellationToken)
        => MutateExistingItemAsync(terminalId, orderId, itemId, expectedRevision, 0, true, cancellationToken);

}
