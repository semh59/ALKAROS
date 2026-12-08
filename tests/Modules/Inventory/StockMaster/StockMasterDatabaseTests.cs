using ALKAROS.Inventory.ModifierStock;
using ALKAROS.Measurements;
using ALKAROS.TestHelpers;
using FluentAssertions;
using Npgsql;
using Xunit;

namespace ALKAROS.Inventory.StockMaster.Tests;

public sealed class StockMasterTestDb : PgTestDatabase
{
    public StockMasterTestDb() : base("alkaros_inv_stock_test_") { }

    protected override async Task ApplySqlAsync()
    {
        var migration059 = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "059-stock-master.up.sql");
        var sql059 = await File.ReadAllTextAsync(migration059);
        await RunAsync(DataSource, sql059);

        var migration118 = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "118-stock-items-reorder-point.up.sql");
        var sql118 = await File.ReadAllTextAsync(migration118);
        await RunAsync(DataSource, sql118);

        await ApplyModifierMappingsAsync();
    }

    /// <summary>The modifier rules read modifier_stock_mappings, whose foreign key blocks dropping stock_items.</summary>
    private async Task ApplyModifierMappingsAsync()
    {
        var modifierMappings = Directory.GetFiles(
            Path.Combine(FindRepositoryRoot(), "database", "migrations"), "095-modifier-stock-mappings.up.sql", SearchOption.AllDirectories);
        await RunAsync(DataSource, await File.ReadAllTextAsync(modifierMappings.Single()));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "database", "MigrationComposition", "order.json")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Repository root was not found from the test output directory.");
    }

    public async Task RollbackMigration059Async()
    {
        var downSqlPath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "059-stock-master.down.sql");
        await RunAsync(DataSource, "DROP TABLE IF EXISTS inventory.modifier_stock_mappings;");
        var downSql = await File.ReadAllTextAsync(downSqlPath);
        await RunAsync(DataSource, downSql);
    }

    public async Task ReapplyMigration059Async()
    {
        var migration059 = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "059-stock-master.up.sql");
        var sql059 = await File.ReadAllTextAsync(migration059);
        await RunAsync(DataSource, sql059);

        // 059's down.sql drops inventory.stock_items outright, so reapplying
        // 059 alone recreates it WITHOUT 118's reorder_point column —
        // reapply 118 too, or every test running after this one in the
        // shared class fixture hits "column reorder_point does not exist".
        var migration118 = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "118-stock-items-reorder-point.up.sql");
        var sql118 = await File.ReadAllTextAsync(migration118);
        await RunAsync(DataSource, sql118);
        await ApplyModifierMappingsAsync();
    }
}

public sealed class StockMasterDatabaseTests : IClassFixture<StockMasterTestDb>
{
    private readonly StockMasterTestDb _db;
    private readonly PostgresStockLocationRepository _locationRepo;
    private readonly PostgresStockItemRepository _itemRepo;
    private readonly PostgresProductStockMappingRepository _mappingRepo;
    private readonly PostgresModifierStockMappingRepository _modifierRepo;
    private readonly StockMasterService _service;

    public StockMasterDatabaseTests(StockMasterTestDb db)
    {
        _db = db;
        _locationRepo = new PostgresStockLocationRepository(db.DataSource);
        _itemRepo = new PostgresStockItemRepository(db.DataSource);
        _mappingRepo = new PostgresProductStockMappingRepository(db.DataSource);
        _modifierRepo = new PostgresModifierStockMappingRepository(db.DataSource);
        _service = new StockMasterService(_locationRepo, _itemRepo, _mappingRepo, new UnitConverter(), _modifierRepo);
    }

    private async Task<Guid> CreateLocationAsync()
    {
        var code = "LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        return (await _service.CreateLocationAsync(code, "Depo", StockLocationType.Warehouse)).Id;
    }

    [Fact]
    public async Task CreateLocationAndRetrievePersistsCorrectly()
    {
        var code = "LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var loc = await _service.CreateLocationAsync(code, "Cold Room 1", StockLocationType.ColdStorage);

        var loaded = await _locationRepo.GetByIdAsync(loc.Id);
        loaded.Should().NotBeNull();
        loaded!.Code.Should().Be(code);
        loaded.Name.Should().Be("Cold Room 1");
        loaded.LocationType.Should().Be(StockLocationType.ColdStorage);
        loaded.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task DuplicateLocationCodeThrowsDuplicateStockLocationException()
    {
        var code = "LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        await _service.CreateLocationAsync(code, "Warehouse A", StockLocationType.Warehouse);

        var act = () => _service.CreateLocationAsync(code, "Warehouse Duplicate", StockLocationType.Warehouse);
        await act.Should().ThrowAsync<DuplicateStockLocationException>()
            .WithMessage("*already exists*");
    }

    [Fact]
    public async Task CreateStockItemWithDefaultLocationPersistsAndLoadsCorrectly()
    {
        var locCode = "LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var loc = await _service.CreateLocationAsync(locCode, "Kitchen Store", StockLocationType.Kitchen);

        var itemCode = "SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var item = await _service.CreateStockItemAsync(
            code: itemCode,
            name: "Tomato Paste",
            itemType: StockItemType.RawMaterial,
            trackingUnitCode: "kg",
            defaultLocationId: loc.Id);

        var loaded = await _itemRepo.GetByIdAsync(item.Id);
        loaded.Should().NotBeNull();
        loaded!.Code.Should().Be(itemCode);
        loaded.Name.Should().Be("Tomato Paste");
        loaded.ItemType.Should().Be(StockItemType.RawMaterial);
        loaded.TrackingUnitCode.Should().Be("kg");
        loaded.DefaultLocationId.Should().Be(loc.Id);
        loaded.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task ValidateMovementTargetRejectsInactiveItemOrLocation()
    {
        var locCode = "LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var loc = await _service.CreateLocationAsync(locCode, "Test Loc", StockLocationType.Warehouse, isActive: true);

        var itemCode = "SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var item = await _service.CreateStockItemAsync(itemCode, "Item 1", StockItemType.Packaging, "piece", isActive: false);

        var act = () => _service.ValidateMovementTargetAsync(item.Id, loc.Id);
        await act.Should().ThrowAsync<InactiveStockItemException>();
    }

    [Fact]
    public async Task ProductStockMappingPersistsAndLoadsCorrectly()
    {
        var itemCode = "SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var item = await _service.CreateStockItemAsync(itemCode, "Burger Bun", StockItemType.RawMaterial, "piece", await CreateLocationAsync());

        var productId = Guid.NewGuid();
        var mapping = await _service.AssignProductToStockItemAsync(productId, item.Id, quantityMultiplier: 1.0m, notes: "Single bun");

        var loaded = await _mappingRepo.GetByProductIdAsync(productId);
        loaded.Should().HaveCount(1);
        loaded[0].StockItemId.Should().Be(item.Id);
        loaded[0].QuantityMultiplier.Should().Be(1.0m);
        loaded[0].Notes.Should().Be("Single bun");
    }

    [Fact]
    public async Task DeletingStockItemReferencedByProductMappingThrowsForeignKeyRestriction()
    {
        var itemCode = "SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var item = await _service.CreateStockItemAsync(itemCode, "Patty", StockItemType.Portion, "portion", await CreateLocationAsync());

        var productId = Guid.NewGuid();
        await _service.AssignProductToStockItemAsync(productId, item.Id, quantityMultiplier: 1.0m);

        var act = () => _itemRepo.DeleteAsync(item.Id);
        await act.Should().ThrowAsync<PostgresException>()
            .Where(e => e.SqlState == "23503" || e.SqlState == "23001");
    }

    [Fact]
    public async Task AssignModifierRefusesAnItemWithoutADefaultLocationAndPersistsWhenItHasOne()
    {
        var withoutLocation = await _service.CreateStockItemAsync("SKU-" + Guid.NewGuid().ToString("N")[..8], "Peynir", StockItemType.RawMaterial, "kg");
        var modifierId = Guid.NewGuid();

        var act = () => _service.AssignModifierToStockItemAsync(modifierId, withoutLocation.Id);
        await act.Should().ThrowAsync<StockItemHasNoDefaultLocationException>();

        var withLocation = await _service.CreateStockItemAsync(
            "SKU-" + Guid.NewGuid().ToString("N")[..8], "Peynir", StockItemType.RawMaterial, "kg", await CreateLocationAsync());
        await _service.AssignModifierToStockItemAsync(modifierId, withLocation.Id, 2m);

        var loaded = await _modifierRepo.GetByModifierIdAsync(modifierId);
        loaded.Should().ContainSingle(m => m.StockItemId == withLocation.Id && m.QuantityMultiplier == 2m);
    }

    [Fact]
    public async Task ClearingTheDefaultLocationIsRefusedWhileAModifierIsMapped()
    {
        var location = await CreateLocationAsync();
        var item = await _service.CreateStockItemAsync(
            "SKU-" + Guid.NewGuid().ToString("N")[..8], "Sos", StockItemType.RawMaterial, "kg", location);
        await _service.AssignModifierToStockItemAsync(Guid.NewGuid(), item.Id);

        var act = () => _service.SetDefaultLocationAsync(item.Id, null);

        await act.Should().ThrowAsync<StockItemDefaultLocationRequiredException>();
        (await _itemRepo.GetByIdAsync(item.Id))!.DefaultLocationId.Should().Be(location);
    }

    [Fact]
    public async Task UnlocatedMappingsListProductAndModifierRowsOfItemsWithoutALocation()
    {
        var location = await CreateLocationAsync();
        var item = await _service.CreateStockItemAsync(
            "SKU-" + Guid.NewGuid().ToString("N")[..8], "Ekmek", StockItemType.RawMaterial, "kg", location);
        var productId = Guid.NewGuid();
        var modifierId = Guid.NewGuid();
        await _service.AssignProductToStockItemAsync(productId, item.Id);
        await _service.AssignModifierToStockItemAsync(modifierId, item.Id);

        // Rows written before the rule existed: the location is cleared directly in the database.
        await using (var command = _db.DataSource.CreateCommand("UPDATE inventory.stock_items SET default_location_id = NULL WHERE id = @id"))
        {
            command.Parameters.AddWithValue("id", item.Id);
            await command.ExecuteNonQueryAsync();
        }

        var gaps = await _service.GetUnlocatedStockMappingsAsync();

        gaps.Should().Contain(g => g.Kind == "product" && g.MappedId == productId && g.StockItemId == item.Id && g.StockItemName == "Ekmek");
        gaps.Should().Contain(g => g.Kind == "modifier" && g.MappedId == modifierId && g.StockItemId == item.Id && g.StockItemName == "Ekmek");
    }

    [Fact]
    public async Task ReorderPointPersistsAcrossCreateAndUpdate()
    {
        var itemCode = "SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var item = await _service.CreateStockItemAsync(itemCode, "Reorder Point Item", StockItemType.RawMaterial, "kg");

        var loaded = await _itemRepo.GetByIdAsync(item.Id);
        loaded!.ReorderPoint.Should().BeNull();

        var updated = await _service.SetReorderPointAsync(item.Id, 12.5m);
        updated.ReorderPoint.Should().Be(12.5m);

        var reloaded = await _itemRepo.GetByIdAsync(item.Id);
        reloaded!.ReorderPoint.Should().Be(12.5m);

        var cleared = await _service.SetReorderPointAsync(item.Id, null);
        cleared.ReorderPoint.Should().BeNull();
        (await _itemRepo.GetByIdAsync(item.Id))!.ReorderPoint.Should().BeNull();
    }

    [Fact]
    public async Task DefaultLocationCanBeChangedAndClearedAfterCreation()
    {
        var first = await _service.CreateLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Depo 1", StockLocationType.Warehouse);
        var second = await _service.CreateLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Depo 2", StockLocationType.ColdStorage);
        var item = await _service.CreateStockItemAsync(
            "SKU-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(), "Default Location Item", StockItemType.RawMaterial, "kg", first.Id);

        await _service.SetDefaultLocationAsync(item.Id, second.Id);
        (await _itemRepo.GetByIdAsync(item.Id))!.DefaultLocationId.Should().Be(second.Id);

        await _service.SetDefaultLocationAsync(item.Id, null);
        (await _itemRepo.GetByIdAsync(item.Id))!.DefaultLocationId.Should().BeNull();
    }

    [Fact]
    public async Task Migration059RollbackAndReapplyWorksCleanly()
    {
        await _db.RollbackMigration059Async();
        await _db.ReapplyMigration059Async();

        await using var cmd = _db.DataSource.CreateCommand("SELECT count(*) FROM inventory.stock_items;");
        var count = await cmd.ExecuteScalarAsync();
        count.Should().NotBeNull();
    }
}
