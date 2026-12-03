using ALKAROS.Measurements;
using Npgsql;

namespace ALKAROS.Recipes.Versioning;

public interface IRecipeLifecycleService
{
    Task<Recipe> CreateRecipeAsync(string code, string name, string? description = null, CancellationToken ct = default);

    Task<RecipeVersion> CreateInitialDraftVersionAsync(
        Guid recipeId,
        decimal yieldQuantity,
        string yieldUnitCode,
        int preparationMinutes = 0,
        string? instructions = null,
        CancellationToken ct = default);

    Task<RecipeVersion> CreateNextVersionDraftAsync(Guid recipeId, CancellationToken ct = default);

    Task<RecipeVersion> AddIngredientToDraftAsync(
        Guid versionId,
        Guid ingredientItemId,
        decimal quantity,
        string unitCode,
        decimal lossPercentage = 0.00m,
        int sortOrder = 0,
        string? notes = null,
        CancellationToken ct = default);

    Task<RecipeVersion> RemoveIngredientFromDraftAsync(
        Guid versionId,
        Guid ingredientItemId,
        CancellationToken ct = default);

    Task ActivateVersionAsync(
        Guid recipeId,
        int versionNumber,
        DateTimeOffset? activatedAt = null,
        CancellationToken ct = default);

    Task LockVersionForOperationalUseAsync(
        Guid versionId,
        CancellationToken ct = default);

    /// <summary>Ingredient rows whose unit has no conversion rule to the stock item's tracking unit.</summary>
    Task<IReadOnlyList<IngredientUnitGap>> FindIngredientUnitGapsAsync(CancellationToken ct = default);
}

/// <summary>
/// Reads the stock item facts the unit rule needs.
/// </summary>
public interface IStockTrackingUnitReader
{
    Task<IReadOnlyDictionary<Guid, StockTrackingUnit>> GetAsync(
        IReadOnlyCollection<Guid> stockItemIds,
        CancellationToken ct = default);
}

public sealed class PostgresStockTrackingUnitReader : IStockTrackingUnitReader
{
    private readonly NpgsqlDataSource _dataSource;

    public PostgresStockTrackingUnitReader(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource ?? throw new ArgumentNullException(nameof(dataSource));
    }

    public async Task<IReadOnlyDictionary<Guid, StockTrackingUnit>> GetAsync(
        IReadOnlyCollection<Guid> stockItemIds,
        CancellationToken ct = default)
    {
        var found = new Dictionary<Guid, StockTrackingUnit>();
        if (stockItemIds.Count == 0)
            return found;

        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            "SELECT id, name, tracking_unit_code FROM inventory.stock_items WHERE id = ANY(@ids);", conn);
        cmd.Parameters.AddWithValue("ids", stockItemIds.ToArray());
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var id = reader.GetGuid(0);
            found[id] = new StockTrackingUnit(reader.GetString(1), reader.GetString(2));
        }

        return found;
    }
}

public sealed record StockTrackingUnit(string Name, string TrackingUnitCode);

/// <summary>
/// An ingredient row whose unit has no conversion rule. A null <see cref="StockItemName"/> or
/// <see cref="TrackingUnitCode"/> means the stock item no longer exists.
/// </summary>
public sealed record IngredientUnitGap(
    Guid RecipeId,
    Guid RecipeVersionId,
    int VersionNumber,
    Guid StockItemId,
    string? StockItemName,
    string UnitCode,
    string? TrackingUnitCode);
