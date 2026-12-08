namespace ALKAROS.Inventory.StockMaster;

public sealed class InactiveStockItemException : Exception
{
    public InactiveStockItemException(string message) : base(message) { }
}

public sealed class InactiveStockLocationException : Exception
{
    public InactiveStockLocationException(string message) : base(message) { }
}

public sealed class DuplicateStockItemException : Exception
{
    public DuplicateStockItemException(string message) : base(message) { }
}

public sealed class DuplicateStockLocationException : Exception
{
    public DuplicateStockLocationException(string message) : base(message) { }
}

public sealed class InvalidStockItemException : Exception
{
    public InvalidStockItemException(string message) : base(message) { }
}

public sealed class InvalidStockLocationException : Exception
{
    public InvalidStockLocationException(string message) : base(message) { }
}

public sealed class InvalidProductStockMappingException : Exception
{
    public InvalidProductStockMappingException(string message) : base(message) { }
}

public sealed class StockItemNotFoundException : Exception
{
    public StockItemNotFoundException(Guid id) : base($"Stock item {id} was not found.") { }
}

public sealed class StockLocationNotFoundException : Exception
{
    public StockLocationNotFoundException(Guid id) : base($"Stock location {id} was not found.") { }
}

/// <summary>A product or modifier cannot be mapped to a stock item that has no default location.</summary>
public sealed class StockItemHasNoDefaultLocationException : InvalidOperationException
{
    public StockItemHasNoDefaultLocationException(Guid stockItemId)
        : base($"Stock item {stockItemId} has no default location.")
    {
        UserMessage = "Bu stok kalemi için varsayılan konum tanımlı değil; ürün bağlamadan önce konum seçin.";
    }

    /// <summary>Turkish text shown to the manager.</summary>
    public string UserMessage { get; }
}

/// <summary>A stock item that still has product or modifier mappings cannot lose its default location.</summary>
public sealed class StockItemDefaultLocationRequiredException : InvalidOperationException
{
    public StockItemDefaultLocationRequiredException(Guid stockItemId)
        : base($"Stock item {stockItemId} is mapped and needs a default location.")
    {
        UserMessage = "Bu stok kalemi bir ürüne bağlı; varsayılan konum boş bırakılamaz.";
    }

    /// <summary>Turkish text shown to the manager.</summary>
    public string UserMessage { get; }
}

public sealed class StockMasterConcurrencyException : Exception
{
    public StockMasterConcurrencyException(string message) : base(message) { }
}
