namespace ALKAROS.Catalog.ProductCatalog;

/// <summary>
/// Represents a product in the catalog (PDF III.4.3).
/// Category, tax profile and description are optional; pricing arrives via
/// product_prices (V1-CAT-002), current_price is a nullable cache column.
/// </summary>
public sealed class Product
{
    public Product(
        Guid id,
        string sku,
        string name,
        ProductType productType,
        StockMode stockMode,
        Guid? categoryId = null,
        Guid? taxProfileId = null,
        string? description = null,
        string? printerRoutePolicy = null,
        int displayOrder = 0,
        decimal? currentPrice = null,
        bool active = true,
        bool isAvailable = true,
        long rowVersion = 1,
        int? prepTimeMinutes = null,
        bool allowsHalfPortion = false,
        bool isAgeRestricted = false)
    {
        if (string.IsNullOrWhiteSpace(sku))
            throw new ArgumentException("Product SKU cannot be empty.", nameof(sku));
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Product name cannot be empty.", nameof(name));
        if (currentPrice is < 0)
            throw new ArgumentOutOfRangeException(nameof(currentPrice), "Current price cannot be negative.");
        if (prepTimeMinutes is < 1 or > 180)
            throw new ArgumentOutOfRangeException(nameof(prepTimeMinutes), prepTimeMinutes, "Prep time must be between 1 and 180 minutes.");

        Id = id;
        Sku = sku;
        Name = name;
        ProductType = productType;
        StockMode = stockMode;
        CategoryId = categoryId;
        TaxProfileId = taxProfileId;
        Description = description;
        PrinterRoutePolicy = printerRoutePolicy;
        DisplayOrder = displayOrder;
        CurrentPrice = currentPrice;
        Active = active;
        IsAvailable = isAvailable;
        RowVersion = rowVersion;
        PrepTimeMinutes = prepTimeMinutes;
        AllowsHalfPortion = allowsHalfPortion;
        IsAgeRestricted = isAgeRestricted;
    }

    public Guid Id { get; }
    public string Sku { get; }
    public string Name { get; }
    public ProductType ProductType { get; }
    public StockMode StockMode { get; }
    public Guid? CategoryId { get; }
    public Guid? TaxProfileId { get; }
    public string? Description { get; }
    public string? PrinterRoutePolicy { get; }
    public int DisplayOrder { get; }
    public decimal? CurrentPrice { get; }
    public bool Active { get; }

    /// <summary>
    /// Whether the product is currently offered for sale. A suspended ("86'd")
    /// product stays in the catalog but is hidden from sales clients.
    /// </summary>
    public bool IsAvailable { get; }

    /// <summary>
    /// Optimistic concurrency token (catalog.products.row_version). Found
    /// missing by an independent audit (2026-09-05, B6): concurrent updates
    /// to the same product (e.g. two suspend/restore calls, or a suspend
    /// racing a future price edit) used to silently last-write-wins.
    /// </summary>
    public long RowVersion { get; }

    /// <summary>
    /// V1-WTR-017: optional estimated kitchen preparation time, in minutes
    /// (1-180). Manager-entered on the product; lets a waiter client warn
    /// before sending a round whose items' prep times are far apart (e.g. a
    /// 3-minute salad alongside a 25-minute grill). Null means "no estimate
    /// entered" — such a product is simply excluded from that comparison,
    /// never treated as zero.
    /// </summary>
    public int? PrepTimeMinutes { get; }

    /// <summary>Whether the product may be ordered in half-unit steps (1.5); every other product is sold in whole units.</summary>
    public bool AllowsHalfPortion { get; }

    /// <summary>Whether the product is 18+ only; its kitchen ticket items are flagged for the kitchen.</summary>
    public bool IsAgeRestricted { get; }

    /// <summary>Hides the product from sales clients without deleting it.</summary>
    public Product Suspend() => IsAvailable ? WithAvailability(false) : this;

    /// <summary>Restores a suspended product to the sellable menu.</summary>
    public Product Restore() => IsAvailable ? this : WithAvailability(true);

    /// <summary>Sets or clears (null) the manager-entered prep-time estimate.</summary>
    public Product WithPrepTimeMinutes(int? prepTimeMinutes) => new(
        Id, Sku, Name, ProductType, StockMode, CategoryId, TaxProfileId, Description,
        PrinterRoutePolicy, DisplayOrder, CurrentPrice, Active, IsAvailable, RowVersion, prepTimeMinutes, AllowsHalfPortion, IsAgeRestricted);

    /// <summary>Sets whether the product may be ordered in half-unit steps.</summary>
    public Product WithAllowsHalfPortion(bool allowsHalfPortion) => allowsHalfPortion == AllowsHalfPortion ? this : new(
        Id, Sku, Name, ProductType, StockMode, CategoryId, TaxProfileId, Description,
        PrinterRoutePolicy, DisplayOrder, CurrentPrice, Active, IsAvailable, RowVersion, PrepTimeMinutes, allowsHalfPortion, IsAgeRestricted);

    /// <summary>Sets whether the product is 18+ only.</summary>
    public Product WithIsAgeRestricted(bool isAgeRestricted) => isAgeRestricted == IsAgeRestricted ? this : new(
        Id, Sku, Name, ProductType, StockMode, CategoryId, TaxProfileId, Description,
        PrinterRoutePolicy, DisplayOrder, CurrentPrice, Active, IsAvailable, RowVersion, PrepTimeMinutes, AllowsHalfPortion, isAgeRestricted);

    /// <summary>Corrects the manager-entered identity, classification and display fields.</summary>
    public Product WithDetails(
        string sku, string name, Guid? categoryId, Guid? taxProfileId, string? description, int displayOrder) => new(
        Id, sku, name, ProductType, StockMode, categoryId, taxProfileId, description,
        PrinterRoutePolicy, displayOrder, CurrentPrice, Active, IsAvailable, RowVersion, PrepTimeMinutes, AllowsHalfPortion, IsAgeRestricted);

    private Product WithAvailability(bool isAvailable) => new(
        Id, Sku, Name, ProductType, StockMode, CategoryId, TaxProfileId, Description,
        PrinterRoutePolicy, DisplayOrder, CurrentPrice, Active, isAvailable, RowVersion, PrepTimeMinutes, AllowsHalfPortion, IsAgeRestricted);
}
