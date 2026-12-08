using Npgsql;

namespace ALKAROS.Inventory.StockMaster;

public sealed class PostgresProductStockMappingRepository : IProductStockMappingRepository
{
    private const int MaxUnpagedRows = 5000;

    private readonly NpgsqlDataSource _dataSource;

    public PostgresProductStockMappingRepository(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource ?? throw new ArgumentNullException(nameof(dataSource));
    }

    public async Task AddOrUpdateAsync(ProductStockMapping mapping, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mapping);

        const string sql = @"
            INSERT INTO inventory.product_stock_mappings (product_id, stock_item_id, quantity_multiplier, notes, created_at)
            VALUES ($1, $2, $3, $4, $5)
            ON CONFLICT (product_id, stock_item_id) DO UPDATE
            SET quantity_multiplier = EXCLUDED.quantity_multiplier,
                notes = EXCLUDED.notes;";

        await using var cmd = _dataSource.CreateCommand(sql);
        cmd.Parameters.AddWithValue(mapping.ProductId);
        cmd.Parameters.AddWithValue(mapping.StockItemId);
        cmd.Parameters.AddWithValue(mapping.QuantityMultiplier);
        cmd.Parameters.AddWithValue((object?)mapping.Notes ?? DBNull.Value);
        cmd.Parameters.AddWithValue(mapping.CreatedAt);

        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<ProductStockMapping>> GetByProductIdAsync(Guid productId, CancellationToken ct = default)
    {
        string sql = $@"
            SELECT product_id, stock_item_id, quantity_multiplier, notes, created_at
            FROM inventory.product_stock_mappings
            WHERE product_id = $1
            ORDER BY stock_item_id
            LIMIT {MaxUnpagedRows + 1};";

        await using var cmd = _dataSource.CreateCommand(sql);
        cmd.Parameters.AddWithValue(productId);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ProductStockMapping>();
        while (await reader.ReadAsync(ct))
        {
            list.Add(new ProductStockMapping(
                productId: reader.GetGuid(0),
                stockItemId: reader.GetGuid(1),
                quantityMultiplier: reader.GetDecimal(2),
                notes: reader.IsDBNull(3) ? null : reader.GetString(3),
                createdAt: reader.GetFieldValue<DateTimeOffset>(4)));
        }

        if (list.Count > MaxUnpagedRows)
        {
            throw new InvalidOperationException(
                $"GetByProductIdAsync returned more than {MaxUnpagedRows} rows; narrow the filter or paginate.");
        }

        return list;
    }

    public async Task<IReadOnlyList<ProductStockMapping>> GetByProductIdsAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(productIds);
        if (productIds.Count == 0) return [];

        string sql = $@"
            SELECT product_id, stock_item_id, quantity_multiplier, notes, created_at
            FROM inventory.product_stock_mappings
            WHERE product_id = ANY($1)
            ORDER BY product_id, stock_item_id
            LIMIT {MaxUnpagedRows + 1};";

        await using var cmd = _dataSource.CreateCommand(sql);
        cmd.Parameters.AddWithValue(productIds.ToArray());

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ProductStockMapping>();
        while (await reader.ReadAsync(ct))
        {
            list.Add(new ProductStockMapping(
                productId: reader.GetGuid(0),
                stockItemId: reader.GetGuid(1),
                quantityMultiplier: reader.GetDecimal(2),
                notes: reader.IsDBNull(3) ? null : reader.GetString(3),
                createdAt: reader.GetFieldValue<DateTimeOffset>(4)));
        }

        if (list.Count > MaxUnpagedRows)
        {
            throw new InvalidOperationException(
                $"GetByProductIdsAsync returned more than {MaxUnpagedRows} rows; narrow the filter or paginate.");
        }

        return list;
    }

    public async Task<IReadOnlyList<ProductStockMapping>> GetByStockItemIdAsync(Guid stockItemId, CancellationToken ct = default)
    {
        string sql = $@"
            SELECT product_id, stock_item_id, quantity_multiplier, notes, created_at
            FROM inventory.product_stock_mappings
            WHERE stock_item_id = $1
            ORDER BY product_id
            LIMIT {MaxUnpagedRows + 1};";

        await using var cmd = _dataSource.CreateCommand(sql);
        cmd.Parameters.AddWithValue(stockItemId);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var list = new List<ProductStockMapping>();
        while (await reader.ReadAsync(ct))
        {
            list.Add(new ProductStockMapping(
                productId: reader.GetGuid(0),
                stockItemId: reader.GetGuid(1),
                quantityMultiplier: reader.GetDecimal(2),
                notes: reader.IsDBNull(3) ? null : reader.GetString(3),
                createdAt: reader.GetFieldValue<DateTimeOffset>(4)));
        }

        if (list.Count > MaxUnpagedRows)
        {
            throw new InvalidOperationException(
                $"GetByStockItemIdAsync returned more than {MaxUnpagedRows} rows; narrow the filter or paginate.");
        }

        return list;
    }

    public async Task<IReadOnlyList<UnlocatedStockMapping>> GetUnlocatedStockMappingsAsync(CancellationToken ct = default)
    {
        string sql = $@"
            SELECT m.product_id, m.stock_item_id, s.name
            FROM inventory.product_stock_mappings m
            JOIN inventory.stock_items s ON s.id = m.stock_item_id
            WHERE s.default_location_id IS NULL
            ORDER BY s.name, m.product_id
            LIMIT {MaxUnpagedRows + 1};";

        await using var cmd = _dataSource.CreateCommand(sql);
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var list = new List<UnlocatedStockMapping>();
        while (await reader.ReadAsync(ct))
            list.Add(new UnlocatedStockMapping("product", reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2)));

        if (list.Count > MaxUnpagedRows)
            throw new InvalidOperationException($"Unlocated product mapping read exceeded {MaxUnpagedRows} rows.");

        return list;
    }

    public async Task RemoveAsync(Guid productId, Guid stockItemId, CancellationToken ct = default)
    {
        const string sql = "DELETE FROM inventory.product_stock_mappings WHERE product_id = $1 AND stock_item_id = $2;";
        await using var cmd = _dataSource.CreateCommand(sql);
        cmd.Parameters.AddWithValue(productId);
        cmd.Parameters.AddWithValue(stockItemId);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
