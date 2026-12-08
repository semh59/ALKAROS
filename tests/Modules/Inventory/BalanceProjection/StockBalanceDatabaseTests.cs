using ALKAROS.Inventory.ModifierStock;
using ALKAROS.Inventory.MovementLedger;
using ALKAROS.Inventory.StockMaster;
using ALKAROS.Measurements;
using ALKAROS.TestHelpers;
using FluentAssertions;
using Npgsql;
using Xunit;

namespace ALKAROS.Inventory.BalanceProjection.Tests;

public sealed class StockBalanceTestDb : PgTestDatabase
{
    public StockBalanceTestDb() : base("alkaros_inv_bal_test_") { }

    protected override async Task ApplySqlAsync()
    {
        var migration059 = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "059-stock-master.up.sql");
        var sql059 = await File.ReadAllTextAsync(migration059);
        await RunAsync(DataSource, sql059);

        var migration118 = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "118-stock-items-reorder-point.up.sql");
        await RunAsync(DataSource, await File.ReadAllTextAsync(migration118));

        var migration060 = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "060-stock-movements.up.sql");
        var sql060 = await File.ReadAllTextAsync(migration060);
        await RunAsync(DataSource, sql060);

        var migration061 = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "061-stock-balances.up.sql");
        var sql061 = await File.ReadAllTextAsync(migration061);
        await RunAsync(DataSource, sql061);
    }

    public async Task RollbackMigration061Async()
    {
        var downSqlPath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "061-stock-balances.down.sql");
        var downSql = await File.ReadAllTextAsync(downSqlPath);
        await RunAsync(DataSource, downSql);
    }

    public async Task ReapplyMigration061Async()
    {
        var migration061 = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "061-stock-balances.up.sql");
        var sql061 = await File.ReadAllTextAsync(migration061);
        await RunAsync(DataSource, sql061);
    }
}

public sealed class StockBalanceDatabaseTests : IClassFixture<StockBalanceTestDb>
{
    private readonly StockBalanceTestDb _db;
    private readonly PostgresStockLocationRepository _locationRepo;
    private readonly PostgresStockItemRepository _itemRepo;
    private readonly PostgresStockMovementRepository _movementRepo;
    private readonly PostgresStockBalanceRepository _balanceRepo;
    private readonly StockBalanceProjector _projector;
    private readonly StockMasterService _masterService;
    private readonly StockMovementService _movementService;

    public StockBalanceDatabaseTests(StockBalanceTestDb db)
    {
        _db = db;
        _locationRepo = new PostgresStockLocationRepository(db.DataSource);
        _itemRepo = new PostgresStockItemRepository(db.DataSource);
        _movementRepo = new PostgresStockMovementRepository(db.DataSource);
        _balanceRepo = new PostgresStockBalanceRepository(db.DataSource);
        _projector = new StockBalanceProjector(_balanceRepo, _movementRepo, _locationRepo);

        var unitConverter = new UnitConverter();
        var mappingRepo = new PostgresProductStockMappingRepository(db.DataSource);
        _masterService = new StockMasterService(_locationRepo, _itemRepo, mappingRepo, unitConverter, new PostgresModifierStockMappingRepository(db.DataSource));
        _movementService = new StockMovementService(_movementRepo, _itemRepo, _locationRepo, unitConverter);
    }

    [Fact]
    public async Task ApplyOnHandDeltaCreatesAndUpdatesBalancesAccurately()
    {
        var locCode = "LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var loc = await _masterService.CreateLocationAsync(locCode, "Kitchen Store", StockLocationType.Kitchen);

        var itemCode = "SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var item = await _masterService.CreateStockItemAsync(itemCode, "Olive Oil", StockItemType.RawMaterial, "l");

        // 1. First delta (+50)
        var b1 = await _balanceRepo.ApplyOnHandDeltaAsync(item.Id, loc.Id, 50m);
        b1.OnHandQuantity.Should().Be(50m);
        b1.RowVersion.Should().Be(1);

        // 2. Second delta (-12.5)
        var b2 = await _balanceRepo.ApplyOnHandDeltaAsync(item.Id, loc.Id, -12.5m);
        b2.OnHandQuantity.Should().Be(37.5m);
        b2.RowVersion.Should().Be(2);

        // 3. Retrieve
        var loaded = await _balanceRepo.GetByItemAndLocationAsync(item.Id, loc.Id);
        loaded.Should().NotBeNull();
        loaded!.OnHandQuantity.Should().Be(37.5m);
        loaded.RowVersion.Should().Be(2);
    }

    /// <summary>
    /// V1-RMD-425 (V1-RMD-398 mutation N02): a guarded decrease that would go negative is refused by the statement's
    /// own WHERE guard, which leaves the caller's transaction usable. The table's CHECK constraint would also refuse
    /// it, but a CHECK violation aborts the whole transaction, so the caller's next write would fail.
    /// </summary>
    [Fact]
    public async Task ARefusedGuardedDecreaseLeavesTheCallersTransactionUsable()
    {
        var loc = await _masterService.CreateLocationAsync(
            "LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Guard Store", StockLocationType.Kitchen);
        var item = await _masterService.CreateStockItemAsync(
            "SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Guard Flour", StockItemType.RawMaterial, "kg");
        await _balanceRepo.ApplyOnHandDeltaAsync(item.Id, loc.Id, 5m);

        await using (var connection = await _db.DataSource.OpenConnectionAsync())
        await using (var transaction = await connection.BeginTransactionAsync())
        {
            var refused = await _balanceRepo.TryApplyGuardedOnHandDeltaAsync(item.Id, loc.Id, -6m, connection, transaction);
            refused.Should().BeNull();

            var applied = await _balanceRepo.TryApplyGuardedOnHandDeltaAsync(item.Id, loc.Id, -2m, connection, transaction);
            applied!.OnHandQuantity.Should().Be(3m);
            await transaction.CommitAsync();
        }

        (await _balanceRepo.GetByItemAndLocationAsync(item.Id, loc.Id))!.OnHandQuantity.Should().Be(3m);
    }

    [Fact]
    public async Task ConcurrentWritersApplyingDeltasProduceExactNetSumWithoutLostUpdates()
    {
        var locCode = "LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var loc = await _masterService.CreateLocationAsync(locCode, "Warehouse 1", StockLocationType.Warehouse);

        var itemCode = "SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var item = await _masterService.CreateStockItemAsync(itemCode, "Rice", StockItemType.RawMaterial, "kg");

        // Concurrently run 10 tasks, each applying +2.5m
        const int taskCount = 10;
        const decimal deltaPerTask = 2.5m;
        var tasks = Enumerable.Range(0, taskCount)
            .Select(_ => _balanceRepo.ApplyOnHandDeltaAsync(item.Id, loc.Id, deltaPerTask))
            .ToArray();

        await Task.WhenAll(tasks);

        var finalBalance = await _balanceRepo.GetByItemAndLocationAsync(item.Id, loc.Id);
        finalBalance.Should().NotBeNull();
        // 10 * 2.5m = 25m
        finalBalance!.OnHandQuantity.Should().Be(taskCount * deltaPerTask);
        finalBalance.RowVersion.Should().Be(taskCount);
    }

    [Fact]
    public async Task RebuildSucceedsForALocationWithMoreMovementsThanTheUnpagedCap()
    {
        var loc = await _masterService.CreateLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Big Store", StockLocationType.Warehouse);
        var item = await _masterService.CreateStockItemAsync("SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Rice", StockItemType.RawMaterial, "kg");

        await using (var cmd = _db.DataSource.CreateCommand(@"
            INSERT INTO inventory.stock_movements (
                stock_movement_id, stock_item_id, stock_location_id, movement_type, direction,
                quantity, unit_code, source_type, source_reference_id, reason, created_by, created_at)
            SELECT gen_random_uuid(), $1, $2, 'PurchaseReceipt', 'In', 1, 'kg', 'PurchaseOrder', gen_random_uuid(), NULL, NULL, NOW()
            FROM generate_series(1, 5100);"))
        {
            cmd.Parameters.AddWithValue(item.Id);
            cmd.Parameters.AddWithValue(loc.Id);
            await cmd.ExecuteNonQueryAsync();
        }

        var report = await _projector.RebuildAllBalancesAsync();

        report.TotalMovementsProcessed.Should().BeGreaterThanOrEqualTo(5100);
        (await _balanceRepo.GetByItemAndLocationAsync(item.Id, loc.Id))!.OnHandQuantity.Should().Be(5100m);
    }

    [Fact]
    public async Task RebuildKeepsExistingBalancesWhenTheLedgerCannotBeRead()
    {
        var loc = await _masterService.CreateLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Keep Store", StockLocationType.Warehouse);
        var item = await _masterService.CreateStockItemAsync("SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Salt", StockItemType.RawMaterial, "kg");
        await _balanceRepo.SetExactBalanceAsync(item.Id, loc.Id, 42m);

        var failing = FailingLedger.Create();
        var projector = new StockBalanceProjector(_balanceRepo, failing, _locationRepo);

        var act = async () => await projector.RebuildAllBalancesAsync();

        await act.Should().ThrowAsync<InvalidOperationException>();
        (await _balanceRepo.GetByItemAndLocationAsync(item.Id, loc.Id))!.OnHandQuantity.Should().Be(42m);
    }

    [Fact]
    public async Task ReplacingBalancesKeepsTheOldBalancesAndReservationsWhenAWriteFails()
    {
        var loc = await _masterService.CreateLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Atomic Store", StockLocationType.Warehouse);
        var item = await _masterService.CreateStockItemAsync("SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Flour", StockItemType.RawMaterial, "kg");
        await _balanceRepo.SetExactBalanceAsync(item.Id, loc.Id, 42m);
        await _balanceRepo.RestoreReservedQuantityAsync(item.Id, loc.Id, 3m);
        var sums = new[]
        {
            new LedgerBalanceSum(item.Id, loc.Id, 10m, 1),
            new LedgerBalanceSum(Guid.NewGuid(), loc.Id, 5m, 1), // no such stock item: the insert breaks the foreign key
        };

        var act = async () => await ((IStockBalanceRepository)_balanceRepo).ReplaceAllBalancesAsync(sums);

        await act.Should().ThrowAsync<PostgresException>();
        var kept = await _balanceRepo.GetByItemAndLocationAsync(item.Id, loc.Id);
        kept.Should().NotBeNull();
        kept!.OnHandQuantity.Should().Be(42m);
        kept.ReservedQuantity.Should().Be(3m);
    }

    public class FailingLedger : System.Reflection.DispatchProxy
    {
        public static IStockMovementRepository Create() => Create<IStockMovementRepository, FailingLedger>();

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
            => throw new InvalidOperationException("Ledger cannot be read.");
    }

    [Fact]
    public async Task FullLedgerRebuildFromDatabaseMovementsReconcilesAccurately()
    {
        var locCode = "LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var loc = await _masterService.CreateLocationAsync(locCode, "Cold Store", StockLocationType.ColdStorage);

        var itemCode = "SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var item = await _masterService.CreateStockItemAsync(itemCode, "Butter", StockItemType.RawMaterial, "kg");

        // Record movements in ledger
        var m1 = await _movementService.RecordMovementAsync(item.Id, loc.Id, StockMovementType.PurchaseReceipt, 100m, "kg", StockMovementSourceType.PurchaseOrder);
        var m2 = await _movementService.RecordMovementAsync(item.Id, loc.Id, StockMovementType.Consumption, 25m, "kg", StockMovementSourceType.Order);
        var m3 = await _movementService.RecordMovementAsync(item.Id, loc.Id, StockMovementType.Waste, 5m, "kg", StockMovementSourceType.WasteRecord);
        await _movementService.ReverseMovementAsync(m3.Id, "Waste cancelled"); // Reversal cancels waste (+5)

        // Project balances naturally
        await _projector.ApplyMovementAsync(m1);
        await _projector.ApplyMovementAsync(m2);

        // Artificially corrupt the projected balance to test rebuild reconciliation
        await _balanceRepo.SetExactBalanceAsync(item.Id, loc.Id, 99999m);
        var corrupted = await _balanceRepo.GetByItemAndLocationAsync(item.Id, loc.Id);
        corrupted!.OnHandQuantity.Should().Be(99999m);

        // Run rebuild
        var report = await _projector.RebuildAllBalancesAsync();
        report.TotalMovementsProcessed.Should().BeGreaterThan(0);

        // Recomputed balance should be: 100 - 25 - 5 + 5 = 75m
        var reconciled = await _balanceRepo.GetByItemAndLocationAsync(item.Id, loc.Id);
        reconciled.Should().NotBeNull();
        reconciled!.OnHandQuantity.Should().Be(75m);

        // Replay single item/location check
        var replayed = await _projector.ReplayBalanceForItemAndLocationAsync(item.Id, loc.Id);
        replayed.Should().Be(75m);
    }

    /// <summary>
    /// V1-RMD-320 (independent 2026-09-26 audit, finding K8): <see cref="StockBalanceProjector.RebuildAllBalancesAsync"/>
    /// deletes the whole <c>inventory.stock_balances</c> table and rebuilds every row from the movement
    /// ledger - before this fix, every fresh row it inserted defaulted <c>reserved_quantity</c> to 0, so
    /// any active reservation silently vanished on every rebuild (currently unreachable from any real
    /// endpoint, but a future maintenance tool wiring this up would have made every reserved portion look
    /// "available" again - a real double-sell risk). Proves a reservation survives a real rebuild against
    /// real Postgres.
    /// </summary>
    [Fact]
    public async Task RebuildAllBalancesPreservesAnActiveReservationInsteadOfSilentlyZeroingIt()
    {
        var locCode = "LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var loc = await _masterService.CreateLocationAsync(locCode, "Kitchen Store", StockLocationType.Kitchen);

        var itemCode = "SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var item = await _masterService.CreateStockItemAsync(itemCode, "Steak", StockItemType.RawMaterial, "kg");

        var purchase = await _movementService.RecordMovementAsync(item.Id, loc.Id, StockMovementType.PurchaseReceipt, 20m, "kg", StockMovementSourceType.PurchaseOrder);
        await _projector.ApplyMovementAsync(purchase);

        // Simulates an active portion reservation the way ReservationBalanceProjector's own repository
        // would (this test project has no dependency on the ReservationBalanceProjection module, so it
        // sets the same column directly rather than pulling that module in just for this).
        await using (var cmd = _db.DataSource.CreateCommand(
            "UPDATE inventory.stock_balances SET reserved_quantity = 6, available_quantity = on_hand_quantity - 6 " +
            "WHERE stock_item_id = $1 AND stock_location_id = $2;"))
        {
            cmd.Parameters.AddWithValue(item.Id);
            cmd.Parameters.AddWithValue(loc.Id);
            await cmd.ExecuteNonQueryAsync();
        }

        var beforeRebuild = await _balanceRepo.GetByItemAndLocationAsync(item.Id, loc.Id);
        beforeRebuild!.ReservedQuantity.Should().Be(6m);

        await _projector.RebuildAllBalancesAsync();

        var afterRebuild = await _balanceRepo.GetByItemAndLocationAsync(item.Id, loc.Id);
        afterRebuild.Should().NotBeNull();
        afterRebuild!.OnHandQuantity.Should().Be(20m, "the on-hand rebuild itself must still work exactly as before");
        afterRebuild.ReservedQuantity.Should().Be(6m, "the reservation must survive the rebuild, not silently zero");
        afterRebuild.AvailableQuantity.Should().Be(14m);
    }

    [Fact]
    public async Task DeletingStockItemReferencedByStockBalanceThrowsForeignKeyRestriction()
    {
        var locCode = "LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var loc = await _masterService.CreateLocationAsync(locCode, "Dry Storage", StockLocationType.DryStorage);

        var itemCode = "SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var item = await _masterService.CreateStockItemAsync(itemCode, "Salt", StockItemType.RawMaterial, "kg");

        await _balanceRepo.ApplyOnHandDeltaAsync(item.Id, loc.Id, 10m);

        var actDelete = () => _itemRepo.DeleteAsync(item.Id);
        await actDelete.Should().ThrowAsync<PostgresException>()
            .Where(e => e.SqlState == "23503" || e.SqlState == "23001");
    }

    [Fact]
    public async Task Migration061RollbackAndReapplyWorksCleanly()
    {
        await _db.RollbackMigration061Async();
        await _db.ReapplyMigration061Async();

        await using var cmd = _db.DataSource.CreateCommand("SELECT count(*) FROM inventory.stock_balances;");
        var count = await cmd.ExecuteScalarAsync();
        count.Should().NotBeNull();
    }
}
