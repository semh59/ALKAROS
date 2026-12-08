using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using ALKAROS.Measurements;
using ALKAROS.Recipes.Versioning;
using ALKAROS.TestHelpers;
using FluentAssertions;
using Npgsql;
using Xunit;

namespace ALKAROS.Recipes.CostSnapshots.Tests;

public sealed class CostSnapshotsTestDb : PgTestDatabase
{
    public CostSnapshotsTestDb() : base("alkaros_rcp_cost_test_") { }

    protected override async Task ApplySqlAsync()
    {
        // 057: unit conversions
        var sql057 = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "057-unit-conversions.up.sql"));
        await RunAsync(DataSource, sql057);

        // 058: recipe versions
        var sql058 = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "058-recipe-versions.up.sql"));
        await RunAsync(DataSource, sql058);

        // 059: stock master
        var sql059 = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "059-stock-master.up.sql"));
        await RunAsync(DataSource, sql059);

        // 060: stock movements
        var sql060 = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "060-stock-movements.up.sql"));
        await RunAsync(DataSource, sql060);

        // 068: suppliers
        var sql068 = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "068-suppliers.up.sql"));
        await RunAsync(DataSource, sql068);

        // 069: purchase orders and goods receipts
        var sql069 = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "069-purchase-orders-receipts.up.sql"));
        await RunAsync(DataSource, sql069);

        // 070: recipe cost snapshots
        var sql070 = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "070-recipe-cost-snapshots.up.sql"));
        await RunAsync(DataSource, sql070);
    }

    public async Task RollbackMigration070Async()
    {
        var downSql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "070-recipe-cost-snapshots.down.sql"));
        await RunAsync(DataSource, downSql);
    }

    public async Task ReapplyMigration070Async()
    {
        var sql070 = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "070-recipe-cost-snapshots.up.sql"));
        await RunAsync(DataSource, sql070);
    }
}

public sealed class RecipeCostSnapshotDatabaseTests : IClassFixture<CostSnapshotsTestDb>
{
    private readonly CostSnapshotsTestDb _db;
    private readonly PostgresRecipeCostSnapshotRepository _snapshotRepo;
    private readonly PostgresRecipeVersionRepository _versionRepo;
    private readonly PostgresRecipeRepository _recipeRepo;
    private readonly PostgresStockCostResolver _costResolver;
    private readonly UnitConverter _unitConverter;
    private readonly RecipeCostSnapshotService _service;

    public RecipeCostSnapshotDatabaseTests(CostSnapshotsTestDb db)
    {
        _db = db;
        _snapshotRepo = new PostgresRecipeCostSnapshotRepository(db.DataSource);
        _versionRepo = new PostgresRecipeVersionRepository(db.DataSource);
        _recipeRepo = new PostgresRecipeRepository(db.DataSource);
        _costResolver = new PostgresStockCostResolver(db.DataSource);
        _unitConverter = new UnitConverter();
        _service = new RecipeCostSnapshotService(_snapshotRepo, _versionRepo, _costResolver, _unitConverter);
    }

    private async Task<(Guid recipeId, Guid versionId, Guid stockItemId)> SeedRecipeAndItemAsync()
    {
        var recipeId = Guid.NewGuid();
        var recipeCode = "RCP-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var recipe = Recipe.Create(recipeCode, "Tomato Soup");
        await _recipeRepo.AddAsync(recipe);

        var stockItemId = Guid.NewGuid();
        await using var conn = await _db.DataSource.OpenConnectionAsync();
        const string itemSql = @"
INSERT INTO inventory.stock_items (id, code, name, item_type, tracking_unit_code, is_active, row_version)
VALUES ($1, $2, 'Fresh Tomatoes', 'RawMaterial', 'kg', true, 1);";
        await using var itemCmd = new NpgsqlCommand(itemSql, conn);
        itemCmd.Parameters.AddWithValue(stockItemId);
        itemCmd.Parameters.AddWithValue("SKU-" + Guid.NewGuid().ToString("N")[..8]);
        await itemCmd.ExecuteNonQueryAsync();

        var version = RecipeVersion.CreateDraft(
            recipe.Id,
            versionNumber: 1,
            yieldQuantity: 4m,
            yieldUnitCode: "portion");
        version.AddIngredient(stockItemId, 200m, "g", lossPercentage: 5.00m);

        await _versionRepo.AddAsync(version);
        return (recipe.Id, version.Id, stockItemId);
    }

    [Fact]
    public async Task CreateAndRetrieveSnapshotPersistsCorrectly()
    {
        var (_, versionId, stockItemId) = await SeedRecipeAndItemAsync();
        var date = new DateOnly(2026, 8, 10);

        var snapshot = await _service.CreateSnapshotAsync(new CreateSnapshotCommand(
            RecipeVersionId: versionId,
            CostBasisDate: date,
            StockItemUnits: new Dictionary<Guid, string> { [stockItemId] = "kg" },
            FallbackItemCosts: new Dictionary<Guid, decimal> { [stockItemId] = 35.00m }));

        snapshot.Should().NotBeNull();
        snapshot.CalculatedCost.Should().Be(7.35m);
        snapshot.Items.Should().HaveCount(1);
        snapshot.Items[0].EffectiveNativeQuantity.Should().Be(210m);
        snapshot.Items[0].StockQuantity.Should().Be(0.21m);
        snapshot.Items[0].UnitCost.Should().Be(35.00m);
        snapshot.Items[0].LineCost.Should().Be(7.35m);

        var loaded = await _snapshotRepo.GetByIdAsync(snapshot.Id);
        loaded.Should().NotBeNull();
        loaded!.CalculatedCost.Should().Be(7.35m);
        loaded.Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task DuplicateSnapshotForSameVersionAndDateThrowsDuplicateCostSnapshotException()
    {
        var (_, versionId, stockItemId) = await SeedRecipeAndItemAsync();
        var date = new DateOnly(2026, 8, 15);

        var cmd = new CreateSnapshotCommand(
            RecipeVersionId: versionId,
            CostBasisDate: date,
            StockItemUnits: new Dictionary<Guid, string> { [stockItemId] = "kg" },
            FallbackItemCosts: new Dictionary<Guid, decimal> { [stockItemId] = 20.00m });

        await _service.CreateSnapshotAsync(cmd);

        var act = async () => await _service.CreateSnapshotAsync(cmd);
        await act.Should().ThrowAsync<DuplicateCostSnapshotException>();
    }

    [Fact]
    public async Task EffectiveSnapshotReturnsLastSnapshotOnOrBeforeRequestedDate()
    {
        var (_, versionId, stockItemId) = await SeedRecipeAndItemAsync();

        // Snapshot 1: on 2026-08-01 @ 30.00 TRY/kg -> cost 6.30
        await _service.CreateSnapshotAsync(new CreateSnapshotCommand(
            RecipeVersionId: versionId,
            CostBasisDate: new DateOnly(2026, 8, 1),
            StockItemUnits: new Dictionary<Guid, string> { [stockItemId] = "kg" },
            FallbackItemCosts: new Dictionary<Guid, decimal> { [stockItemId] = 30.00m }));

        // Snapshot 2: on 2026-08-15 @ 40.00 TRY/kg -> cost 8.40
        await _service.CreateSnapshotAsync(new CreateSnapshotCommand(
            RecipeVersionId: versionId,
            CostBasisDate: new DateOnly(2026, 8, 15),
            StockItemUnits: new Dictionary<Guid, string> { [stockItemId] = "kg" },
            FallbackItemCosts: new Dictionary<Guid, decimal> { [stockItemId] = 40.00m }));

        // Query on 2026-08-10 -> should return Snapshot 1 (cost 6.30)
        var snapAt10 = await _service.GetRequiredEffectiveSnapshotAsync(versionId, new DateOnly(2026, 8, 10));
        snapAt10.CostBasisDate.Should().Be(new DateOnly(2026, 8, 1));
        snapAt10.CalculatedCost.Should().Be(6.30m);

        // Query on 2026-08-20 -> should return Snapshot 2 (cost 8.40)
        var snapAt20 = await _service.GetRequiredEffectiveSnapshotAsync(versionId, new DateOnly(2026, 8, 20));
        snapAt20.CostBasisDate.Should().Be(new DateOnly(2026, 8, 15));
        snapAt20.CalculatedCost.Should().Be(8.40m);

        // Query before first snapshot (2026-07-25) -> should throw RecipeCostSnapshotNotFoundException
        var actBefore = async () => await _service.GetRequiredEffectiveSnapshotAsync(versionId, new DateOnly(2026, 7, 25));
        await actBefore.Should().ThrowAsync<RecipeCostSnapshotNotFoundException>();
    }

    [Fact]
    public async Task MissingCostBasisWithoutFallbackThrowsMissingCostBasisException()
    {
        var (_, versionId, stockItemId) = await SeedRecipeAndItemAsync();

        var act = async () => await _service.CreateSnapshotAsync(new CreateSnapshotCommand(
            RecipeVersionId: versionId,
            CostBasisDate: new DateOnly(2026, 8, 1),
            StockItemUnits: new Dictionary<Guid, string> { [stockItemId] = "kg" }));

        await act.Should().ThrowAsync<MissingCostBasisException>();
    }

    // V1-RMD-333 (independent 2026-09-26 audit, orta seviye bulgu): before this, omitting the
    // stock unit mapping silently defaulted to the ingredient's own native unit ("g" here) even
    // though the real inventory.stock_items row (seeded above) tracks in "kg" - a silent 1000x
    // cost error. Now it fails loud instead.
    [Fact]
    public async Task OmittingTheStockUnitMappingRefusesInsteadOfSilentlyAssumingTheNativeUnitIsCorrect()
    {
        var (_, versionId, _) = await SeedRecipeAndItemAsync();

        var act = async () => await _service.CreateSnapshotAsync(new CreateSnapshotCommand(
            RecipeVersionId: versionId,
            CostBasisDate: new DateOnly(2026, 8, 1),
            FallbackItemCosts: new Dictionary<Guid, decimal> { }));

        await act.Should().ThrowAsync<MissingStockUnitMappingException>();
    }

    [Fact]
    public async Task AnIngredientWithoutAUnitRuleToTheStockUnitIsRefusedAndNoSnapshotIsWritten()
    {
        var (recipeId, _, stockItemId) = await SeedRecipeAndItemAsync();
        var version = RecipeVersion.CreateDraft(recipeId, versionNumber: 2, yieldQuantity: 4m, yieldUnitCode: "portion");
        version.AddIngredient(stockItemId, 2m, "adet", lossPercentage: 0m);
        await _versionRepo.AddAsync(version);
        var costBasisDate = new DateOnly(2026, 8, 1);

        var act = () => _service.CreateSnapshotAsync(new CreateSnapshotCommand(
            RecipeVersionId: version.Id,
            CostBasisDate: costBasisDate,
            StockItemUnits: new Dictionary<Guid, string> { [stockItemId] = "koli" },
            FallbackItemCosts: new Dictionary<Guid, decimal> { [stockItemId] = 1.50m }));

        await act.Should().ThrowAsync<StockUnitRuleMissingException>();
        (await _snapshotRepo.GetByVersionAndDateAsync(version.Id, costBasisDate)).Should().BeNull();
    }

    [Fact]
    public async Task AnAdetIngredientOnAPieceStockUnitIsCostedWithoutARule()
    {
        var (recipeId, _, stockItemId) = await SeedRecipeAndItemAsync();
        var version = RecipeVersion.CreateDraft(recipeId, versionNumber: 2, yieldQuantity: 4m, yieldUnitCode: "portion");
        version.AddIngredient(stockItemId, 2m, "adet", lossPercentage: 0m);
        await _versionRepo.AddAsync(version);
        var costBasisDate = new DateOnly(2026, 8, 2);

        var snapshot = await _service.CreateSnapshotAsync(new CreateSnapshotCommand(
            RecipeVersionId: version.Id,
            CostBasisDate: costBasisDate,
            StockItemUnits: new Dictionary<Guid, string> { [stockItemId] = "piece" },
            FallbackItemCosts: new Dictionary<Guid, decimal> { [stockItemId] = 1.50m }));

        snapshot.CalculatedCost.Should().Be(3.00m);
    }

    [Fact]
    public async Task MovingAverageCostCountsADeliveryOnTheRestaurantsLocalDate()
    {
        // V1-RMD-423 (V1-RMD-398 G-08): 22:30 UTC on 5 August is 01:30 on 6 August in Istanbul (UTC+3); that delivery
        // belongs to the 6th, so the cost as of the 5th is the first delivery's price alone.
        var (_, _, stockItemId) = await SeedRecipeAndItemAsync();
        var supplierId = Guid.NewGuid();
        var locationId = Guid.NewGuid();
        var orderId = Guid.NewGuid();
        var lineId = Guid.NewGuid();
        await using (var conn = await _db.DataSource.OpenConnectionAsync())
        await using (var cmd = new NpgsqlCommand(
            """
            INSERT INTO purchasing.suppliers (supplier_id, code, name, active) VALUES (@supplier, @supplierCode, 'Night Farm', true);
            INSERT INTO inventory.stock_locations (id, code, name, location_type, is_active, row_version)
            VALUES (@location, @locationCode, 'Night Warehouse', 'Warehouse', true, 1);
            INSERT INTO purchasing.purchase_orders (order_id, order_number, supplier_id, status, destination_location_id, total_amount, currency)
            VALUES (@order, @orderNumber, @supplier, 'Submitted', @location, 1200.00, 'TRY');
            INSERT INTO purchasing.purchase_order_lines (line_id, order_id, stock_item_id, ordered_quantity, received_quantity, unit_code, unit_price, total_price, status)
            VALUES (@line, @order, @item, 20.00, 20.00, 'kg', 60.00, 1200.00, 'Completed');
            INSERT INTO purchasing.goods_receipts (receipt_id, receipt_number, order_id, supplier_id, destination_location_id, received_at, received_by)
            VALUES (@noon, @noonNumber, @order, @supplier, @location, '2026-08-05T09:00:00Z', 'Clerk'),
                   (@night, @nightNumber, @order, @supplier, @location, '2026-08-05T22:30:00Z', 'Clerk');
            INSERT INTO purchasing.goods_receipt_items (item_id, receipt_id, order_line_id, stock_item_id, delivered_quantity, accepted_quantity, unit_code, unit_price)
            VALUES (gen_random_uuid(), @noon, @line, @item, 10.00, 10.00, 'kg', 30.00),
                   (gen_random_uuid(), @night, @line, @item, 10.00, 10.00, 'kg', 90.00);
            """, conn))
        {
            cmd.Parameters.AddWithValue("supplier", supplierId);
            cmd.Parameters.AddWithValue("supplierCode", "SUP-" + Guid.NewGuid().ToString("N")[..8]);
            cmd.Parameters.AddWithValue("location", locationId);
            cmd.Parameters.AddWithValue("locationCode", "LOC-" + Guid.NewGuid().ToString("N")[..8]);
            cmd.Parameters.AddWithValue("order", orderId);
            cmd.Parameters.AddWithValue("orderNumber", "PO-" + Guid.NewGuid().ToString("N")[..8]);
            cmd.Parameters.AddWithValue("line", lineId);
            cmd.Parameters.AddWithValue("item", stockItemId);
            cmd.Parameters.AddWithValue("noon", Guid.NewGuid());
            cmd.Parameters.AddWithValue("noonNumber", "GR-" + Guid.NewGuid().ToString("N")[..8]);
            cmd.Parameters.AddWithValue("night", Guid.NewGuid());
            cmd.Parameters.AddWithValue("nightNumber", "GR-" + Guid.NewGuid().ToString("N")[..8]);
            await cmd.ExecuteNonQueryAsync();
        }

        (await _costResolver.ResolveMovingAverageCostAsync(stockItemId, new DateOnly(2026, 8, 5))).Should().Be(30.00m);
        (await _costResolver.ResolveMovingAverageCostAsync(stockItemId, new DateOnly(2026, 8, 6))).Should().Be(60.00m);
    }

    [Fact]
    public async Task MovingAverageCostDerivedFromPurchasingGoodsReceiptsCorrectlyCalculatesSnapshot()
    {
        var (_, versionId, stockItemId) = await SeedRecipeAndItemAsync();

        // Seed Supplier and Location
        var supplierId = Guid.NewGuid();
        var locId = Guid.NewGuid();
        var poId = Guid.NewGuid();
        var poLineId = Guid.NewGuid();

        await using var conn = await _db.DataSource.OpenConnectionAsync();
        const string suppSql = @"
INSERT INTO purchasing.suppliers (supplier_id, code, name, active)
VALUES ($1, $2, 'Main Farm', true);";
        await using var sCmd = new NpgsqlCommand(suppSql, conn);
        sCmd.Parameters.AddWithValue(supplierId);
        sCmd.Parameters.AddWithValue("SUP-" + Guid.NewGuid().ToString("N")[..8]);
        await sCmd.ExecuteNonQueryAsync();

        const string locSql = @"
INSERT INTO inventory.stock_locations (id, code, name, location_type, is_active, row_version)
VALUES ($1, $2, 'Main Warehouse', 'Warehouse', true, 1);";
        await using var lCmd = new NpgsqlCommand(locSql, conn);
        lCmd.Parameters.AddWithValue(locId);
        lCmd.Parameters.AddWithValue("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        await lCmd.ExecuteNonQueryAsync();

        const string poSql = @"
INSERT INTO purchasing.purchase_orders (order_id, order_number, supplier_id, status, destination_location_id, total_amount, currency)
VALUES ($1, $2, $3, 'Submitted', $4, 700.00, 'TRY');";
        await using var poCmd = new NpgsqlCommand(poSql, conn);
        poCmd.Parameters.AddWithValue(poId);
        poCmd.Parameters.AddWithValue("PO-" + Guid.NewGuid().ToString("N")[..8]);
        poCmd.Parameters.AddWithValue(supplierId);
        poCmd.Parameters.AddWithValue(locId);
        await poCmd.ExecuteNonQueryAsync();

        const string poLineSql = @"
INSERT INTO purchasing.purchase_order_lines (line_id, order_id, stock_item_id, ordered_quantity, received_quantity, unit_code, unit_price, total_price, status)
VALUES ($1, $2, $3, 20.00, 20.00, 'kg', 35.00, 700.00, 'Completed');";
        await using var poLineCmd = new NpgsqlCommand(poLineSql, conn);
        poLineCmd.Parameters.AddWithValue(poLineId);
        poLineCmd.Parameters.AddWithValue(poId);
        poLineCmd.Parameters.AddWithValue(stockItemId);
        await poLineCmd.ExecuteNonQueryAsync();

        // Receipt 1: 2026-08-05 -> 10 kg @ 30.00 TRY/kg
        var gr1Id = Guid.NewGuid();
        const string gr1Sql = @"
INSERT INTO purchasing.goods_receipts (receipt_id, receipt_number, order_id, supplier_id, destination_location_id, received_at, received_by)
VALUES ($1, $2, $3, $4, $5, '2026-08-05T10:00:00Z', 'Clerk');";
        await using var gr1Cmd = new NpgsqlCommand(gr1Sql, conn);
        gr1Cmd.Parameters.AddWithValue(gr1Id);
        gr1Cmd.Parameters.AddWithValue("GR-" + Guid.NewGuid().ToString("N")[..8]);
        gr1Cmd.Parameters.AddWithValue(poId);
        gr1Cmd.Parameters.AddWithValue(supplierId);
        gr1Cmd.Parameters.AddWithValue(locId);
        await gr1Cmd.ExecuteNonQueryAsync();

        const string gr1ItemSql = @"
INSERT INTO purchasing.goods_receipt_items (item_id, receipt_id, order_line_id, stock_item_id, delivered_quantity, accepted_quantity, unit_code, unit_price)
VALUES ($1, $2, $3, $4, 10.00, 10.00, 'kg', 30.00);";
        await using var gr1ItemCmd = new NpgsqlCommand(gr1ItemSql, conn);
        gr1ItemCmd.Parameters.AddWithValue(Guid.NewGuid());
        gr1ItemCmd.Parameters.AddWithValue(gr1Id);
        gr1ItemCmd.Parameters.AddWithValue(poLineId);
        gr1ItemCmd.Parameters.AddWithValue(stockItemId);
        await gr1ItemCmd.ExecuteNonQueryAsync();

        // Receipt 2: 2026-08-08 -> 10 kg @ 40.00 TRY/kg
        var gr2Id = Guid.NewGuid();
        const string gr2Sql = @"
INSERT INTO purchasing.goods_receipts (receipt_id, receipt_number, order_id, supplier_id, destination_location_id, received_at, received_by)
VALUES ($1, $2, $3, $4, $5, '2026-08-08T10:00:00Z', 'Clerk');";
        await using var gr2Cmd = new NpgsqlCommand(gr2Sql, conn);
        gr2Cmd.Parameters.AddWithValue(gr2Id);
        gr2Cmd.Parameters.AddWithValue("GR-" + Guid.NewGuid().ToString("N")[..8]);
        gr2Cmd.Parameters.AddWithValue(poId);
        gr2Cmd.Parameters.AddWithValue(supplierId);
        gr2Cmd.Parameters.AddWithValue(locId);
        await gr2Cmd.ExecuteNonQueryAsync();

        const string gr2ItemSql = @"
INSERT INTO purchasing.goods_receipt_items (item_id, receipt_id, order_line_id, stock_item_id, delivered_quantity, accepted_quantity, unit_code, unit_price)
VALUES ($1, $2, $3, $4, 10.00, 10.00, 'kg', 40.00);";
        await using var gr2ItemCmd = new NpgsqlCommand(gr2ItemSql, conn);
        gr2ItemCmd.Parameters.AddWithValue(Guid.NewGuid());
        gr2ItemCmd.Parameters.AddWithValue(gr2Id);
        gr2ItemCmd.Parameters.AddWithValue(poLineId);
        gr2ItemCmd.Parameters.AddWithValue(stockItemId);
        await gr2ItemCmd.ExecuteNonQueryAsync();

        // Calculate snapshot on 2026-08-10
        // Moving average = (10*30 + 10*40) / 20 = 35.00 TRY/kg
        // Recipe ingredient: 200g with 5% waste = 210g = 0.21 kg
        // Line cost = 0.21 * 35.00 = 7.35 TRY
        var snapshot = await _service.CreateSnapshotAsync(new CreateSnapshotCommand(
            RecipeVersionId: versionId,
            CostBasisDate: new DateOnly(2026, 8, 10),
            StockItemUnits: new Dictionary<Guid, string> { [stockItemId] = "kg" }));

        snapshot.Should().NotBeNull();
        snapshot.CalculatedCost.Should().Be(7.35m);
        snapshot.Items[0].UnitCost.Should().Be(35.00m);
        snapshot.Items[0].LineCost.Should().Be(7.35m);

        // Later receipt on 2026-08-12 at 100.00 TRY/kg
        var gr3Id = Guid.NewGuid();
        const string gr3Sql = @"
INSERT INTO purchasing.goods_receipts (receipt_id, receipt_number, order_id, supplier_id, destination_location_id, received_at, received_by)
VALUES ($1, $2, $3, $4, $5, '2026-08-12T10:00:00Z', 'Clerk');";
        await using var gr3Cmd = new NpgsqlCommand(gr3Sql, conn);
        gr3Cmd.Parameters.AddWithValue(gr3Id);
        gr3Cmd.Parameters.AddWithValue("GR-" + Guid.NewGuid().ToString("N")[..8]);
        gr3Cmd.Parameters.AddWithValue(poId);
        gr3Cmd.Parameters.AddWithValue(supplierId);
        gr3Cmd.Parameters.AddWithValue(locId);
        await gr3Cmd.ExecuteNonQueryAsync();

        const string gr3ItemSql = @"
INSERT INTO purchasing.goods_receipt_items (item_id, receipt_id, order_line_id, stock_item_id, delivered_quantity, accepted_quantity, unit_code, unit_price)
VALUES ($1, $2, $3, $4, 10.00, 10.00, 'kg', 100.00);";
        await using var gr3ItemCmd = new NpgsqlCommand(gr3ItemSql, conn);
        gr3ItemCmd.Parameters.AddWithValue(Guid.NewGuid());
        gr3ItemCmd.Parameters.AddWithValue(gr3Id);
        gr3ItemCmd.Parameters.AddWithValue(poLineId);
        gr3ItemCmd.Parameters.AddWithValue(stockItemId);
        await gr3ItemCmd.ExecuteNonQueryAsync();

        // Historical snapshot on 2026-08-10 remains unchanged (7.35 TRY)
        var historicalSnapshot = await _service.GetRequiredEffectiveSnapshotAsync(versionId, new DateOnly(2026, 8, 10));
        historicalSnapshot.CalculatedCost.Should().Be(7.35m);
        historicalSnapshot.Items[0].UnitCost.Should().Be(35.00m);
    }

    [Fact]
    public async Task Migration070RollbackAndReapplyWorksCleanly()
    {
        await _db.RollbackMigration070Async();
        await _db.ReapplyMigration070Async();

        var (_, versionId, stockItemId) = await SeedRecipeAndItemAsync();
        var snapshot = await _service.CreateSnapshotAsync(new CreateSnapshotCommand(
            RecipeVersionId: versionId,
            CostBasisDate: new DateOnly(2026, 8, 1),
            StockItemUnits: new Dictionary<Guid, string> { [stockItemId] = "kg" },
            FallbackItemCosts: new Dictionary<Guid, decimal> { [stockItemId] = 50.00m }));

        snapshot.Should().NotBeNull();
    }
}
