using ALKAROS.Inventory.ModifierStock;
using ALKAROS.Measurements;
using FluentAssertions;
using Xunit;

namespace ALKAROS.Inventory.StockMaster.Tests;

public sealed class StockMasterDomainTests
{
    [Fact]
    public void CreateStockLocationWithValidParametersNormalizesCode()
    {
        var loc = StockLocation.Create("wh-main", "Main Warehouse", StockLocationType.Warehouse);

        loc.Code.Should().Be("WH-MAIN");
        loc.Name.Should().Be("Main Warehouse");
        loc.LocationType.Should().Be(StockLocationType.Warehouse);
        loc.IsActive.Should().BeTrue();
        loc.RowVersion.Should().Be(1);
    }

    [Fact]
    public void InactiveStockLocationThrowsInactiveStockLocationExceptionOnMovement()
    {
        var loc = StockLocation.Create("KIT-01", "Kitchen 1", StockLocationType.Kitchen, isActive: false);

        var act = () => loc.EnsureActiveForMovement();

        act.Should().Throw<InactiveStockLocationException>()
            .WithMessage("*inactive*");
    }

    [Fact]
    public void CreateStockItemWithValidParametersNormalizesCodeAndUnit()
    {
        var item = StockItem.Create("sku-flour-01", "Wheat Flour Type 00", StockItemType.RawMaterial, "KG");

        item.Code.Should().Be("SKU-FLOUR-01");
        item.Name.Should().Be("Wheat Flour Type 00");
        item.ItemType.Should().Be(StockItemType.RawMaterial);
        item.TrackingUnitCode.Should().Be("kg");
        item.IsActive.Should().BeTrue();
    }

    [Fact]
    public void InactiveStockItemThrowsInactiveStockItemExceptionOnMovement()
    {
        var item = StockItem.Create("SKU-OIL", "Olive Oil", StockItemType.RawMaterial, "l", isActive: false);

        var act = () => item.EnsureActiveForMovement();

        act.Should().Throw<InactiveStockItemException>()
            .WithMessage("*inactive*");
    }

    [Fact]
    public void CreateStockItemWithNegativeReorderPointThrows()
    {
        var act = () => StockItem.Create("SKU-NEG", "Negative Test", StockItemType.RawMaterial, "kg", reorderPoint: -1m);

        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("reorderPoint");
    }

    [Fact]
    public void UpdateWithNegativeReorderPointThrows()
    {
        var item = StockItem.Create("SKU-POS", "Positive Test", StockItemType.RawMaterial, "kg");

        var act = () => item.Update(item.Name, item.ItemType, item.TrackingUnitCode, item.DefaultLocationId, item.IsActive, reorderPoint: -5m);

        act.Should().Throw<ArgumentOutOfRangeException>().WithParameterName("reorderPoint");
    }

    [Fact]
    public void UpdateCanSetAndClearReorderPoint()
    {
        var item = StockItem.Create("SKU-RP", "Reorder Point Test", StockItemType.RawMaterial, "kg");
        item.ReorderPoint.Should().BeNull();

        item.Update(item.Name, item.ItemType, item.TrackingUnitCode, item.DefaultLocationId, item.IsActive, reorderPoint: 5m);
        item.ReorderPoint.Should().Be(5m);

        item.Update(item.Name, item.ItemType, item.TrackingUnitCode, item.DefaultLocationId, item.IsActive, reorderPoint: null);
        item.ReorderPoint.Should().BeNull();
    }

    [Fact]
    public async Task SetReorderPointAsyncUpdatesTheItem()
    {
        var itemRepo = new FakeItemRepository();
        var item = StockItem.Create("SKU-SVC", "Service Test", StockItemType.RawMaterial, "kg");
        await itemRepo.AddAsync(item);

        var service = new StockMasterService(new FakeLocationRepository(), itemRepo, new FakeMappingRepository(), new UnitConverter(), new FakeModifierMappingRepository());
        var updated = await service.SetReorderPointAsync(item.Id, 3.5m);

        updated.ReorderPoint.Should().Be(3.5m);
        (await itemRepo.GetByIdAsync(item.Id))!.ReorderPoint.Should().Be(3.5m);
    }

    [Fact]
    public async Task SetDefaultLocationAsyncSetsAndClearsTheLocation()
    {
        var locationRepo = new FakeLocationRepository();
        var location = StockLocation.Create("LOC-A", "Depo A", StockLocationType.Warehouse);
        await locationRepo.AddAsync(location);
        var itemRepo = new FakeItemRepository();
        var item = StockItem.Create("SKU-LOC", "Location Test", StockItemType.RawMaterial, "kg", reorderPoint: 4m);
        await itemRepo.AddAsync(item);
        var service = new StockMasterService(locationRepo, itemRepo, new FakeMappingRepository(), new UnitConverter(), new FakeModifierMappingRepository());

        var set = await service.SetDefaultLocationAsync(item.Id, location.Id);
        set.DefaultLocationId.Should().Be(location.Id);
        set.ReorderPoint.Should().Be(4m);
        (await itemRepo.GetByIdAsync(item.Id))!.DefaultLocationId.Should().Be(location.Id);

        var cleared = await service.SetDefaultLocationAsync(item.Id, null);
        cleared.DefaultLocationId.Should().BeNull();
        (await itemRepo.GetByIdAsync(item.Id))!.DefaultLocationId.Should().BeNull();
    }

    [Fact]
    public async Task SetDefaultLocationAsyncRefusesAnUnknownItemAnUnknownLocationAndAnInactiveLocation()
    {
        var locationRepo = new FakeLocationRepository();
        var inactive = StockLocation.Create("LOC-OFF", "Kapalı depo", StockLocationType.DryStorage, isActive: false);
        await locationRepo.AddAsync(inactive);
        var itemRepo = new FakeItemRepository();
        var item = StockItem.Create("SKU-REF", "Refuse Test", StockItemType.RawMaterial, "kg");
        await itemRepo.AddAsync(item);
        var service = new StockMasterService(locationRepo, itemRepo, new FakeMappingRepository(), new UnitConverter(), new FakeModifierMappingRepository());

        await service.Invoking(s => s.SetDefaultLocationAsync(Guid.NewGuid(), null)).Should().ThrowAsync<StockItemNotFoundException>();
        await service.Invoking(s => s.SetDefaultLocationAsync(item.Id, Guid.NewGuid())).Should().ThrowAsync<StockLocationNotFoundException>();
        await service.Invoking(s => s.SetDefaultLocationAsync(item.Id, inactive.Id)).Should().ThrowAsync<InactiveStockLocationException>();
        (await itemRepo.GetByIdAsync(item.Id))!.DefaultLocationId.Should().BeNull();
    }

    [Fact]
    public async Task AssignProductRefusesAnItemWithoutADefaultLocation()
    {
        var itemRepo = new FakeItemRepository();
        var item = StockItem.Create("SKU-NOLOC", "Lokasyonsuz", StockItemType.RawMaterial, "kg");
        await itemRepo.AddAsync(item);
        var service = new StockMasterService(new FakeLocationRepository(), itemRepo, new FakeMappingRepository(), new UnitConverter(), new FakeModifierMappingRepository());

        var act = () => service.AssignProductToStockItemAsync(Guid.NewGuid(), item.Id);

        await act.Should().ThrowAsync<StockItemHasNoDefaultLocationException>();
    }

    [Fact]
    public async Task AssignModifierRefusesAnItemWithoutADefaultLocation()
    {
        var itemRepo = new FakeItemRepository();
        var item = StockItem.Create("SKU-NOLOC-M", "Lokasyonsuz modifier", StockItemType.RawMaterial, "kg");
        await itemRepo.AddAsync(item);
        var modifiers = new FakeModifierMappingRepository();
        var service = new StockMasterService(new FakeLocationRepository(), itemRepo, new FakeMappingRepository(), new UnitConverter(), modifiers);

        var act = () => service.AssignModifierToStockItemAsync(Guid.NewGuid(), item.Id);

        await act.Should().ThrowAsync<StockItemHasNoDefaultLocationException>();
        modifiers.Mappings.Should().BeEmpty();
    }

    [Fact]
    public async Task AssignModifierStoresTheMappingWhenTheItemHasADefaultLocation()
    {
        var locationRepo = new FakeLocationRepository();
        var location = StockLocation.Create("LOC-M", "Depo M", StockLocationType.Warehouse);
        await locationRepo.AddAsync(location);
        var itemRepo = new FakeItemRepository();
        var item = StockItem.Create("SKU-MOD", "Modifier", StockItemType.RawMaterial, "kg", defaultLocationId: location.Id);
        await itemRepo.AddAsync(item);
        var modifiers = new FakeModifierMappingRepository();
        var service = new StockMasterService(locationRepo, itemRepo, new FakeMappingRepository(), new UnitConverter(), modifiers);
        var modifierId = Guid.NewGuid();

        await service.AssignModifierToStockItemAsync(modifierId, item.Id, 2m);

        modifiers.Mappings.Should().ContainSingle(m => m.ModifierId == modifierId && m.StockItemId == item.Id && m.QuantityMultiplier == 2m);
    }

    [Fact]
    public async Task ClearingTheDefaultLocationIsRefusedWhileAProductIsMapped()
    {
        var locationRepo = new FakeLocationRepository();
        var location = StockLocation.Create("LOC-P", "Depo P", StockLocationType.Warehouse);
        await locationRepo.AddAsync(location);
        var itemRepo = new FakeItemRepository();
        var item = StockItem.Create("SKU-PMAP", "Ürün eşleme", StockItemType.RawMaterial, "kg", defaultLocationId: location.Id);
        await itemRepo.AddAsync(item);
        var products = new FakeMappingRepository();
        products.Mappings.Add(new ProductStockMapping(Guid.NewGuid(), item.Id, 1m, null));
        var service = new StockMasterService(locationRepo, itemRepo, products, new UnitConverter(), new FakeModifierMappingRepository());

        var act = () => service.SetDefaultLocationAsync(item.Id, null);

        await act.Should().ThrowAsync<StockItemDefaultLocationRequiredException>();
        (await itemRepo.GetByIdAsync(item.Id))!.DefaultLocationId.Should().Be(location.Id);
    }

    [Fact]
    public async Task ClearingTheDefaultLocationIsRefusedWhileAModifierIsMapped()
    {
        var locationRepo = new FakeLocationRepository();
        var location = StockLocation.Create("LOC-MM", "Depo MM", StockLocationType.Warehouse);
        await locationRepo.AddAsync(location);
        var itemRepo = new FakeItemRepository();
        var item = StockItem.Create("SKU-MMAP", "Modifier eşleme", StockItemType.RawMaterial, "kg", defaultLocationId: location.Id);
        await itemRepo.AddAsync(item);
        var modifiers = new FakeModifierMappingRepository();
        modifiers.Mappings.Add(new ModifierStockMapping(Guid.NewGuid(), item.Id));
        var service = new StockMasterService(locationRepo, itemRepo, new FakeMappingRepository(), new UnitConverter(), modifiers);

        var act = () => service.SetDefaultLocationAsync(item.Id, null);

        await act.Should().ThrowAsync<StockItemDefaultLocationRequiredException>();
        (await itemRepo.GetByIdAsync(item.Id))!.DefaultLocationId.Should().Be(location.Id);
    }

    [Fact]
    public void ProductStockMappingRequiresPositiveMultiplier()
    {
        var prodId = Guid.NewGuid();
        var stockId = Guid.NewGuid();

        var act = () => new ProductStockMapping(prodId, stockId, 0m);

        act.Should().Throw<InvalidProductStockMappingException>()
            .WithMessage("*greater than zero*");
    }

    [Fact]
    public void StockMasterServiceRejectsUnknownTrackingUnit()
    {
        var unitConverter = new UnitConverter();
        var service = new StockMasterService(
            new FakeLocationRepository(),
            new FakeItemRepository(),
            new FakeMappingRepository(),
            unitConverter,
            new FakeModifierMappingRepository());

        var act = () => service.CreateStockItemAsync(
            code: "SKU-TEST",
            name: "Test Item",
            itemType: StockItemType.RawMaterial,
            trackingUnitCode: "nonexistent_unit_xyz");

        act.Should().ThrowAsync<UnknownUnitException>();
    }

    [Fact]
    public void StockMasterServiceRejectsInactiveDefaultLocation()
    {
        var locRepo = new FakeLocationRepository();
        var inactiveLoc = StockLocation.Create("LOC-OFF", "Offline Store", StockLocationType.DryStorage, isActive: false);
        locRepo.Items[inactiveLoc.Id] = inactiveLoc;
        locRepo.ItemsByCode[inactiveLoc.Code] = inactiveLoc;

        var service = new StockMasterService(
            locRepo,
            new FakeItemRepository(),
            new FakeMappingRepository(),
            new UnitConverter(),
            new FakeModifierMappingRepository());

        var act = () => service.CreateStockItemAsync(
            code: "SKU-DRY",
            name: "Dry Beans",
            itemType: StockItemType.RawMaterial,
            trackingUnitCode: "kg",
            defaultLocationId: inactiveLoc.Id);

        act.Should().ThrowAsync<InactiveStockLocationException>()
            .WithMessage("*Cannot set inactive stock location*");
    }

    private sealed class FakeLocationRepository : IStockLocationRepository
    {
        public Dictionary<Guid, StockLocation> Items { get; } = new();
        public Dictionary<string, StockLocation> ItemsByCode { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task AddAsync(StockLocation location, CancellationToken ct = default)
        {
            Items[location.Id] = location;
            ItemsByCode[location.Code] = location;
            return Task.CompletedTask;
        }

        public Task<StockLocation?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(Items.TryGetValue(id, out var loc) ? loc : null);

        public Task<StockLocation?> GetByCodeAsync(string code, CancellationToken ct = default)
            => Task.FromResult(ItemsByCode.TryGetValue(code, out var loc) ? loc : null);

        public Task<IReadOnlyList<StockLocation>> GetAllAsync(bool activeOnly = false, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<StockLocation>>(Items.Values.Where(l => !activeOnly || l.IsActive).ToList());

        public Task UpdateAsync(StockLocation location, CancellationToken ct = default)
        {
            Items[location.Id] = location;
            ItemsByCode[location.Code] = location;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(Guid id, CancellationToken ct = default)
        {
            if (Items.Remove(id, out var loc))
                ItemsByCode.Remove(loc.Code);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeItemRepository : IStockItemRepository
    {
        public Dictionary<Guid, StockItem> Items { get; } = new();
        public Dictionary<string, StockItem> ItemsByCode { get; } = new(StringComparer.OrdinalIgnoreCase);

        public Task AddAsync(StockItem item, CancellationToken ct = default)
        {
            Items[item.Id] = item;
            ItemsByCode[item.Code] = item;
            return Task.CompletedTask;
        }

        public Task<StockItem?> GetByIdAsync(Guid id, CancellationToken ct = default)
            => Task.FromResult(Items.TryGetValue(id, out var item) ? item : null);

        public Task<IReadOnlyList<StockItem>> GetByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<StockItem>>(Items.Values.Where(i => ids.Contains(i.Id)).ToList());

        public Task<StockItem?> GetByCodeAsync(string code, CancellationToken ct = default)
            => Task.FromResult(ItemsByCode.TryGetValue(code, out var item) ? item : null);

        public Task<IReadOnlyList<StockItem>> GetAllAsync(bool activeOnly = false, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<StockItem>>(Items.Values.Where(i => !activeOnly || i.IsActive).ToList());

        public Task<IReadOnlyList<StockItem>> GetByTypeAsync(StockItemType itemType, bool activeOnly = false, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<StockItem>>(Items.Values.Where(i => i.ItemType == itemType && (!activeOnly || i.IsActive)).ToList());

        public Task UpdateAsync(StockItem item, CancellationToken ct = default)
        {
            Items[item.Id] = item;
            ItemsByCode[item.Code] = item;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(Guid id, CancellationToken ct = default)
        {
            if (Items.Remove(id, out var item))
                ItemsByCode.Remove(item.Code);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeMappingRepository : IProductStockMappingRepository
    {
        public List<ProductStockMapping> Mappings { get; } = new();

        public Task AddOrUpdateAsync(ProductStockMapping mapping, CancellationToken ct = default)
        {
            Mappings.RemoveAll(m => m.ProductId == mapping.ProductId && m.StockItemId == mapping.StockItemId);
            Mappings.Add(mapping);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ProductStockMapping>> GetByProductIdAsync(Guid productId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ProductStockMapping>>(Mappings.Where(m => m.ProductId == productId).ToList());

        public Task<IReadOnlyList<ProductStockMapping>> GetByProductIdsAsync(IReadOnlyCollection<Guid> productIds, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ProductStockMapping>>(Mappings.Where(m => productIds.Contains(m.ProductId)).ToList());

        public Task<IReadOnlyList<ProductStockMapping>> GetByStockItemIdAsync(Guid stockItemId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ProductStockMapping>>(Mappings.Where(m => m.StockItemId == stockItemId).ToList());

        public Task RemoveAsync(Guid productId, Guid stockItemId, CancellationToken ct = default)
        {
            Mappings.RemoveAll(m => m.ProductId == productId && m.StockItemId == stockItemId);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<UnlocatedStockMapping>> GetUnlocatedStockMappingsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<UnlocatedStockMapping>>([]);
    }

    private sealed class FakeModifierMappingRepository : IModifierStockMappingRepository
    {
        public List<ModifierStockMapping> Mappings { get; } = new();

        public Task AddOrUpdateAsync(ModifierStockMapping mapping, CancellationToken ct = default)
        {
            Mappings.RemoveAll(m => m.ModifierId == mapping.ModifierId && m.StockItemId == mapping.StockItemId);
            Mappings.Add(mapping);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ModifierStockMapping>> GetByModifierIdAsync(Guid modifierId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ModifierStockMapping>>(Mappings.Where(m => m.ModifierId == modifierId).ToList());

        public Task<IReadOnlyList<ModifierStockMapping>> GetByModifierIdsAsync(IReadOnlyCollection<Guid> modifierIds, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ModifierStockMapping>>(Mappings.Where(m => modifierIds.Contains(m.ModifierId)).ToList());

        public Task<IReadOnlyList<ModifierStockMapping>> GetByStockItemIdAsync(Guid stockItemId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<ModifierStockMapping>>(Mappings.Where(m => m.StockItemId == stockItemId).ToList());

        public Task<bool> RemoveAsync(Guid modifierId, Guid stockItemId, CancellationToken ct = default)
        {
            var removed = Mappings.RemoveAll(m => m.ModifierId == modifierId && m.StockItemId == stockItemId) > 0;
            return Task.FromResult(removed);
        }

        public Task<IReadOnlyList<UnlocatedStockMapping>> GetUnlocatedStockMappingsAsync(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<UnlocatedStockMapping>>([]);
    }
}
