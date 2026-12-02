using ALKAROS.Kitchen.PhysicalPrintRecovery;
using ALKAROS.Kitchen.PrintQueue;
using ALKAROS.Kitchen.Routing;
using ALKAROS.Kitchen.TicketLifecycle;
using Xunit;

namespace ALKAROS.Host.Experience.KitchenOperations.Tests;

/// <summary>
/// V1-RMD-130: found by an independent audit (2026-09-09) — a kitchen
/// ticket never got a print job at all (nothing called
/// IPrintQueueService.EnqueueTicketPrintJobAsync in production). These
/// tests cover the bridge step that closes that gap, against real Postgres.
/// The dispatch-to-real-printer step itself is covered separately
/// (TcpEscPosPrinterTransportTests, PostgresPrintQueueIntegrationTests'
/// ProcessEligibleJobsRoutesAnUncertainTransmissionToOperatorReviewInsteadOfRetrying).
/// </summary>
[Collection("Kitchen print dispatch PostgreSQL")]
public sealed class KitchenPrintDispatchHostedServiceTests : IAsyncLifetime
{
    private readonly KitchenOperationsTestDatabase _database = new();
    private PostgresKitchenTicketRepository _ticketRepository = null!;
    private PostgresPrinterRepository _printerRepository = null!;
    private PostgresPrintQueueRepository _printQueueRepository = null!;
    private PrintQueueService _printQueueService = null!;

    public async Task InitializeAsync()
    {
        await _database.InitializeAsync();
        _ticketRepository = new PostgresKitchenTicketRepository(_database.DataSource);
        _printerRepository = new PostgresPrinterRepository(_database.DataSource);
        _printQueueRepository = new PostgresPrintQueueRepository(_database.DataSource);
        _printQueueService = new PrintQueueService(_printQueueRepository);
    }

    public Task DisposeAsync() => _database.DisposeAsync();

    [Fact]
    public async Task BridgesATicketToOnePrintJobPerActivePrinterAtItsStation()
    {
        var tableId = Guid.NewGuid();
        var (ticketId, printerId, _) = await _database.SeedTicketAwaitingPrintJobAsync(tableId, "T-42");

        var bridged = await KitchenPrintDispatchHostedService.BridgeUnprintedTicketsAsync(
            _database.DataSource, _ticketRepository, _printerRepository, _printQueueService, CancellationToken.None);

        Assert.Equal(1, bridged);

        var jobs = await _printQueueRepository.GetByTicketIdAsync(ticketId);
        var job = Assert.Single(jobs);
        Assert.Equal(printerId, job.PrinterId);
        Assert.Equal(PrintJobStatus.Pending, job.Status);
        Assert.Contains("Bridge test item", job.Payload);
        Assert.Contains("T-42", job.Payload);
        Assert.Contains("ORD-", job.Payload);
    }

    [Fact]
    public async Task RunningTheBridgeTwiceDoesNotDuplicatePrintJobs()
    {
        var (ticketId, _, _) = await _database.SeedTicketAwaitingPrintJobAsync();

        await KitchenPrintDispatchHostedService.BridgeUnprintedTicketsAsync(
            _database.DataSource, _ticketRepository, _printerRepository, _printQueueService, CancellationToken.None);
        var secondPassBridged = await KitchenPrintDispatchHostedService.BridgeUnprintedTicketsAsync(
            _database.DataSource, _ticketRepository, _printerRepository, _printQueueService, CancellationToken.None);

        // The second pass finds no candidate tickets at all: the first pass's
        // job already exists, so the ticket no longer matches
        // "NOT EXISTS (print_jobs WHERE ticket_id = ...)".
        Assert.Equal(0, secondPassBridged);
        var jobs = await _printQueueRepository.GetByTicketIdAsync(ticketId);
        Assert.Single(jobs);
    }

    [Fact]
    public async Task ATicketAtAStationWithNoActivePrinterIsNotBridged()
    {
        var (ticketId, printerId, _) = await _database.SeedTicketAwaitingPrintJobAsync();
        await _database.ExecuteAsync($"UPDATE kitchen.printers SET is_active = FALSE WHERE id = '{printerId:D}';");

        var bridged = await KitchenPrintDispatchHostedService.BridgeUnprintedTicketsAsync(
            _database.DataSource, _ticketRepository, _printerRepository, _printQueueService, CancellationToken.None);

        Assert.Equal(0, bridged);
        Assert.Empty(await _printQueueRepository.GetByTicketIdAsync(ticketId));
    }

    [Fact]
    public async Task TicketsAtAStationWithNoActivePrinterDoNotKeepAnotherStationsTicketOutOfTheBatch()
    {
        // 50 is the batch size: older tickets that can never get a job must not fill it.
        for (var i = 0; i < 50; i++)
        {
            var (_, unusedPrinterId, _) = await _database.SeedTicketAwaitingPrintJobAsync();
            await _database.ExecuteAsync($"UPDATE kitchen.printers SET is_active = FALSE WHERE id = '{unusedPrinterId:D}';");
        }

        var (ticketId, _, _) = await _database.SeedTicketAwaitingPrintJobAsync();

        var bridged = await KitchenPrintDispatchHostedService.BridgeUnprintedTicketsAsync(
            _database.DataSource, _ticketRepository, _printerRepository, _printQueueService, CancellationToken.None);

        Assert.Equal(1, bridged);
        Assert.Single(await _printQueueRepository.GetByTicketIdAsync(ticketId));
    }

    [Fact]
    public async Task ATicketThatIsAlreadyReadyIsNotBridged()
    {
        var (ticketId, _, _) = await _database.SeedTicketAwaitingPrintJobAsync();
        await _database.ExecuteAsync($"UPDATE kitchen.kitchen_tickets SET status = 'Ready' WHERE id = '{ticketId:D}';");

        var bridged = await KitchenPrintDispatchHostedService.BridgeUnprintedTicketsAsync(
            _database.DataSource, _ticketRepository, _printerRepository, _printQueueService, CancellationToken.None);

        Assert.Equal(0, bridged);
        Assert.Empty(await _printQueueRepository.GetByTicketIdAsync(ticketId));
    }

    [Fact]
    public async Task TicketsOlderThanTheWindowAreNeverSentWhenThePrinterIsDefinedLater()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var transport = new RecordingTransport();
        var (oldTicketId, _, _) = await _database.SeedTicketAwaitingPrintJobAsync(tableNumber: "ESKI");
        var (newTicketId, _, _) = await _database.SeedTicketAwaitingPrintJobAsync(tableNumber: "YENI");
        // The job is created by the pass itself, so its own creation time is fresh; only the ticket's age decides.
        await BackdateTicketAsync(oldTicketId, clock, TimeSpan.FromHours(2) + TimeSpan.FromMinutes(30));

        await RunDispatchPassAsync(clock, transport);

        var oldJob = Assert.Single(await _printQueueRepository.GetByTicketIdAsync(oldTicketId));
        Assert.Equal(PrintJobStatus.Expired, oldJob.Status);
        var newJob = Assert.Single(await _printQueueRepository.GetByTicketIdAsync(newTicketId));
        Assert.Equal(PrintJobStatus.Printed, newJob.Status);
        var sent = Assert.Single(transport.Sent);
        Assert.Equal(newJob.Payload, sent);
    }

    [Fact]
    public async Task ATicketOneMinuteInsideTheWindowIsSentAndOneOneMinuteOutsideExpires()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var transport = new RecordingTransport();
        var (insideTicketId, _, _) = await _database.SeedTicketAwaitingPrintJobAsync(tableNumber: "ICERDE");
        var (outsideTicketId, _, _) = await _database.SeedTicketAwaitingPrintJobAsync(tableNumber: "DISARIDA");
        await BackdateTicketAsync(insideTicketId, clock, TimeSpan.FromHours(2) - TimeSpan.FromMinutes(1));
        await BackdateTicketAsync(outsideTicketId, clock, TimeSpan.FromHours(2) + TimeSpan.FromMinutes(1));

        await RunDispatchPassAsync(clock, transport);

        var inside = Assert.Single(await _printQueueRepository.GetByTicketIdAsync(insideTicketId));
        var outside = Assert.Single(await _printQueueRepository.GetByTicketIdAsync(outsideTicketId));
        Assert.Equal((PrintJobStatus.Printed, PrintJobStatus.Expired), (inside.Status, outside.Status));
        Assert.Equal(inside.Payload, Assert.Single(transport.Sent));
    }

    [Fact]
    public async Task OnlyNeverTransmittedJobsOfAStaleTicketExpire()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var (failedTicketId, _, _) = await _database.SeedTicketAwaitingPrintJobAsync(tableNumber: "BASARISIZ");
        var (printedTicketId, _, _) = await _database.SeedTicketAwaitingPrintJobAsync(tableNumber: "BASILDI");
        var (leasedTicketId, _, _) = await _database.SeedTicketAwaitingPrintJobAsync(tableNumber: "KIRALI");
        var (reviewTicketId, _, _) = await _database.SeedTicketAwaitingPrintJobAsync(tableNumber: "INCELEME");
        var (printingTicketId, _, _) = await _database.SeedTicketAwaitingPrintJobAsync(tableNumber: "BASILIYOR");
        var staleTicketIds = new[] { failedTicketId, printedTicketId, leasedTicketId, reviewTicketId, printingTicketId };
        foreach (var ticketId in staleTicketIds)
            await BackdateTicketAsync(ticketId, clock, TimeSpan.FromHours(3));
        await KitchenPrintDispatchHostedService.BridgeUnprintedTicketsAsync(
            _database.DataSource, _ticketRepository, _printerRepository, _printQueueService, CancellationToken.None);
        await SetJobStatusAsync(failedTicketId, "Failed");
        await SetJobStatusAsync(printedTicketId, "Printed");
        await SetJobStatusAsync(leasedTicketId, "Leased");
        await SetJobStatusAsync(reviewTicketId, "AwaitingOperatorReview");
        await SetJobStatusAsync(printingTicketId, "Printing");

        await _printQueueService.ExpireStaleJobsAsync(clock.GetUtcNow() - TimeSpan.FromHours(2), clock.GetUtcNow());

        Assert.Equal(PrintJobStatus.Expired, await StatusOfTicketJobAsync(failedTicketId));
        Assert.Equal(PrintJobStatus.Printed, await StatusOfTicketJobAsync(printedTicketId));
        Assert.Equal(PrintJobStatus.Leased, await StatusOfTicketJobAsync(leasedTicketId));
        Assert.Equal(PrintJobStatus.AwaitingOperatorReview, await StatusOfTicketJobAsync(reviewTicketId));
        Assert.Equal(PrintJobStatus.Printing, await StatusOfTicketJobAsync(printingTicketId));
    }

    [Fact]
    public async Task ALeaseLeftBehindByACrashedWorkerOnAStaleTicketIsNotSent()
    {
        var clock = new FixedClock(DateTimeOffset.UtcNow);
        var transport = new RecordingTransport();
        var (ticketId, _, _) = await _database.SeedTicketAwaitingPrintJobAsync(tableNumber: "KIRALI");
        await BackdateTicketAsync(ticketId, clock, TimeSpan.FromHours(3));
        await KitchenPrintDispatchHostedService.BridgeUnprintedTicketsAsync(
            _database.DataSource, _ticketRepository, _printerRepository, _printQueueService, CancellationToken.None);
        await _database.ExecuteAsync(
            $"UPDATE kitchen.print_jobs SET status = 'Leased', leased_by = 'crashed-worker', lease_expires_at = now() - interval '1 minute' WHERE ticket_id = '{ticketId:D}';");

        await RunDispatchPassAsync(clock, transport);

        Assert.Equal(PrintJobStatus.Expired, await StatusOfTicketJobAsync(ticketId));
        Assert.Empty(transport.Sent);
    }

    private async Task SetJobStatusAsync(Guid ticketId, string status) =>
        await _database.ExecuteAsync($"UPDATE kitchen.print_jobs SET status = '{status}' WHERE ticket_id = '{ticketId:D}';");

    private async Task<PrintJobStatus> StatusOfTicketJobAsync(Guid ticketId) =>
        Assert.Single(await _printQueueRepository.GetByTicketIdAsync(ticketId)).Status;

    private async Task BackdateTicketAsync(Guid ticketId, TimeProvider clock, TimeSpan age)
    {
        var createdAt = (clock.GetUtcNow() - age).ToString("O");
        await _database.ExecuteAsync($"UPDATE kitchen.kitchen_tickets SET created_at = '{createdAt}' WHERE id = '{ticketId:D}';");
    }

    private Task RunDispatchPassAsync(TimeProvider clock, IPrinterTransport transport) =>
        KitchenPrintDispatchHostedService.DispatchPassAsync(
            _database.DataSource,
            _ticketRepository,
            _printerRepository,
            _printQueueService,
            new PhysicalPrintRecoveryService(new PostgresPhysicalPrintRecoveryRepository(_database.DataSource)),
            transport,
            clock,
            "dispatch-test-worker",
            CancellationToken.None);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class RecordingTransport : IPrinterTransport
    {
        public List<string> Sent { get; } = [];

        public Task SendAsync(string ipAddress, int port, string payload, PrinterProfile? profile = null, CancellationToken ct = default)
        {
            Sent.Add(payload);
            return Task.CompletedTask;
        }
    }
}

[CollectionDefinition("Kitchen print dispatch PostgreSQL", DisableParallelization = true)]
public sealed class KitchenPrintDispatchPostgresqlDefinition;
