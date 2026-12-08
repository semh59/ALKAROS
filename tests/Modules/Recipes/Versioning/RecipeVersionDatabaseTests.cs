using ALKAROS.Measurements;
using ALKAROS.Recipes.Units;
using ALKAROS.TestHelpers;
using FluentAssertions;
using Npgsql;
using Xunit;

namespace ALKAROS.Recipes.Versioning.Tests;

public sealed class RecipeVersioningTestDb : PgTestDatabase
{
    public RecipeVersioningTestDb() : base("alkaros_rcp_version_test_") { }

    protected override async Task ApplySqlAsync()
    {
        var migration057 = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "057-unit-conversions.up.sql");
        var sql057 = await File.ReadAllTextAsync(migration057);
        await RunAsync(DataSource, sql057);

        var migration058 = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "058-recipe-versions.up.sql");
        var sql058 = await File.ReadAllTextAsync(migration058);
        await RunAsync(DataSource, sql058);
    }

    public async Task RollbackMigration058Async()
    {
        var downSqlPath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "058-recipe-versions.down.sql");
        var downSql = await File.ReadAllTextAsync(downSqlPath);
        await RunAsync(DataSource, downSql);
    }

    public async Task ReapplyMigration058Async()
    {
        var migration058 = Path.Combine(AppContext.BaseDirectory, "Fixtures", "sql", "058-recipe-versions.up.sql");
        var sql058 = await File.ReadAllTextAsync(migration058);
        await RunAsync(DataSource, sql058);
    }
}

public sealed class RecipeVersionDatabaseTests : IClassFixture<RecipeVersioningTestDb>
{
    private readonly RecipeVersioningTestDb _db;
    private readonly PostgresRecipeRepository _recipeRepo;
    private readonly PostgresRecipeVersionRepository _versionRepo;
    private readonly PostgresUnitConversionRepository _unitConversions;
    private readonly InMemoryStockTrackingUnitReader _stockUnits = new();
    private readonly UnitConverter _converter = new();
    private readonly RecipeLifecycleService _lifecycleService;

    public RecipeVersionDatabaseTests(RecipeVersioningTestDb db)
    {
        _db = db;
        _recipeRepo = new PostgresRecipeRepository(db.DataSource);
        _versionRepo = new PostgresRecipeVersionRepository(db.DataSource);
        _unitConversions = new PostgresUnitConversionRepository(db.DataSource);
        _lifecycleService = new RecipeLifecycleService(_recipeRepo, _versionRepo, _converter, _stockUnits, _unitConversions);
    }

    /// <summary>Test double for the stock item lookup: this test database applies only the recipe migrations.</summary>
    private sealed class InMemoryStockTrackingUnitReader : IStockTrackingUnitReader
    {
        private readonly Dictionary<Guid, StockTrackingUnit> _items = new();

        public Guid Add(string name, string trackingUnitCode)
        {
            var id = Guid.NewGuid();
            _items[id] = new StockTrackingUnit(name, trackingUnitCode);
            return id;
        }

        public Task<IReadOnlyDictionary<Guid, StockTrackingUnit>> GetAsync(
            IReadOnlyCollection<Guid> stockItemIds, CancellationToken ct = default)
        {
            IReadOnlyDictionary<Guid, StockTrackingUnit> found = stockItemIds
                .Where(_items.ContainsKey)
                .ToDictionary(id => id, id => _items[id]);
            return Task.FromResult(found);
        }
    }

    [Fact]
    public async Task AddAndRetrieveRecipeWithVersionsPersistsAndLoadsCorrectly()
    {
        var code = "RECIPE-" + Guid.NewGuid().ToString("N")[..8];
        var recipe = await _lifecycleService.CreateRecipeAsync(code, "Margherita Pizza", "Classic tomato and mozzarella");

        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(
            recipeId: recipe.Id,
            yieldQuantity: 1m,
            yieldUnitCode: "piece",
            preparationMinutes: 15,
            instructions: "Bake at 250C for 10 min");

        var flourId = _stockUnits.Add("Un", "kg");
        var cheeseId = _stockUnits.Add("Peynir", "kg");

        await _lifecycleService.AddIngredientToDraftAsync(draft.Id, flourId, 250m, "g", lossPercentage: 2m, sortOrder: 1, notes: "Type 00 flour");
        await _lifecycleService.AddIngredientToDraftAsync(draft.Id, cheeseId, 150m, "g", lossPercentage: 0m, sortOrder: 2, notes: "Fresh mozzarella");

        var loadedVersion = await _versionRepo.GetByIdAsync(draft.Id);
        loadedVersion.Should().NotBeNull();
        loadedVersion!.RecipeId.Should().Be(recipe.Id);
        loadedVersion.VersionNumber.Should().Be(1);
        loadedVersion.Status.Should().Be(RecipeVersionStatus.Draft);
        loadedVersion.YieldQuantity.Should().Be(1m);
        loadedVersion.YieldUnitCode.Should().Be("piece");
        loadedVersion.PreparationMinutes.Should().Be(15);
        loadedVersion.Ingredients.Should().HaveCount(2);

        var firstIng = loadedVersion.Ingredients.First(i => i.IngredientItemId == flourId);
        firstIng.Quantity.Should().Be(250m);
        firstIng.UnitCode.Should().Be("g");
        firstIng.LossPercentage.Should().Be(2m);
    }

    [Fact]
    public async Task UpdateDraftVersionPersistsIngredientChanges()
    {
        var code = "RECIPE-" + Guid.NewGuid().ToString("N")[..8];
        var recipe = await _lifecycleService.CreateRecipeAsync(code, "Pasta Bolognese");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 2m, "portion");

        var meatId = _stockUnits.Add("Kıyma", "kg");
        var onionId = _stockUnits.Add("Soğan", "kg");

        await _lifecycleService.AddIngredientToDraftAsync(draft.Id, meatId, 300m, "g");
        await _lifecycleService.AddIngredientToDraftAsync(draft.Id, onionId, 50m, "g");

        // Remove onion, update meat
        await _lifecycleService.RemoveIngredientFromDraftAsync(draft.Id, onionId);

        var loaded = await _versionRepo.GetByIdAsync(draft.Id);
        loaded!.Ingredients.Should().HaveCount(1);
        loaded.Ingredients[0].IngredientItemId.Should().Be(meatId);
    }

    [Fact]
    public async Task OptimisticConcurrencyThrowsWhenRowVersionMismatches()
    {
        var code = "RECIPE-" + Guid.NewGuid().ToString("N")[..8];
        var recipe = await _lifecycleService.CreateRecipeAsync(code, "Risotto");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 2m, "portion");

        var riceId = _stockUnits.Add("Pirinç", "kg");
        await _lifecycleService.AddIngredientToDraftAsync(draft.Id, riceId, 200m, "g");

        var staleCopy = await _versionRepo.GetByIdAsync(draft.Id);

        // Update once to advance row_version
        var mushroomId = _stockUnits.Add("Mantar", "kg");
        await _lifecycleService.AddIngredientToDraftAsync(draft.Id, mushroomId, 100m, "g");

        // Attempt update with stale row_version
        var act = () => _versionRepo.UpdateAsync(staleCopy!);
        await act.Should().ThrowAsync<RecipeVersionConflictException>()
            .WithMessage("*Optimistic concurrency violation*");
    }

    [Fact]
    public async Task ActivateVersionTransactionallyArchivesPreviousAndActivatesTarget()
    {
        var code = "RECIPE-" + Guid.NewGuid().ToString("N")[..8];
        var recipe = await _lifecycleService.CreateRecipeAsync(code, "Caesar Salad");
        var v1Draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");
        await _lifecycleService.AddIngredientToDraftAsync(v1Draft.Id, _stockUnits.Add("Un", "kg"), 100m, "g");

        // Activate V1
        var v1ActivatedAt = DateTimeOffset.UtcNow.AddHours(-2);
        await _lifecycleService.ActivateVersionAsync(recipe.Id, 1, v1ActivatedAt);

        var v1Active = await _versionRepo.GetActiveVersionAsync(recipe.Id);
        v1Active.Should().NotBeNull();
        v1Active!.VersionNumber.Should().Be(1);
        v1Active.Status.Should().Be(RecipeVersionStatus.Active);
        v1Active.IsLocked.Should().BeTrue();

        // Create V2 draft and add an extra ingredient
        var v2Draft = await _lifecycleService.CreateNextVersionDraftAsync(recipe.Id);
        v2Draft.VersionNumber.Should().Be(2);
        v2Draft.Status.Should().Be(RecipeVersionStatus.Draft);
        await _lifecycleService.AddIngredientToDraftAsync(v2Draft.Id, _stockUnits.Add("Şeker", "kg"), 20m, "g");

        // Activate V2
        var v2ActivatedAt = DateTimeOffset.UtcNow;
        await _lifecycleService.ActivateVersionAsync(recipe.Id, 2, v2ActivatedAt);

        // Now active version must be V2
        var currentActive = await _versionRepo.GetActiveVersionAsync(recipe.Id);
        currentActive.Should().NotBeNull();
        currentActive!.VersionNumber.Should().Be(2);
        currentActive.Status.Should().Be(RecipeVersionStatus.Active);

        // V1 must be archived
        var v1Loaded = await _versionRepo.GetByRecipeAndVersionAsync(recipe.Id, 1);
        v1Loaded!.Status.Should().Be(RecipeVersionStatus.Archived);
        v1Loaded.EffectiveTo.Should().BeCloseTo(v2ActivatedAt, TimeSpan.FromMilliseconds(1));
        v1Loaded.IsLocked.Should().BeTrue();
    }

    [Fact]
    public async Task DatabaseUniqueConstraintEnforcesSingleActiveVersionPerRecipe()
    {
        var code = "RECIPE-" + Guid.NewGuid().ToString("N")[..8];
        var recipe = await _lifecycleService.CreateRecipeAsync(code, "Burger");

        var v1 = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");
        await _lifecycleService.AddIngredientToDraftAsync(v1.Id, _stockUnits.Add("Tuz", "kg"), 150m, "g");
        await _lifecycleService.ActivateVersionAsync(recipe.Id, 1);

        var v2 = await _lifecycleService.CreateNextVersionDraftAsync(recipe.Id);

        // Directly attempt to force second version to 'Active' status without archiving V1 (bypassing service)
        const string directSql = "UPDATE recipe.recipe_versions SET status = 'Active' WHERE id = $1;";
        await using var cmd = _db.DataSource.CreateCommand(directSql);
        cmd.Parameters.AddWithValue(v2.Id);

        var act = () => cmd.ExecuteNonQueryAsync();
        await act.Should().ThrowAsync<PostgresException>()
            .Where(e => e.SqlState == "23505"); // Unique violation on uq_recipe_single_active
    }

    [Fact]
    public async Task DatabaseForeignKeyRestrictsDeletionOfReferencedRecipe()
    {
        var code = "RECIPE-" + Guid.NewGuid().ToString("N")[..8];
        var recipe = await _lifecycleService.CreateRecipeAsync(code, "Soup");
        await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");

        // Attempt to delete parent recipe while versions exist
        var act = () => _recipeRepo.DeleteAsync(recipe.Id);
        await act.Should().ThrowAsync<PostgresException>()
            .Where(e => e.SqlState == "23503" || e.SqlState == "23001"); // Foreign key violation (RESTRICT: 23001, generic: 23503)
    }

    [Fact]
    public async Task Migration058RollbackAndReapplyWorksCleanly()
    {
        // Rollback migration 058
        await _db.RollbackMigration058Async();

        // Reapply migration 058
        await _db.ReapplyMigration058Async();

        // Check tables exist by executing a simple query
        await using var cmd = _db.DataSource.CreateCommand("SELECT count(*) FROM recipe.recipes;");
        var count = await cmd.ExecuteScalarAsync();
        count.Should().NotBeNull();
    }

    [Fact]
    public async Task AddIngredientAcceptsIdenticalAndPhysicallyCompatibleUnits()
    {
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Un hamuru");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");

        await _lifecycleService.AddIngredientToDraftAsync(draft.Id, _stockUnits.Add("Un", "kg"), 250m, "g");
        await _lifecycleService.AddIngredientToDraftAsync(draft.Id, _stockUnits.Add("Şeker", "kg"), 1m, "kg");

        (await _versionRepo.GetByIdAsync(draft.Id))!.Ingredients.Should().HaveCount(2);
    }

    [Fact]
    public async Task AddIngredientRejectsCountUnitWithoutAConversionRule()
    {
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Kek");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");
        var flour = _stockUnits.Add("Un", "kg");

        var act = () => _lifecycleService.AddIngredientToDraftAsync(draft.Id, flour, 2m, "adet");

        var rejected = await act.Should().ThrowAsync<IngredientUnitRuleMissingException>();
        rejected.Which.UserMessage.Should().Contain("birim dönüşüm kuralı");
        rejected.Which.UserMessage.Should().Contain("Un");
    }

    [Fact]
    public async Task AddIngredientAcceptsCountUnitWithAnActiveConversionRule()
    {
        await _unitConversions.AddConversionAsync(new UnitConversion(Guid.NewGuid(), "koli", "adet", 12m));
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Kola bardağı");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");

        await _lifecycleService.AddIngredientToDraftAsync(draft.Id, _stockUnits.Add("Kola", "adet"), 1m, "koli");

        (await _versionRepo.GetByIdAsync(draft.Id))!.Ingredients.Should().ContainSingle();
    }

    [Fact]
    public async Task AddIngredientAcceptsAdetForAPieceStockItemWithoutAConversionRule()
    {
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Yumurtalı");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");

        await _lifecycleService.AddIngredientToDraftAsync(draft.Id, _stockUnits.Add("Yumurta", "piece"), 2m, "adet");

        (await _versionRepo.GetByIdAsync(draft.Id))!.Ingredients.Should().ContainSingle();
    }

    [Fact]
    public async Task SaveTimeAndRuntimeAgreeOnEveryUnitPairIncludingAliasRulesFromTheDatabase()
    {
        await _unitConversions.AddConversionAsync(new UnitConversion(Guid.NewGuid(), "pack", "adet", 10m));
        var runtime = new UnitConverter();
        foreach (var rule in await _unitConversions.GetActiveConversionsAsync())
            runtime.RegisterConversion(rule.FromUnitCode, rule.ToUnitCode, rule.Factor);
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Paket kurabiye");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");
        (string Unit, string Tracking, bool Accepted)[] pairs =
        [
            ("piece", "pack", true),
            ("adet", "pack", true),
            ("porsiyon", "pack", false),
        ];

        foreach (var (unit, tracking, accepted) in pairs)
        {
            var stockItem = _stockUnits.Add($"{unit} -> {tracking}", tracking);
            var act = () => _lifecycleService.AddIngredientToDraftAsync(draft.Id, stockItem, 1m, unit);

            if (accepted)
                await act.Should().NotThrowAsync($"{unit} -> {tracking} has a rule or is a synonym");
            else
                await act.Should().ThrowAsync<IngredientUnitRuleMissingException>($"{unit} -> {tracking} has no rule");
            runtime.HasDefinedConversion(unit, tracking).Should().Be(accepted, $"runtime must agree for {unit} -> {tracking}");
        }
        runtime.HasDefinedConversion("kutu", "pack").Should().BeFalse("an unknown unit never has a defined conversion");
    }

    [Fact]
    public async Task AnIngredientInATurkishAliasOfItsStockUnitIsAcceptedWithoutARuleButAPieceStockItemIsNot()
    {
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Kutulu bisküvi");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");

        var koliOnBox = () => _lifecycleService.AddIngredientToDraftAsync(draft.Id, _stockUnits.Add("Koli bisküvi", "box"), 1m, "koli");
        var porsiyonOnPortion = () => _lifecycleService.AddIngredientToDraftAsync(draft.Id, _stockUnits.Add("Porsiyon çorba", "portion"), 1m, "porsiyon");
        var koliOnPiece = () => _lifecycleService.AddIngredientToDraftAsync(draft.Id, _stockUnits.Add("Koli adet", "piece"), 1m, "koli");

        await koliOnBox.Should().NotThrowAsync("koli and box are one unit");
        await porsiyonOnPortion.Should().NotThrowAsync("porsiyon and portion are one unit");
        await koliOnPiece.Should().ThrowAsync<IngredientUnitRuleMissingException>("koli and piece still need a rule");
    }

    [Fact]
    public async Task AddIngredientRejectsAStoredRuleWhoseUnitPairIsRefusedAtRuntime()
    {
        await _unitConversions.AddConversionAsync(new UnitConversion(Guid.NewGuid(), "paket", "koli", 6m));
        _converter.RefuseStoredConversion("paket", "koli");
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Paketli koli");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");

        var act = () => _lifecycleService.AddIngredientToDraftAsync(draft.Id, _stockUnits.Add("Koli çorba", "koli"), 1m, "paket");

        await act.Should().ThrowAsync<IngredientUnitRuleMissingException>();
    }

    [Fact]
    public async Task AStoredRuleRefusedAfterTheIngredientWasSavedAppearsInTheGapList()
    {
        await _unitConversions.AddConversionAsync(new UnitConversion(Guid.NewGuid(), "paket", "koli", 6m));
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Koli gap");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");
        var stockItemId = _stockUnits.Add("Koli gap çorba", "koli");
        await _lifecycleService.AddIngredientToDraftAsync(draft.Id, stockItemId, 1m, "paket");

        _converter.RefuseStoredConversion("paket", "koli");
        var gaps = await _lifecycleService.FindIngredientUnitGapsAsync();

        gaps.Should().Contain(gap => gap.RecipeVersionId == draft.Id && gap.StockItemId == stockItemId);
    }

    [Fact]
    public async Task AddIngredientRejectsAdetForAPorsiyonStockItemWithoutAConversionRule()
    {
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Kutulu içecek");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");

        var act = () => _lifecycleService.AddIngredientToDraftAsync(draft.Id, _stockUnits.Add("Kutu", "porsiyon"), 2m, "adet");

        await act.Should().ThrowAsync<IngredientUnitRuleMissingException>();
    }

    [Fact]
    public async Task CreateNextVersionRejectsAVersionKeepingAnIngredientWithoutAConversionRule()
    {
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Şekerli su");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");
        await AddLegacyIngredientAsync(draft.Id, _stockUnits.Add("Şeker", "kg"), "adet");

        var act = () => _lifecycleService.CreateNextVersionDraftAsync(recipe.Id);

        await act.Should().ThrowAsync<IngredientUnitRuleMissingException>();
    }

    [Fact]
    public async Task ActivateVersionRejectsAVersionWithAnIngredientWithoutAConversionRule()
    {
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Tuzlu su");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");
        await AddLegacyIngredientAsync(draft.Id, _stockUnits.Add("Tuz", "kg"), "adet");

        var act = () => _lifecycleService.ActivateVersionAsync(recipe.Id, 1);

        await act.Should().ThrowAsync<IngredientUnitRuleMissingException>();
    }

    [Fact]
    public async Task LockVersionRejectsAVersionWithAnIngredientWithoutAConversionRule()
    {
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Ayran");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");
        await AddLegacyIngredientAsync(draft.Id, _stockUnits.Add("Yoğurt", "kg"), "adet");

        var act = () => _lifecycleService.LockVersionForOperationalUseAsync(draft.Id);

        await act.Should().ThrowAsync<IngredientUnitRuleMissingException>();
    }

    [Fact]
    public async Task FindIngredientUnitGapsListsTheRowUntilAConversionRuleExists()
    {
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Tuzlu kurabiye");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");
        var salt = _stockUnits.Add("Tuz", "kg");
        await AddLegacyIngredientAsync(draft.Id, salt, "porsiyon");

        (await _lifecycleService.FindIngredientUnitGapsAsync())
            .Should().ContainSingle(gap => gap.StockItemId == salt && gap.UnitCode == "porsiyon" && gap.TrackingUnitCode == "kg");

        await _unitConversions.AddConversionAsync(new UnitConversion(Guid.NewGuid(), "porsiyon", "kg", 0.25m));

        (await _lifecycleService.FindIngredientUnitGapsAsync()).Should().NotContain(gap => gap.StockItemId == salt);
    }

    [Fact]
    public async Task AddIngredientRejectsAStockItemThatDoesNotExist()
    {
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Hayalet");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");
        var missingStockItemId = Guid.NewGuid();

        var act = () => _lifecycleService.AddIngredientToDraftAsync(draft.Id, missingStockItemId, 1m, "g");

        var rejected = await act.Should().ThrowAsync<StockItemMissingForIngredientException>();
        rejected.Which.StockItemId.Should().Be(missingStockItemId);
        rejected.Which.UserMessage.Should().Contain("stok kalemi bulunamadı");
    }

    [Fact]
    public async Task FindIngredientUnitGapsListsALegacyRowWhoseStockItemDoesNotExist()
    {
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Eski satır");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");
        var missingStockItemId = Guid.NewGuid();
        await AddLegacyIngredientAsync(draft.Id, missingStockItemId, "g");

        var gap = (await _lifecycleService.FindIngredientUnitGapsAsync())
            .Should().ContainSingle(gap => gap.StockItemId == missingStockItemId).Which;

        gap.RecipeVersionId.Should().Be(draft.Id);
        gap.StockItemName.Should().BeNull();
        gap.TrackingUnitCode.Should().BeNull();
    }

    [Fact]
    public async Task AddIngredientAcceptsAUnitWrittenWithSurroundingSpacesAndCase()
    {
        await _unitConversions.AddConversionAsync(new UnitConversion(Guid.NewGuid(), "paket", "adet", 6m));
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Meşrubat");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");

        await _lifecycleService.AddIngredientToDraftAsync(draft.Id, _stockUnits.Add("Maden suyu", "adet"), 1m, "  PAKET ");

        (await _versionRepo.GetByIdAsync(draft.Id))!.Ingredients.Should().ContainSingle();
    }

    [Fact]
    public async Task AddIngredientAcceptsAConversionRuleDefinedInTheReverseDirection()
    {
        await _unitConversions.AddConversionAsync(new UnitConversion(Guid.NewGuid(), "box", "piece", 10m));
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Kutulu ürün");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");

        await _lifecycleService.AddIngredientToDraftAsync(draft.Id, _stockUnits.Add("Ürün", "box"), 2m, "piece");

        (await _versionRepo.GetByIdAsync(draft.Id))!.Ingredients.Should().ContainSingle();
    }

    [Fact]
    public async Task ActivateAndLockOfAnAlreadyActiveVersionDoNotRecheckAnExistingLegacyRow()
    {
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Eski aktif");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");
        await AddLegacyIngredientAsync(draft.Id, _stockUnits.Add("Kıyma", "kg"), "adet");
        await _versionRepo.ActivateVersionAsync(recipe.Id, 1, DateTimeOffset.UtcNow);

        var activate = () => _lifecycleService.ActivateVersionAsync(recipe.Id, 1);
        var lock_ = () => _lifecycleService.LockVersionForOperationalUseAsync(draft.Id);

        await activate.Should().NotThrowAsync();
        await lock_.Should().NotThrowAsync();
    }

    [Fact]
    public async Task FindIngredientUnitGapsReportsEveryVersionOfARecipe()
    {
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "İki sürüm");
        var first = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");
        var salt = _stockUnits.Add("Tuz paketi", "kg");
        await AddLegacyIngredientAsync(first.Id, salt, "tepsi");
        var second = (await _versionRepo.GetByIdAsync(first.Id))!.CloneAsDraft(2);
        await _versionRepo.AddAsync(second);
        var other = _stockUnits.Add("Karabiber", "kg");
        await AddLegacyIngredientAsync(second.Id, other, "tepsi");

        var gaps = await _lifecycleService.FindIngredientUnitGapsAsync();

        gaps.Where(gap => gap.RecipeVersionId == first.Id).Select(gap => gap.StockItemId).Should().BeEquivalentTo(new[] { salt });
        gaps.Where(gap => gap.RecipeVersionId == second.Id).Select(gap => gap.StockItemId).Should().BeEquivalentTo(new[] { salt, other });
    }

    [Fact]
    public async Task CreateNextVersionKeepsAnIngredientWhoseStockItemNoLongerExists()
    {
        var recipe = await _lifecycleService.CreateRecipeAsync("RECIPE-" + Guid.NewGuid().ToString("N")[..8], "Silinmiş malzeme");
        var draft = await _lifecycleService.CreateInitialDraftVersionAsync(recipe.Id, 1m, "portion");
        var missingStockItemId = Guid.NewGuid();
        await AddLegacyIngredientAsync(draft.Id, missingStockItemId, "g");

        var next = await _lifecycleService.CreateNextVersionDraftAsync(recipe.Id);

        next.Ingredients.Should().ContainSingle(ingredient => ingredient.IngredientItemId == missingStockItemId);
        Func<Task> activate = () => _lifecycleService.ActivateVersionAsync(recipe.Id, next.VersionNumber);
        Func<Task> lockVersion = () => _lifecycleService.LockVersionForOperationalUseAsync(next.Id);
        await activate.Should().ThrowAsync<StockItemMissingForIngredientException>();
        await lockVersion.Should().ThrowAsync<StockItemMissingForIngredientException>();
    }

    /// <summary>Adds an ingredient through the domain only, so the unit rule is bypassed as for rows saved before it existed.</summary>
    private async Task AddLegacyIngredientAsync(Guid versionId, Guid stockItemId, string unitCode)
    {
        var version = await _versionRepo.GetByIdAsync(versionId) ?? throw new InvalidOperationException("Version not found.");
        version.AddIngredient(ingredientItemId: stockItemId, quantity: 1m, unitCode: unitCode, lossPercentage: 0m, sortOrder: 1, notes: null);
        await _versionRepo.UpdateAsync(version);
    }
}
