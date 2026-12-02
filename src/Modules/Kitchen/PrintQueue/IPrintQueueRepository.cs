namespace ALKAROS.Kitchen.PrintQueue;

/// <summary>
/// Repository interface for persistent print jobs (kitchen.print_jobs).
/// </summary>
public interface IPrintQueueRepository
{
    Task<PrintJob?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<PrintJob?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken ct = default);
    Task<IReadOnlyList<PrintJob>> GetByTicketIdAsync(Guid ticketId, CancellationToken ct = default);
    Task<PrintJob> EnqueueJobAsync(PrintJob job, CancellationToken ct = default);
    Task<IReadOnlyList<PrintJob>> ClaimEligibleJobsAsync(
        string workerId,
        int batchSize,
        TimeSpan leaseDuration,
        DateTimeOffset now,
        CancellationToken ct = default);
    Task SaveAsync(PrintJob job, CancellationToken ct = default);
    Task<int> RecoverExpiredLeasesAsync(DateTimeOffset now, CancellationToken ct = default);

    /// <summary>
    /// Expires every Pending or Failed job whose ticket was created before <paramref name="ticketCreatedBefore"/>.
    /// The ticket's creation time is the anchor: a job created late (when a printer is defined) still expires.
    /// </summary>
    Task<int> ExpireStaleJobsAsync(DateTimeOffset ticketCreatedBefore, DateTimeOffset now, CancellationToken ct = default);
}
