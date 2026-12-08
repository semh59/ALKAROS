using ALKAROS.Measurements;
using ALKAROS.Recipes.Units;

namespace ALKAROS.Recipes.Versioning;

public sealed class RecipeLifecycleService : IRecipeLifecycleService
{
    private readonly IRecipeRepository _recipeRepo;
    private readonly IRecipeVersionRepository _versionRepo;
    private readonly IUnitConverter _unitConverter;
    private readonly IStockTrackingUnitReader _stockUnits;
    private readonly IUnitConversionRepository _unitConversions;

    public RecipeLifecycleService(
        IRecipeRepository recipeRepo,
        IRecipeVersionRepository versionRepo,
        IUnitConverter unitConverter,
        IStockTrackingUnitReader stockUnits,
        IUnitConversionRepository unitConversions)
    {
        _recipeRepo = recipeRepo ?? throw new ArgumentNullException(nameof(recipeRepo));
        _versionRepo = versionRepo ?? throw new ArgumentNullException(nameof(versionRepo));
        _unitConverter = unitConverter ?? throw new ArgumentNullException(nameof(unitConverter));
        _stockUnits = stockUnits ?? throw new ArgumentNullException(nameof(stockUnits));
        _unitConversions = unitConversions ?? throw new ArgumentNullException(nameof(unitConversions));
    }

    /// <summary>
    /// Every ingredient line must have a unit rule to its stock item's tracking unit before a version is saved,
    /// copied, activated or locked. A line whose stock item does not exist cannot be proven and is refused, except
    /// when copying: the copy keeps it so the manager can remove it in the draft, and activation still refuses it.
    /// </summary>
    private async Task EnsureUnitRulesAsync(
        IReadOnlyCollection<(Guid StockItemId, string UnitCode)> lines, CancellationToken ct, bool copying = false)
    {
        if (lines.Count == 0)
            return;

        var stockItems = await _stockUnits.GetAsync(lines.Select(line => line.StockItemId).Distinct().ToArray(), ct);
        var rules = await _unitConversions.GetActiveConversionsAsync(ct);
        foreach (var (stockItemId, unitCode) in lines)
        {
            if (!stockItems.TryGetValue(stockItemId, out var stockItem))
            {
                if (copying)
                    continue;
                throw new StockItemMissingForIngredientException(stockItemId);
            }
            if (!HasConversionRule(unitCode, stockItem.TrackingUnitCode, rules))
                throw new IngredientUnitRuleMissingException(stockItem.Name, unitCode, stockItem.TrackingUnitCode);
        }
    }

    private bool HasConversionRule(string unitCode, string trackingUnitCode, IReadOnlyList<UnitConversion> rules)
    {
        var unit = StandardUnits.Canonical(unitCode);
        var tracking = StandardUnits.Canonical(trackingUnitCode);
        // A stored rule the converter refused (conflicting with another stored rule) is no rule at all.
        return _unitConverter.HasStandardConversion(unit, tracking)
            || rules.Any(rule =>
                ((StandardUnits.Canonical(rule.FromUnitCode) == unit && StandardUnits.Canonical(rule.ToUnitCode) == tracking)
                    || (StandardUnits.Canonical(rule.FromUnitCode) == tracking && StandardUnits.Canonical(rule.ToUnitCode) == unit))
                && !_unitConverter.IsRefusedConversion(rule.FromUnitCode, rule.ToUnitCode));
    }

    public async Task<IReadOnlyList<IngredientUnitGap>> FindIngredientUnitGapsAsync(CancellationToken ct = default)
    {
        var rows = new List<(Recipe Recipe, RecipeVersion Version, RecipeIngredientItem Ingredient)>();
        foreach (var recipe in await _recipeRepo.GetAllAsync(ct))
        {
            foreach (var version in await _versionRepo.GetAllVersionsAsync(recipe.Id, ct))
            {
                foreach (var ingredient in version.Ingredients)
                    rows.Add((recipe, version, ingredient));
            }
        }

        var stockItems = await _stockUnits.GetAsync(rows.Select(row => row.Ingredient.IngredientItemId).Distinct().ToArray(), ct);
        var rules = await _unitConversions.GetActiveConversionsAsync(ct);

        return rows
            .Select(row => (row, stockItem: stockItems.GetValueOrDefault(row.Ingredient.IngredientItemId)))
            .Where(item => item.stockItem is null || !HasConversionRule(item.row.Ingredient.UnitCode, item.stockItem.TrackingUnitCode, rules))
            .Select(item => new IngredientUnitGap(
                item.row.Recipe.Id,
                item.row.Version.Id,
                item.row.Version.VersionNumber,
                item.row.Ingredient.IngredientItemId,
                item.stockItem?.Name,
                item.row.Ingredient.UnitCode,
                item.stockItem?.TrackingUnitCode))
            .ToList();
    }

    public async Task<Recipe> CreateRecipeAsync(string code, string name, string? description = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new ArgumentException("Recipe code cannot be empty.", nameof(code));

        var existing = await _recipeRepo.GetByCodeAsync(code, ct);
        if (existing != null)
        {
            throw new RecipeVersionConflictException($"Recipe with code '{code.Trim().ToUpperInvariant()}' already exists.");
        }

        var recipe = Recipe.Create(code, name, description);
        await _recipeRepo.AddAsync(recipe, ct);
        return recipe;
    }

    public async Task<RecipeVersion> CreateInitialDraftVersionAsync(
        Guid recipeId,
        decimal yieldQuantity,
        string yieldUnitCode,
        int preparationMinutes = 0,
        string? instructions = null,
        CancellationToken ct = default)
    {
        var recipe = await _recipeRepo.GetByIdAsync(recipeId, ct)
            ?? throw new RecipeNotFoundException(recipeId);

        // Validate unit with converter
        _ = _unitConverter.GetDimension(yieldUnitCode);

        var maxVersion = await _versionRepo.GetMaxVersionNumberAsync(recipeId, ct);
        if (maxVersion > 0)
        {
            throw new InvalidRecipeVersionException(
                $"Cannot create initial draft: recipe {recipeId} already has versions up to v{maxVersion}. Use CreateNextVersionDraftAsync instead.");
        }

        var draft = RecipeVersion.CreateDraft(
            recipeId: recipe.Id,
            versionNumber: 1,
            yieldQuantity: yieldQuantity,
            yieldUnitCode: yieldUnitCode,
            preparationMinutes: preparationMinutes,
            instructions: instructions);

        await _versionRepo.AddAsync(draft, ct);
        return draft;
    }

    public async Task<RecipeVersion> CreateNextVersionDraftAsync(Guid recipeId, CancellationToken ct = default)
    {
        _ = await _recipeRepo.GetByIdAsync(recipeId, ct)
            ?? throw new RecipeNotFoundException(recipeId);

        var maxVersion = await _versionRepo.GetMaxVersionNumberAsync(recipeId, ct);
        if (maxVersion == 0)
        {
            throw new InvalidRecipeVersionException(
                $"Recipe {recipeId} has no existing versions to base a new version on. Create an initial version first.");
        }

        var latestVersion = await _versionRepo.GetByRecipeAndVersionAsync(recipeId, maxVersion, ct)
            ?? throw new InvalidRecipeVersionException($"Could not load latest version {maxVersion} for recipe {recipeId}.");

        await EnsureUnitRulesAsync(latestVersion.Ingredients.Select(i => (i.IngredientItemId, i.UnitCode)).ToArray(), ct, copying: true);

        var nextVersionNumber = maxVersion + 1;
        var newDraft = latestVersion.CloneAsDraft(nextVersionNumber);

        await _versionRepo.AddAsync(newDraft, ct);
        return newDraft;
    }

    public async Task<RecipeVersion> AddIngredientToDraftAsync(
        Guid versionId,
        Guid ingredientItemId,
        decimal quantity,
        string unitCode,
        decimal lossPercentage = 0.00m,
        int sortOrder = 0,
        string? notes = null,
        CancellationToken ct = default)
    {
        var version = await _versionRepo.GetByIdAsync(versionId, ct)
            ?? throw new InvalidRecipeVersionException($"RecipeVersion {versionId} not found.");

        var unit = unitCode.Trim();
        _ = _unitConverter.GetDimension(unit);

        // The domain refuses a locked or active version first, so that 409 wins over the unit rule.
        version.AddIngredient(
            ingredientItemId: ingredientItemId,
            quantity: quantity,
            unitCode: unit,
            lossPercentage: lossPercentage,
            sortOrder: sortOrder,
            notes: notes);

        await EnsureUnitRulesAsync(new[] { (ingredientItemId, unit) }, ct);
        await _versionRepo.UpdateAsync(version, ct);
        return version;
    }

    public async Task<RecipeVersion> RemoveIngredientFromDraftAsync(
        Guid versionId,
        Guid ingredientItemId,
        CancellationToken ct = default)
    {
        var version = await _versionRepo.GetByIdAsync(versionId, ct)
            ?? throw new InvalidRecipeVersionException($"RecipeVersion {versionId} not found.");

        version.RemoveIngredient(ingredientItemId);

        await _versionRepo.UpdateAsync(version, ct);
        return version;
    }

    public async Task ActivateVersionAsync(
        Guid recipeId,
        int versionNumber,
        DateTimeOffset? activatedAt = null,
        CancellationToken ct = default)
    {
        _ = await _recipeRepo.GetByIdAsync(recipeId, ct)
            ?? throw new RecipeNotFoundException(recipeId);

        // Only the Draft -> Active transition needs the rule: re-activating an Active version is an idempotent no-op.
        var version = await _versionRepo.GetByRecipeAndVersionAsync(recipeId, versionNumber, ct);
        if (version is { Status: RecipeVersionStatus.Draft })
            await EnsureUnitRulesAsync(version.Ingredients.Select(i => (i.IngredientItemId, i.UnitCode)).ToArray(), ct);

        await _versionRepo.ActivateVersionAsync(recipeId, versionNumber, activatedAt ?? DateTimeOffset.UtcNow, ct);
    }

    public async Task LockVersionForOperationalUseAsync(
        Guid versionId,
        CancellationToken ct = default)
    {
        var version = await _versionRepo.GetByIdAsync(versionId, ct)
            ?? throw new InvalidRecipeVersionException($"RecipeVersion {versionId} not found.");

        if (!version.IsLocked)
            await EnsureUnitRulesAsync(version.Ingredients.Select(i => (i.IngredientItemId, i.UnitCode)).ToArray(), ct);
        version.LockForOperationalUse();
        await _versionRepo.LockVersionAsync(versionId, ct);
    }
}
