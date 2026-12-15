using ALKAROS.Audit.EventStore;
using ALKAROS.Billing.Adjustments;
using ALKAROS.Billing.BillFoundation;
using ALKAROS.Cash.Contracts;
using ALKAROS.Cash.SessionLifecycle;
using ALKAROS.Cash.TransactionLedger;
using ALKAROS.Identity.Authorization.Grants;
using ALKAROS.Inventory.MovementReversal;
using ALKAROS.Orders.OrderAggregate;
using ALKAROS.Tables.TableRelease;
using ALKAROS.Payments.PaymentAggregate;
using Npgsql;
using NpgsqlTypes;
using System.Data;
using System.Text.Json;

namespace ALKAROS.Host.Experience.Billing;

public sealed record RefundItemInputV1(Guid BillItemId, decimal Quantity, bool RestoreStock);

public sealed record RefundItemV1(Guid BillItemId, decimal Quantity, bool RestoreStock);

/// <summary>Without <paramref name="Items"/> the whole remaining payment is refunded; with them only those units.</summary>
public sealed record RefundRequestInputV1(Guid PaymentId, string? Reason, IReadOnlyList<RefundItemInputV1>? Items = null);

public sealed record RefundDecisionInputV1(string? Note);

/// <summary>The manager's own sign-in when a manager approves a refund request at the cashier's till.</summary>
public sealed record RefundApproveInPlaceV1(string? ManagerUsername, string? ManagerPassword);

public sealed record RefundCompleteInputV1(string? SlipNumber, string? Note);

public sealed record RefundRequestV1(
    Guid RequestId,
    Guid BillId,
    Guid PaymentId,
    decimal Amount,
    string Method,
    string Reason,
    string Status,
    Guid RequestedBy,
    DateTimeOffset RequestedAt,
    Guid? DecidedBy,
    DateTimeOffset? DecidedAt,
    string? SlipNumber,
    bool BillCancelled,
    bool ApprovedFromAllowance = false,
    IReadOnlyList<RefundItemV1>? Items = null,
    Guid? TerminalId = null,
    bool SelfApproved = false,
    bool MayDecide = true);

public sealed record RefundAllowanceInputV1(Guid CashierUserId, Guid CashierTerminalId, decimal Amount);

public sealed record RefundAllowanceV1(bool HasOpenSession, decimal Allowance, decimal Used, decimal Remaining);

/// <summary>An input the refund flow refused; <see cref="Code"/> and <see cref="UserMessage"/> are what the screen shows.</summary>
public sealed class RefundInputException(string message, string code = "REFUND_INPUT_INVALID", string? userMessage = null)
    : Exception(message)
{
    public string Code { get; } = code;

    public string? UserMessage { get; } = userMessage;
}

public sealed class RefundPaymentNotRefundableException(Guid paymentId)
    : Exception($"Payment {paymentId} is not an approved payment of this bill.");

public sealed class RefundItemQuantityException(Guid billItemId)
    : Exception($"Bill item {billItemId} has fewer units left to refund than asked for.");

public sealed class RefundAmountExceedsPaymentException(Guid paymentId)
    : Exception($"The refund is more than what is left to refund of payment {paymentId}.");

public sealed class RefundAlreadyRequestedException(Guid paymentId)
    : Exception($"Payment {paymentId} already has an open refund request.");

public sealed class RefundStateException(Guid requestId, string status)
    : Exception($"Refund request {requestId} is {status}.");

public sealed class RefundSelfDecisionException()
    : Exception("The person who asked for a refund cannot decide it.");

public sealed class RefundNoOpenCashSessionException(Guid userId)
    : Exception($"User {userId} has no open cash session to pay the refund from.");

public sealed class RefundAccountChargeUnsupportedException(Guid paymentId)
    : Exception($"Payment {paymentId} was charged to a customer account and cannot be refunded here.");

/// <summary>
/// Refund of one approved payment: a cashier asks, someone else decides (the person who asked decides too only when
/// the shared self-approval setting is on, and the record says so). Approved cash goes out of the open cash session of
/// the terminal the cashier asked at; a card refund waits for the slip number and a transfer refund for the person to
/// confirm it was sent. Once every payment of the bill is back the bill is cancelled.
/// </summary>
public sealed class PaymentRefundStore
{
    public const int MaxTextLength = 500;
    public const int MaxKeyLength = 128;
    public const int MaxSlipLength = 50;
    public const decimal MaxAllowance = 10_000_000m;

    private readonly NpgsqlDataSource _dataSource;
    private readonly IAuditEventStore _audit;
    private readonly PostgresPaymentReversalRepository _reversals;
    private readonly PostgresCashTransactionLedgerRepository _cash;
    private readonly PostgresBillRepository _bills;
    private readonly PostgresTableReleasePort _tables = new();
    private readonly PostgresBillAdjustmentRepository _adjustments;
    private readonly IStockMovementReversalService? _stockReturn;

    public PaymentRefundStore(
        NpgsqlDataSource dataSource, IAuditEventStore audit, IStockMovementReversalService? stockReturn = null)
    {
        _dataSource = dataSource;
        _audit = audit;
        _stockReturn = stockReturn;
        _bills = new PostgresBillRepository(dataSource);
        _adjustments = new PostgresBillAdjustmentRepository(dataSource);
        _reversals = new PostgresPaymentReversalRepository(dataSource, new PostgresPaymentRepository(dataSource));
        _cash = new PostgresCashTransactionLedgerRepository(dataSource);
    }

    public async Task<RefundRequestV1> RequestAsync(
        Guid billId, Guid paymentId, string? reason, Guid userId, Guid terminalId, IReadOnlyList<RefundItemInputV1>? items,
        string? idempotencyKey, CancellationToken cancellationToken)
    {
        var text = RequireText(reason, MaxTextLength, "Refund reason", "İade gerekçesi");
        var key = idempotencyKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > MaxKeyLength)
            throw new RefundInputException(
                "An idempotency key of at most 128 characters is required.", "IDEMPOTENCY_KEY_INVALID",
                "İşlem anahtarı boş olamaz ve 128 karakteri aşamaz.");
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        await LockBillAsync(connection, transaction, billId, cancellationToken);

        // A retry after a lost response returns the stored request; the allowance path leaves no open request,
        // so the payment-level unique index alone cannot stop a second cash refund.
        var earlier = await PostgresRefundRequestRepository.FindByKeyAsync(billId, key, connection, transaction, cancellationToken);
        if (earlier is not null)
        {
            if (earlier.PaymentId != paymentId)
                throw new IdempotencyKeyReusedException(key);
            return await LoadAsync(connection, transaction, earlier.Id, cancellationToken);
        }

        decimal amount;
        await using (var read = new NpgsqlCommand(
            """
            SELECT p.status, p.approved_amount,
                   COALESCE((SELECT SUM(r.amount) FROM payments.payment_reversals r WHERE r.payment_id = p.payment_id), 0)
            FROM payments.payments p WHERE p.payment_id = @id AND p.bill_id = @bill FOR UPDATE;
            """,
            connection, transaction))
        {
            read.Parameters.Add("id", NpgsqlDbType.Uuid).Value = paymentId;
            read.Parameters.Add("bill", NpgsqlDbType.Uuid).Value = billId;
            await using var reader = await read.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken)
                || reader.GetString(0) is not ("Approved" or "PartiallyRefunded") || reader.IsDBNull(1))
                throw new RefundPaymentNotRefundableException(paymentId);
            amount = reader.GetDecimal(1) - reader.GetDecimal(2);
            if (amount <= 0m)
                throw new RefundPaymentNotRefundableException(paymentId);
        }

        var method = await PaymentMethodLookup.ForPaymentAsync(connection, transaction, paymentId, cancellationToken);
        if (method == PaymentMethodLookup.Account)
            throw new RefundAccountChargeUnsupportedException(paymentId);

        IReadOnlyList<RefundRequestItem>? priced = null;
        if (items is { Count: > 0 })
        {
            decimal itemsAmount, carry, wholePayments;
            (itemsAmount, carry, wholePayments, priced) = await PriceItemsAsync(connection, transaction, billId, items, cancellationToken);
            // Per-line rounding can overshoot the payment by a few kuruş when the last units are refunded. A whole-payment
            // refund names no item, so the items it paid for stay refundable at full price while their payment holds only
            // what is left: the request then takes that rest, never more.
            if (itemsAmount - carry > amount + wholePayments + items.Count * 0.01m)
                throw new RefundAmountExceedsPaymentException(paymentId);
            amount = Math.Min(itemsAmount, amount);
        }

        var requestId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var created = new RefundRequest(
            requestId, billId, paymentId, amount, method, text, "Requested", userId, now, null, null, null, null, key, terminalId);
        if (!await PostgresRefundRequestRepository.TryInsertAsync(created, connection, transaction, cancellationToken))
            throw new RefundAlreadyRequestedException(paymentId);
        if (priced is not null)
            await PostgresRefundRequestRepository.InsertItemsAsync(requestId, priced, connection, transaction, cancellationToken);

        var request = new RefundRequestV1(
            requestId, billId, paymentId, amount, method, text, "Requested", userId, now, null, null, null, false,
            Items: priced?.Select(item => new RefundItemV1(item.BillItemId, item.Quantity, item.RestoreStock)).ToList(),
            TerminalId: terminalId);
        await AuditStepAsync("refund.requested", request, userId, text, connection, transaction, cancellationToken);
        var sessionId = await FindOpenSessionAsync(connection, transaction, terminalId, userId, cancellationToken);
        if (sessionId is null || !await PostgresRefundAllowanceRepository.TrySpendAsync(sessionId.Value, amount, connection, transaction, cancellationToken))
        {
            await transaction.CommitAsync(cancellationToken);
            return request;
        }

        var billCancelled = false;
        var completed = method == PaymentMethodLookup.Cash;
        if (completed)
            billCancelled = await PayOutCashAsync(connection, transaction, request, sessionId.Value, userId, now, cancellationToken);
        await PostgresRefundRequestRepository.MarkApprovedAsync(
            requestId, completed, userId, "Allowance", now, connection, transaction, cancellationToken);

        var result = request with
        {
            Status = completed ? "Completed" : "AwaitingManualRefund", DecidedBy = userId, DecidedAt = now,
            BillCancelled = billCancelled, ApprovedFromAllowance = true,
        };
        await AuditStepAsync("refund.approved", result, userId, "Allowance", connection, transaction, cancellationToken);
        if (completed)
            await AuditRefundAsync(result, userId, null, billCancelled, connection, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    /// <summary>
    /// Checks the asked items against the bill and what was already refunded, and prices them: the line's gross
    /// share for the units after the bill-level discount is spread over the lines; tips and fees are not refunded.
    /// </summary>
    private async Task<(decimal Amount, decimal Carry, decimal WholePayments, IReadOnlyList<RefundRequestItem> Items)> PriceItemsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid billId, IReadOnlyList<RefundItemInputV1> items,
        CancellationToken cancellationToken)
    {
        if (items.Select(item => item.BillItemId).Distinct().Count() != items.Count)
            throw new RefundInputException("Each bill item may appear once.", "REFUND_ITEMS_DUPLICATE", "Aynı kalem iade listesinde bir kez yer alabilir.");
        if (items.Any(item => item.Quantity <= 0m || decimal.Round(item.Quantity, 3) != item.Quantity))
            throw new RefundInputException(
                "Quantity must be above zero with at most 3 decimals.", "REFUND_QUANTITY_INVALID",
                "İade adedi sıfırdan büyük olmalı ve en çok 3 ondalık içermeli.");
        if (_stockReturn is null && items.Any(item => item.RestoreStock))
            throw new RefundInputException("Stock return is not available.", "REFUND_STOCK_UNAVAILABLE", "Stoka geri alma bu işletmede kullanılamıyor.");

        var bill = await _bills.GetByIdAsync(billId, cancellationToken)
            ?? throw new BillingSplitNotFoundException($"Bill {billId} was not found.");
        var summary = AdjustmentCalculator.Calculate(bill, await _adjustments.GetByBillIdAsync(billId, cancellationToken));
        var lineAmounts = AdjustmentCalculator.DiscountedLineAmounts(bill, summary);
        var refunded = await PostgresRefundRequestRepository.RefundedQuantitiesAsync(billId, connection, transaction, cancellationToken);
        var halfPortionProducts = await HalfPortionProductsAsync(
            connection, transaction, bill.Items.Select(candidate => candidate.ProductId).Distinct().ToArray(), cancellationToken);

        // A request capped by its payment leaves kuruş unpaid; the next item refund pays it, as the lines' shares
        // add up to what the customer paid.
        var (itemRefunded, wholePayments) = await PostgresRefundRequestRepository.RefundedAmountsAsync(billId, connection, transaction, cancellationToken);
        var carry = -itemRefunded;
        foreach (var line in bill.Items)
            carry += AdjustmentCalculator.RefundAmount(lineAmounts.GetValueOrDefault(line.Id), line.Quantity, 0m, refunded.GetValueOrDefault(line.Id));
        var total = carry;
        foreach (var item in items)
        {
            var line = bill.Items.FirstOrDefault(candidate => candidate.Id == item.BillItemId)
                ?? throw new RefundInputException(
                    $"Bill item {item.BillItemId} is not on this bill.", "REFUND_ITEM_NOT_ON_BILL", "Seçilen kalem bu hesapta yok.");
            var left = line.Quantity - refunded.GetValueOrDefault(item.BillItemId);
            // With the flag off, a line sold in fractions and the fraction left of a line refunded in halves stay refundable.
            var allowsHalfPortion = halfPortionProducts.Contains(line.ProductId);
            if (!OrderQuantityRule.IsAllowed(item.Quantity, allowsHalfPortion)
                && (allowsHalfPortion || line.Quantity % 1m == 0m) && item.Quantity != left)
                throw new RefundInputException(
                    "This product is refunded in whole units only.", "REFUND_QUANTITY_NOT_WHOLE",
                    "Bu ürün yalnız tam adet olarak iade edilebilir.");
            if (item.Quantity > left)
                throw new RefundItemQuantityException(item.BillItemId);
            total += AdjustmentCalculator.RefundAmount(
                lineAmounts.GetValueOrDefault(line.Id), line.Quantity, refunded.GetValueOrDefault(item.BillItemId), item.Quantity);
        }

        if (total <= 0m)
            throw carry < 0m
                ? new RefundInputException(
                    "An earlier refund was overpaid by a later discount.", "REFUND_EARLIER_OVERPAID",
                    "Önceki iade sonradan verilen indirim yüzünden fazla ödendi; bu kalemi diğer kalan kalemlerle birlikte iade edin.")
                : new RefundInputException("The refund amount must be above zero.", "REFUND_AMOUNT_INVALID", "İade tutarı sıfırdan büyük olmalı.");
        return (total, Math.Max(carry, 0m), wholePayments, items.Select(item => new RefundRequestItem(item.BillItemId, item.Quantity, item.RestoreStock)).ToList());
    }

    private static async Task<HashSet<Guid>> HalfPortionProductsAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid[] productIds, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT product_id FROM catalog.products WHERE product_id = ANY(@ids) AND allows_half_portion;", connection, transaction);
        command.Parameters.AddWithValue("ids", productIds);
        var result = new HashSet<Guid>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(reader.GetGuid(0));
        return result;
    }

    /// <summary>Puts the refunded units that were marked for it back to stock, in the caller's transaction.</summary>
    private async Task ReturnStockAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, RefundRequestV1 request, Guid actorId,
        CancellationToken cancellationToken)
    {
        if (_stockReturn is null)
            return;
        foreach (var line in await PostgresRefundRequestRepository.StockReturnsAsync(
                     request.RequestId, connection, transaction, cancellationToken))
        {
            await _stockReturn.ReturnConsumedShareAsync(
                new StockShareReturnRequest(
                    line.OrderItemId, line.Quantity, line.PreviouslyRestored, line.TotalQuantity, request.Reason, actorId),
                connection, transaction, cancellationToken);
        }
    }

    /// <summary>Gives the cashier's open shift a refund budget the cashier may spend without a second person.</summary>
    public async Task<RefundAllowanceV1> SetAllowanceAsync(
        Guid cashierUserId, Guid cashierTerminalId, decimal amount, Guid actorId, bool selfApprovalAllowed,
        CancellationToken cancellationToken)
    {
        EnsureMayDecide(cashierUserId, actorId, selfApprovalAllowed);
        if (amount < 0 || amount > MaxAllowance)
            throw new RefundInputException(
                $"Allowance must be between 0 and {MaxAllowance}.", "ALLOWANCE_INVALID",
                $"İade bütçesi 0 ile {MaxAllowance:N0} arasında olmalı.");
        amount = decimal.Round(amount, 2);
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var change = await PostgresRefundAllowanceRepository.SetAsync(
            cashierUserId, cashierTerminalId, amount, connection, transaction, cancellationToken);
        if (change.SessionId is not { } sessionId)
            throw new RefundNoOpenCashSessionException(cashierUserId);
        if (!change.Applied)
            throw new RefundInputException(
                "Allowance cannot be lower than what the cashier already used.", "ALLOWANCE_BELOW_USED",
                "İade bütçesi kasiyerin şimdiye kadar kullandığı tutarın altına indirilemez.");
        var before = change.Previous;
        var used = change.Used;

        await _audit.AppendAsync(
            new AuditEvent(
                Guid.NewGuid(), "refund.allowance.set", "CashSession", sessionId, "User", sessionId.ToString("N"),
                actorId, "Shift refund allowance set",
                beforeStateJson: JsonSerializer.Serialize(new { allowance = before }),
                afterStateJson: JsonSerializer.Serialize(new
                {
                    allowance = amount, cashierUserId, cashierTerminalId, selfApproved = cashierUserId == actorId,
                })),
            connection, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new RefundAllowanceV1(true, amount, used, amount - used);
    }

    public async Task<RefundAllowanceV1> GetAllowanceAsync(
        Guid cashierUserId, Guid terminalId, CancellationToken cancellationToken)
    {
        await using var command = _dataSource.CreateCommand(
            """
            SELECT refund_allowance, refund_allowance_used FROM cash.cash_sessions
            WHERE cashier_user_id = @user AND terminal_id = @terminal AND status = 'Open';
            """);
        command.Parameters.Add("user", NpgsqlDbType.Uuid).Value = cashierUserId;
        command.Parameters.Add("terminal", NpgsqlDbType.Uuid).Value = terminalId;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            return new RefundAllowanceV1(false, 0m, 0m, 0m);
        var allowance = reader.GetDecimal(0);
        var used = reader.GetDecimal(1);
        return new RefundAllowanceV1(true, allowance, used, allowance - used);
    }

    public async Task<IReadOnlyList<RefundRequestV1>> ListAsync(
        string? status, Guid? billId, DateTimeOffset? before, bool? selfApproved, int limit, CancellationToken cancellationToken)
    {
        var rows = await PostgresRefundRequestRepository.ListAsync(
            _dataSource, status, billId, before, selfApproved, limit, cancellationToken);
        var items = await PostgresRefundRequestRepository.LoadItemsForAsync(
            _dataSource, rows.Select(row => row.Id).ToArray(), cancellationToken);
        return rows.Select(row => WithItems(ToDto(row), items.GetValueOrDefault(row.Id))).ToList();
    }

    public async Task<RefundRequestV1> ApproveAsync(
        Guid requestId, Guid deciderId, bool selfApprovalAllowed, CancellationToken cancellationToken, Guid? onlyIfRequestedBy = null)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var request = await LoadAsync(connection, transaction, requestId, cancellationToken);
        await LockBillAsync(connection, transaction, request.BillId, cancellationToken);
        if (request.Status != "Requested")
            throw new RefundStateException(requestId, request.Status);
        if (onlyIfRequestedBy is { } requester && request.RequestedBy != requester)
            throw new RefundInputException(
                $"Refund request {requestId} was not asked by the caller.", "REFUND_REQUEST_NOT_YOURS",
                "Bu iade isteğini siz açmadınız; yönetici onayı yalnız isteği açan kasiyerin ekranından verilebilir.");
        EnsureMayDecide(request.RequestedBy, deciderId, selfApprovalAllowed);
        var mode = request.RequestedBy == deciderId ? "Self" : "Manager";

        var now = DateTimeOffset.UtcNow;
        var billCancelled = false;
        string status;
        if (request.Method == PaymentMethodLookup.Cash)
        {
            // A request made before the terminal was recorded has no till to pay from; it is asked again.
            var sessionId = request.TerminalId is { } terminalId
                ? await FindOpenSessionAsync(connection, transaction, terminalId, request.RequestedBy, cancellationToken)
                : null;
            if (sessionId is null)
                throw new RefundNoOpenCashSessionException(request.RequestedBy);
            billCancelled = await PayOutCashAsync(connection, transaction, request, sessionId.Value, deciderId, now, cancellationToken);
            status = "Completed";
        }
        else
        {
            status = "AwaitingManualRefund";
        }

        await PostgresRefundRequestRepository.MarkApprovedAsync(
            requestId, status == "Completed", deciderId, mode, now, connection, transaction, cancellationToken);

        var approved = request with
        {
            Status = status, DecidedBy = deciderId, DecidedAt = now, BillCancelled = billCancelled,
            SelfApproved = mode == "Self",
        };
        await AuditStepAsync("refund.approved", approved, deciderId, mode, connection, transaction, cancellationToken);
        if (status == "Completed")
            await AuditRefundAsync(approved, deciderId, null, billCancelled, connection, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return approved;
    }

    public async Task<RefundRequestV1> RejectAsync(
        Guid requestId, Guid deciderId, string? note, bool selfApprovalAllowed, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var request = await LoadAsync(connection, transaction, requestId, cancellationToken);
        if (request.Status is not ("Requested" or "AwaitingManualRefund"))
            throw new RefundStateException(requestId, request.Status);
        EnsureMayDecide(request.RequestedBy, deciderId, selfApprovalAllowed);
        var text = RequireText(note, MaxTextLength, "Rejection note", "Ret notu");
        var selfDecided = request.RequestedBy == deciderId;
        await LockBillAsync(connection, transaction, request.BillId, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        await PostgresRefundRequestRepository.MarkRejectedAsync(
            requestId, deciderId, selfDecided ? "Self" : null, text, now, connection, transaction, cancellationToken);
        var released = request is { Status: "AwaitingManualRefund", ApprovedFromAllowance: true, TerminalId: { } terminalId, DecidedAt: { } spentAt }
            && await PostgresRefundAllowanceRepository.ReleaseAsync(
                request.RequestedBy, terminalId, spentAt, request.Amount, connection, transaction, cancellationToken);

        await _audit.AppendAsync(
            new AuditEvent(
                Guid.NewGuid(), "refund.rejected", "Payment", request.PaymentId, "User", requestId.ToString("N"),
                deciderId, text,
                beforeStateJson: JsonSerializer.Serialize(new
                {
                    status = request.Status, decidedBy = request.DecidedBy, decidedAt = request.DecidedAt,
                    viaAllowance = request.ApprovedFromAllowance,
                }),
                afterStateJson: JsonSerializer.Serialize(new
                {
                    status = "Rejected", requestId, selfApproved = selfDecided, allowanceReleased = released,
                })),
            connection, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return request with { Status = "Rejected", DecidedBy = deciderId, DecidedAt = now, SelfApproved = selfDecided };
    }

    public async Task<RefundRequestV1> CompleteManualAsync(
        Guid requestId, string? slipNumber, string? note, Guid userId, CancellationToken cancellationToken)
    {
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        var request = await LoadAsync(connection, transaction, requestId, cancellationToken);
        await LockBillAsync(connection, transaction, request.BillId, cancellationToken);
        if (request.Status != "AwaitingManualRefund")
            throw new RefundStateException(requestId, request.Status);
        // A card refund (also one for a payment taken on a bank POS, which is refunded on that POS) is proven by
        // its slip; a transfer has no document the system could check, so it only needs the person to say it was sent.
        var slip = request.Method switch
        {
            PaymentMethodLookup.ExternalCard => NormalizeExternalCardSlip(slipNumber),
            PaymentMethodLookup.Card => RequireText(slipNumber, MaxSlipLength, "Slip number", "Fiş numarası"),
            _ => null,
        };
        var noteText = string.IsNullOrWhiteSpace(note) ? null : RequireText(note, MaxTextLength, "Note", "Not");

        var now = DateTimeOffset.UtcNow;
        await _reversals.AppendAsync(
            request.PaymentId, request.Amount, request.Reason, userId, "refund-" + requestId.ToString("N"),
            connection, transaction, now, cancellationToken);
        await ReturnStockAsync(connection, transaction, request, userId, cancellationToken);
        var billCancelled = await CancelBillWhenFullyRefundedAsync(
            connection, transaction, request.BillId, userId, now, cancellationToken);

        await PostgresRefundRequestRepository.MarkCompletedAsync(
            requestId, slip, noteText, userId, now, connection, transaction, cancellationToken);

        await AuditRefundAsync(request, userId, slip, billCancelled, connection, transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return request with { Status = "Completed", SlipNumber = slip, BillCancelled = billCancelled };
    }

    /// <summary>Pays a cash refund out of the cashier's session, reverses the payment and closes the bill when nothing is left.</summary>
    private async Task<bool> PayOutCashAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, RefundRequestV1 request, Guid sessionId,
        Guid deciderId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var key = "refund-" + request.RequestId.ToString("N");
        var expectedCash = await _cash.LockOpenSessionAndReadExpectedCashAsync(sessionId, connection, transaction, cancellationToken);
        if (request.Amount > expectedCash)
            throw new CashOutExceedsDrawerException(request.Amount, expectedCash);
        await _cash.RecordAsync(
            new CashTransaction(
                Guid.NewGuid(), sessionId, CashTransactionType.Refund, request.Amount, CashTransactionDirection.Out,
                relatedPaymentId: request.PaymentId, notes: request.Reason, recordedBy: request.RequestedBy,
                occurredAt: now, idempotencyKey: key),
            connection, transaction, cancellationToken);
        await _reversals.AppendAsync(
            request.PaymentId, request.Amount, request.Reason, deciderId, key, connection, transaction, now, cancellationToken);
        await ReturnStockAsync(connection, transaction, request, deciderId, cancellationToken);
        return await CancelBillWhenFullyRefundedAsync(
            connection, transaction, request.BillId, deciderId, now, cancellationToken);
    }

    private Task AuditStepAsync(
        string eventType, RefundRequestV1 request, Guid actorId, string detail,
        NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
        => _audit.AppendAsync(
            new AuditEvent(
                Guid.NewGuid(), eventType, "Payment", request.PaymentId, "User", request.RequestId.ToString("N"),
                actorId, detail,
                beforeStateJson: JsonSerializer.Serialize(new { status = "Approved", amount = request.Amount }),
                afterStateJson: JsonSerializer.Serialize(new
                {
                    request.Method, request.BillId, requestId = request.RequestId, requestedBy = request.RequestedBy,
                    amount = request.Amount, selfApproved = request.SelfApproved,
                })),
            connection, transaction, cancellationToken);

    private Task AuditRefundAsync(
        RefundRequestV1 request, Guid actorId, string? slip, bool billCancelled,
        NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
        => _audit.AppendAsync(
            new AuditEvent(
                Guid.NewGuid(), "payment.refunded", "Payment", request.PaymentId, "User", request.RequestId.ToString("N"),
                actorId, request.Reason,
                beforeStateJson: JsonSerializer.Serialize(new { status = "Approved", amount = request.Amount }),
                afterStateJson: JsonSerializer.Serialize(new
                {
                    status = "Refunded", request.Method, slipNumber = slip, request.BillId, billCancelled,
                    requestId = request.RequestId, requestedBy = request.RequestedBy,
                    viaAllowance = request.ApprovedFromAllowance, selfApproved = request.SelfApproved,
                })),
            connection, transaction, cancellationToken);

    /// <summary>
    /// Cancels the bill once at least one payment of it was refunded and none still holds money; the allocations stay
    /// as the record of what was paid.
    /// </summary>
    private async Task<bool> CancelBillWhenFullyRefundedAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid billId, Guid actorId,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var decision = new NpgsqlCommand(
            """
            SELECT EXISTS (SELECT 1 FROM payments.payments WHERE bill_id = @bill AND status = 'Refunded')
               AND NOT EXISTS (SELECT 1 FROM payments.payments
                               WHERE bill_id = @bill
                                 AND status IN ('Approved', 'PartiallyRefunded', 'Pending', 'Unknown', 'ReconciliationRequired'));
            """, connection, transaction);
        decision.Parameters.Add("bill", NpgsqlDbType.Uuid).Value = billId;
        if (!(bool)(await decision.ExecuteScalarAsync(cancellationToken))!)
            return false;

        if (!await _bills.CancelBillAsync(billId, "Ödeme iade edildi", actorId, now, connection, transaction, cancellationToken))
            return false;
        await _tables.ClearBillPointerAsync(billId, connection, transaction, cancellationToken);
        return true;
    }

    /// <summary>The cashier's open session at the terminal; a terminal has at most one open session.</summary>
    private static async Task<Guid?> FindOpenSessionAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid terminalId, Guid cashierUserId,
        CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            """
            SELECT cash_session_id FROM cash.cash_sessions
            WHERE terminal_id = @terminal AND cashier_user_id = @user AND status = 'Open';
            """, connection, transaction);
        command.Parameters.Add("terminal", NpgsqlDbType.Uuid).Value = terminalId;
        command.Parameters.Add("user", NpgsqlDbType.Uuid).Value = cashierUserId;
        return await command.ExecuteScalarAsync(cancellationToken) as Guid?;
    }

    private static async Task LockBillAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid billId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(
            "SELECT pg_advisory_xact_lock(hashtext($1)::bigint);", connection, transaction);
        command.Parameters.AddWithValue($"bill-settlement:{billId:N}");
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<RefundRequestV1> LoadAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, Guid requestId, CancellationToken cancellationToken)
    {
        var row = await PostgresRefundRequestRepository.LoadForUpdateAsync(requestId, connection, transaction, cancellationToken)
            ?? throw new BillingSplitNotFoundException($"Refund request {requestId} was not found.", "iade isteği");
        return WithItems(ToDto(row), await PostgresRefundRequestRepository.LoadItemsAsync(requestId, connection, transaction, cancellationToken));
    }

    private static RefundRequestV1 WithItems(RefundRequestV1 request, IReadOnlyList<RefundRequestItem>? items)
        => items is null or { Count: 0 }
            ? request
            : request with { Items = items.Select(item => new RefundItemV1(item.BillItemId, item.Quantity, item.RestoreStock)).ToList() };

    private static RefundRequestV1 ToDto(RefundRequest row) => new(
        row.Id, row.BillId, row.PaymentId, row.Amount, row.Method, row.Reason, row.Status, row.RequestedBy,
        row.RequestedAt, row.DecidedBy, row.DecidedAt, row.SlipNumber, BillCancelled: false,
        ApprovedFromAllowance: row.ApprovalMode == "Allowance", TerminalId: row.TerminalId,
        SelfApproved: row.ApprovalMode == "Self");

    private static void EnsureMayDecide(Guid requestedBy, Guid deciderId, bool selfApprovalAllowed)
    {
        if (requestedBy == deciderId && !selfApprovalAllowed)
            throw new RefundSelfDecisionException();
    }

    // The refund slip of a bank POS payment is a bounded code like the payment slip, so a card number cannot be typed into it.
    private static string NormalizeExternalCardSlip(string? slipNumber)
    {
        try
        {
            return ExternalCardTenderStore.NormalizeSlip(slipNumber);
        }
        catch (ExternalCardTenderException exception)
        {
            throw new RefundInputException("The refund slip is not a valid slip number.", "REFUND_TEXT_INVALID", exception.UserMessage);
        }
    }

    private static string RequireText(string? value, int max, string what, string turkishName)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > max)
            throw new RefundInputException(
                $"{what} must be 1 to {max} characters.", "REFUND_TEXT_INVALID",
                $"{turkishName} 1 ile {max} karakter arasında olmalı.");
        return trimmed;
    }
}
