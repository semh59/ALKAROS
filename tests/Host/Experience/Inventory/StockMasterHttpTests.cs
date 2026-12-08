using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ALKAROS.Host.Experience.Inventory;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ALKAROS.Host.Experience.Inventory.Tests;

/// <summary>
/// V1-RMD-143: <c>StockMasterEndpoints</c> itself (stock locations/items and
/// product-stock mappings) had zero dedicated HTTP coverage — its behavior
/// was only ever exercised indirectly through Orders/NFC's own stock
/// consumption assertions. These prove a real HTTP client can configure a
/// product's BOM and see the computed available quantity, and that the
/// manager-only permission gate is actually enforced.
/// </summary>
[Collection("Inventory management PostgreSQL HTTP")]
public sealed class StockMasterHttpTests : IAsyncLifetime
{
    private readonly StockMasterTestDatabase _database = new();
    private WebApplication? _application;
    private Uri? _baseAddress;

    public async Task InitializeAsync()
    {
        await _database.InitializeAsync();

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(_database.DataSource);
        builder.Services.AddStockMasterExperience();

        _application = builder.Build();
        _application.MapStockMasterApi();
        await _application.StartAsync();
        var addresses = _application.Services
            .GetRequiredService<IServer>()
            .Features
            .Get<IServerAddressesFeature>();
        _baseAddress = new Uri(Assert.Single(addresses!.Addresses), UriKind.Absolute);
    }

    public async Task DisposeAsync()
    {
        if (_application is not null)
            await _application.DisposeAsync();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task MissingAndUnpermissionedSessionsAreRejectedWithoutMutation()
    {
        var request = new CreateStockLocationV1("AUTH-" + Guid.NewGuid().ToString("N")[..8], "Auth Test", "Warehouse");

        using var anonymous = CreateClient(null);
        using var unauthorized = await anonymous.PostAsJsonAsync("/api/v1/management/inventory/stock-locations", request);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Equal("UNAUTHORIZED", (await ReadErrorAsync(unauthorized)).Error.Code);

        using var denied = CreateClient(StockMasterTestDatabase.DeniedToken);
        using var forbidden = await denied.PostAsJsonAsync("/api/v1/management/inventory/stock-locations", request);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal("FORBIDDEN", (await ReadErrorAsync(forbidden)).Error.Code);
    }

    [Fact]
    public async Task CreatingAStockLocationOverHttpPersistsIt()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var code = "LOC-" + Guid.NewGuid().ToString("N")[..8];

        using var create = await client.PostAsJsonAsync(
            "/api/v1/management/inventory/stock-locations", new CreateStockLocationV1(code, "Main Kitchen", "Kitchen"));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<StockLocationV1>();
        // StockLocation normalizes its code to upper-invariant on construction.
        Assert.Equal(code.ToUpperInvariant(), created!.Code);
        Assert.Equal("Kitchen", created.LocationType);
        Assert.True(created.IsActive);

        using var list = await client.GetAsync("/api/v1/management/inventory/stock-locations?activeOnly=true");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var locations = await list.Content.ReadFromJsonAsync<List<StockLocationV1>>();
        Assert.Contains(locations!, l => l.Id == created.Id);
    }

    [Fact]
    public async Task CreatingAStockItemOverHttpPersistsIt()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var locationId = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var code = "ITEM-" + Guid.NewGuid().ToString("N")[..8];

        using var create = await client.PostAsJsonAsync(
            "/api/v1/management/inventory/stock-items",
            new CreateStockItemV1(code, "Chicken Breast", "RawMaterial", "kg", locationId));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var created = await create.Content.ReadFromJsonAsync<StockItemV1>();
        // StockItem normalizes its code to upper-invariant on construction.
        Assert.Equal(code.ToUpperInvariant(), created!.Code);
        Assert.Equal(locationId, created.DefaultLocationId);

        using var list = await client.GetAsync("/api/v1/management/inventory/stock-items?activeOnly=true");
        var items = await list.Content.ReadFromJsonAsync<List<StockItemV1>>();
        Assert.Contains(items!, i => i.Id == created.Id);
    }

    [Theory]
    [InlineData("/stock-items", "", "Adı var", "RawMaterial", "kg", "Kod boş olamaz.")]
    [InlineData("/stock-items", "K-1", " ", "RawMaterial", "kg", "Ad boş olamaz.")]
    [InlineData("/stock-items", "K-1", "Adı var", "RawMaterial", "", "Takip birimi boş olamaz.")]
    [InlineData("/stock-items", "K-1", "Adı var", "Nonsense", "kg", "Stok türü geçersiz.")]
    [InlineData("/stock-items", "K-1", "Adı var", "99", "kg", "Stok türü geçersiz.")]
    [InlineData("/stock-items", "K-1", "Adı var", "", "kg", "Stok türü geçersiz.")]
    [InlineData("/stock-items", "   ", "Adı var", "RawMaterial", "kg", "Kod boş olamaz.")]
    [InlineData("/stock-items", "K-1", "Adı var", "RawMaterial", "xyz", "Birim tanınmıyor.")]
    [InlineData("/stock-locations", "   ", "Adı var", "Kitchen", "", "Kod boş olamaz.")]
    [InlineData("/stock-locations", "L-1", "Adı var", "", "", "Konum türü geçersiz.")]
    [InlineData("/stock-locations", "", "Adı var", "Kitchen", "", "Kod boş olamaz.")]
    [InlineData("/stock-locations", "L-1", "", "Kitchen", "", "Ad boş olamaz.")]
    [InlineData("/stock-locations", "L-1", "Adı var", "Nonsense", "", "Konum türü geçersiz.")]
    public async Task ACreationThatIsMissingSomethingSaysWhatIsWrongInTurkish(string path, string code, string name, string type, string unit, string sentence)
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        object body = path == "/stock-items"
            ? new CreateStockItemV1(code, name, type, unit)
            : new CreateStockLocationV1(code, name, type);

        using var response = await client.PostAsJsonAsync("/api/v1/management/inventory" + path, body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = (await ReadErrorAsync(response)).Error;
        Assert.Equal(("VALIDATION_FAILED", sentence), (error.Code, error.Message));
        var list = await client.GetFromJsonAsync<List<JsonElement>>("/api/v1/management/inventory" + path);
        Assert.DoesNotContain(list!, entry => entry.GetProperty("code").GetString()!.StartsWith("K-1", StringComparison.Ordinal) || entry.GetProperty("code").GetString()!.StartsWith("L-1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ANegativeReorderPointSaysSoInTurkish()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/management/inventory/stock-items", new CreateStockItemV1("K-1", "Adı var", "RawMaterial", "kg", null, true, -1m));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Yeniden sipariş noktası negatif olamaz.", (await ReadErrorAsync(response)).Error.Message);
    }

    [Fact]
    public async Task ASessionWithoutRightsGetsTheSessionAnswerBeforeAnyFieldSentence()
    {
        using var anonymous = CreateClient(null);
        using var noSession = await anonymous.PostAsJsonAsync("/api/v1/management/inventory/stock-items", new CreateStockItemV1("", "", "Nonsense", ""));
        using var denied = CreateClient(StockMasterTestDatabase.DeniedToken);
        using var noRight = await denied.PostAsJsonAsync("/api/v1/management/inventory/stock-items", new CreateStockItemV1("", "", "Nonsense", ""));

        Assert.Equal(HttpStatusCode.Unauthorized, noSession.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, noRight.StatusCode);
    }

    [Fact]
    public async Task DuplicateStockItemCodeIsRejectedWithConflict()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var code = "DUP-" + Guid.NewGuid().ToString("N")[..8];
        var request = new CreateStockItemV1(code, "Duplicate", "RawMaterial", "kg");

        using var first = await client.PostAsJsonAsync("/api/v1/management/inventory/stock-items", request);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        using var second = await client.PostAsJsonAsync("/api/v1/management/inventory/stock-items", request);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("DUPLICATE_RESOURCE", (await ReadErrorAsync(second)).Error.Code);
    }

    [Fact]
    public async Task AssigningAndListingAProductStockMappingComputesAvailableQuantity()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var locationId = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], locationId, "adet");
        await _database.SeedStockBalanceAsync(stockItemId, locationId, onHandQuantity: 40m);
        // V1-RMD-156: product_stock_mappings.product_id is FK'd to
        // catalog.products now — a mapping pointing at a product that never
        // existed (a typo, or one since deleted) used to insert cleanly and
        // then silently never match at Accept time, so stock quietly stopped
        // being consumed for that product with no error anywhere. A bare Guid
        // standing in for "a product not created yet" was the same failure
        // mode by another name; the product has to exist first.
        var productId = await _database.SeedProductAsync("SKU-" + Guid.NewGuid().ToString("N")[..8]);

        using var assign = await client.PostAsJsonAsync(
            $"/api/v1/management/inventory/products/{productId:D}/stock-mappings",
            new AssignProductStockMappingV1(stockItemId, QuantityMultiplier: 2m));
        Assert.Equal(HttpStatusCode.OK, assign.StatusCode);
        Assert.Equal(1, await _database.CountProductStockMappingsAsync(productId));

        using var list = await client.GetAsync($"/api/v1/management/inventory/products/{productId:D}/stock-mappings");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var mappings = await list.Content.ReadFromJsonAsync<List<ProductStockMappingV1>>();
        var mapping = Assert.Single(mappings!);
        Assert.Equal(stockItemId, mapping.StockItemId);
        Assert.Equal(2m, mapping.QuantityMultiplier);
        // 40 on hand / multiplier 2 -> 20 sellable units of this product.
        Assert.Equal(20m, mapping.AvailableQuantity);
    }

    [Fact]
    public async Task AModifierStockMappingCanBeAssignedListedAndRemoved()
    {
        // V1-RMD-152: a modifier is not a catalog.products row, so the
        // product route above cannot express what an extra consumes. Same
        // three operations, its own table.
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var locationId = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], locationId, "adet");
        await _database.SeedStockBalanceAsync(stockItemId, locationId, onHandQuantity: 30m);
        // V1-RMD-156: modifier_stock_mappings.modifier_id is FK'd to
        // catalog.modifiers now, same reasoning as the product mapping above.
        var modifierId = await _database.SeedModifierAsync("MOD-" + Guid.NewGuid().ToString("N")[..8]);

        using var assign = await client.PostAsJsonAsync(
            $"/api/v1/management/inventory/modifiers/{modifierId:D}/stock-mappings",
            new AssignModifierStockMappingV1(stockItemId, QuantityMultiplier: 3m));
        Assert.Equal(HttpStatusCode.OK, assign.StatusCode);

        using var list = await client.GetAsync($"/api/v1/management/inventory/modifiers/{modifierId:D}/stock-mappings");
        var mappings = await list.Content.ReadFromJsonAsync<List<ModifierStockMappingV1>>();
        var mapping = Assert.Single(mappings!);
        Assert.Equal(stockItemId, mapping.StockItemId);
        Assert.Equal(3m, mapping.QuantityMultiplier);
        // 30 on hand / multiplier 3 -> 10 helpings of this extra.
        Assert.Equal(10m, mapping.AvailableQuantity);

        using var remove = await client.DeleteAsync(
            $"/api/v1/management/inventory/modifiers/{modifierId:D}/stock-mappings/{stockItemId:D}");
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

        using var afterRemoval = await client.GetAsync($"/api/v1/management/inventory/modifiers/{modifierId:D}/stock-mappings");
        Assert.Empty((await afterRemoval.Content.ReadFromJsonAsync<List<ModifierStockMappingV1>>())!);
    }

    [Fact]
    public async Task RemovingAModifierMappingThatDoesNotExistIsNotFound()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);

        using var remove = await client.DeleteAsync(
            $"/api/v1/management/inventory/modifiers/{Guid.NewGuid():D}/stock-mappings/{Guid.NewGuid():D}");

        Assert.Equal(HttpStatusCode.NotFound, remove.StatusCode);
    }

    [Fact]
    public async Task UnmappedProductHasAnEmptyMappingList()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        using var list = await client.GetAsync($"/api/v1/management/inventory/products/{Guid.NewGuid():D}/stock-mappings");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var mappings = await list.Content.ReadFromJsonAsync<List<ProductStockMappingV1>>();
        Assert.Empty(mappings!);
    }

    [Fact]
    public async Task MappingAgainstAnUnknownStockItemIsRejectedWithoutMutation()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var productId = Guid.NewGuid();

        using var assign = await client.PostAsJsonAsync(
            $"/api/v1/management/inventory/products/{productId:D}/stock-mappings",
            new AssignProductStockMappingV1(Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.NotFound, assign.StatusCode);
        Assert.Equal("NOT_FOUND", (await ReadErrorAsync(assign)).Error.Code);
        Assert.Equal(0, await _database.CountProductStockMappingsAsync(productId));
    }

    [Fact]
    public async Task MappingAnItemWithoutDefaultLocationIsRefusedWithATurkishMessage()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8]);
        var productId = await _database.SeedProductAsync("SKU-" + Guid.NewGuid().ToString("N")[..8]);

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/management/inventory/products/{productId:D}/stock-mappings",
            new AssignProductStockMappingV1(stockItemId));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<StockMasterApiErrorEnvelopeV1>();
        Assert.Equal("STOCK_ITEM_MISCONFIGURED", error!.Error.Code);
        Assert.Equal("Bu stok kalemi için varsayılan konum tanımlı değil; ürün bağlamadan önce konum seçin.", error.Error.Message);
        Assert.Equal(0, await _database.CountProductStockMappingsAsync(productId));
    }

    [Fact]
    public async Task ModifierMappingIsRefusedForAnItemWithoutADefaultLocation()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8]);
        var modifierId = await _database.SeedModifierAsync("MOD-" + Guid.NewGuid().ToString("N")[..8]);

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/management/inventory/modifiers/{modifierId:D}/stock-mappings",
            new AssignModifierStockMappingV1(stockItemId));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<StockMasterApiErrorEnvelopeV1>();
        Assert.Equal("STOCK_ITEM_MISCONFIGURED", error!.Error.Code);
    }

    [Fact]
    public async Task ClearingTheDefaultLocationOfAMappedItemIsRefused()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var locationId = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], locationId, "adet");
        var productId = await _database.SeedProductAsync("SKU-" + Guid.NewGuid().ToString("N")[..8]);
        using (var mapped = await client.PostAsJsonAsync(
            $"/api/v1/management/inventory/products/{productId:D}/stock-mappings",
            new AssignProductStockMappingV1(stockItemId)))
        {
            Assert.Equal(HttpStatusCode.OK, mapped.StatusCode);
        }

        using var response = await client.PutAsJsonAsync(
            $"/api/v1/management/inventory/stock-items/{stockItemId:D}/default-location",
            new SetDefaultLocationV1(null));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<StockMasterApiErrorEnvelopeV1>();
        Assert.Equal("STOCK_ITEM_MISCONFIGURED", error!.Error.Code);
    }

    [Fact]
    public async Task ConfigurationGapsRouteAnswersWithTheManagersList()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);

        using var response = await client.GetAsync("/api/v1/management/inventory/stock-configuration-gaps");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(await response.Content.ReadFromJsonAsync<List<UnlocatedStockMappingV1>>());
    }

    /// <summary>
    /// V1-RMD-143 follow-up (2026-09-09 deep review): a manager mapping a
    /// product to the wrong stock item had no way to undo it —
    /// IProductStockMappingRepository.RemoveAsync existed but nothing ever
    /// called it.
    /// </summary>
    [Fact]
    public async Task RemovingAProductStockMappingDeletesItAndOnlyIt()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var locationId = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], locationId, "adet");
        var otherStockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], locationId, "adet");
        // V1-RMD-156: needs a real product now — see the note on
        // AssigningAndListingAProductStockMappingComputesAvailableQuantity.
        var productId = await _database.SeedProductAsync("SKU-" + Guid.NewGuid().ToString("N")[..8]);
        using var first = await client.PostAsJsonAsync(
            $"/api/v1/management/inventory/products/{productId:D}/stock-mappings",
            new AssignProductStockMappingV1(stockItemId));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var second = await client.PostAsJsonAsync(
            $"/api/v1/management/inventory/products/{productId:D}/stock-mappings",
            new AssignProductStockMappingV1(otherStockItemId));
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(2, await _database.CountProductStockMappingsAsync(productId));

        using var delete = await client.DeleteAsync(
            $"/api/v1/management/inventory/products/{productId:D}/stock-mappings/{stockItemId:D}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        // Only the targeted (product, stockItem) pair is gone — the other
        // mapping for the same product survives untouched.
        Assert.Equal(1, await _database.CountProductStockMappingsAsync(productId));
        using var list = await client.GetAsync($"/api/v1/management/inventory/products/{productId:D}/stock-mappings");
        var remaining = Assert.Single((await list.Content.ReadFromJsonAsync<List<ProductStockMappingV1>>())!);
        Assert.Equal(otherStockItemId, remaining.StockItemId);
    }

    [Fact]
    public async Task RemovingANonExistentMappingIsRefusedWithNotFound()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);

        using var delete = await client.DeleteAsync(
            $"/api/v1/management/inventory/products/{Guid.NewGuid():D}/stock-mappings/{Guid.NewGuid():D}");

        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
        Assert.Equal("NOT_FOUND", (await ReadErrorAsync(delete)).Error.Code);
    }

    [Fact]
    public async Task SettingAndClearingAReorderPointPersistsIt()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var itemCode = "ITEM-" + Guid.NewGuid().ToString("N")[..8];
        using var create = await client.PostAsJsonAsync(
            "/api/v1/management/inventory/stock-items", new CreateStockItemV1(itemCode, "Reorder Point HTTP", "RawMaterial", "kg"));
        var created = await create.Content.ReadFromJsonAsync<StockItemV1>();
        Assert.Null(created!.ReorderPoint);

        using var set = await client.PutAsJsonAsync(
            $"/api/v1/management/inventory/stock-items/{created.Id:D}/reorder-point", new SetReorderPointV1(8.5m));
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        var updated = await set.Content.ReadFromJsonAsync<StockItemV1>();
        Assert.Equal(8.5m, updated!.ReorderPoint);

        using var clear = await client.PutAsJsonAsync(
            $"/api/v1/management/inventory/stock-items/{created.Id:D}/reorder-point", new SetReorderPointV1(null));
        var cleared = await clear.Content.ReadFromJsonAsync<StockItemV1>();
        Assert.Null(cleared!.ReorderPoint);
    }

    [Fact]
    public async Task SettingAReorderPointForAnUnknownStockItemIsNotFound()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);

        using var response = await client.PutAsJsonAsync(
            $"/api/v1/management/inventory/stock-items/{Guid.NewGuid():D}/reorder-point", new SetReorderPointV1(5m));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ChangingAndClearingTheDefaultLocationPersistsIt()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var first = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var second = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], first);

        using var set = await client.PutAsJsonAsync(
            $"/api/v1/management/inventory/stock-items/{stockItemId:D}/default-location", new SetDefaultLocationV1(second));
        Assert.Equal(HttpStatusCode.OK, set.StatusCode);
        Assert.Equal(second, (await set.Content.ReadFromJsonAsync<StockItemV1>())!.DefaultLocationId);

        using var clear = await client.PutAsJsonAsync(
            $"/api/v1/management/inventory/stock-items/{stockItemId:D}/default-location", new SetDefaultLocationV1(null));
        Assert.Null((await clear.Content.ReadFromJsonAsync<StockItemV1>())!.DefaultLocationId);
    }

    [Fact]
    public async Task ChangingTheDefaultLocationToAnUnknownLocationOrOfAnUnknownItemIsNotFoundAndKeepsTheOldLocation()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var location = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], location);

        using var unknownLocation = await client.PutAsJsonAsync(
            $"/api/v1/management/inventory/stock-items/{stockItemId:D}/default-location", new SetDefaultLocationV1(Guid.NewGuid()));
        using var unknownItem = await client.PutAsJsonAsync(
            $"/api/v1/management/inventory/stock-items/{Guid.NewGuid():D}/default-location", new SetDefaultLocationV1(location));

        Assert.Equal(HttpStatusCode.NotFound, unknownLocation.StatusCode);
        Assert.Equal("İstenen stok konumu bulunamadı.", (await ReadErrorAsync(unknownLocation)).Error.Message);
        Assert.Equal(HttpStatusCode.NotFound, unknownItem.StatusCode);
        using var read = await client.GetAsync("/api/v1/management/inventory/stock-items");
        var items = await read.Content.ReadFromJsonAsync<List<StockItemV1>>();
        Assert.Equal(location, items!.Single(item => item.Id == stockItemId).DefaultLocationId);
    }

    [Fact]
    public async Task AnInactiveDefaultLocationIsRefusedAsInactiveAndKeepsTheOldLocation()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var open = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var closed = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8], isActive: false);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], open);

        using var response = await client.PutAsJsonAsync(
            $"/api/v1/management/inventory/stock-items/{stockItemId:D}/default-location", new SetDefaultLocationV1(closed));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("INACTIVE_RESOURCE", (await ReadErrorAsync(response)).Error.Code);
        using var read = await client.GetAsync("/api/v1/management/inventory/stock-items");
        Assert.Equal(open, (await read.Content.ReadFromJsonAsync<List<StockItemV1>>())!.Single(item => item.Id == stockItemId).DefaultLocationId);
    }

    [Fact]
    public async Task AnItemThatHoldsStockKeepsItsDefaultLocationBecauseTheBalanceStaysWhereItIs()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var first = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var second = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], first);
        await _database.SeedStockBalanceAsync(stockItemId, first, 10m);
        var route = $"/api/v1/management/inventory/stock-items/{stockItemId:D}/default-location";

        using var move = await client.PutAsJsonAsync(route, new SetDefaultLocationV1(second));
        using var clear = await client.PutAsJsonAsync(route, new SetDefaultLocationV1(null));
        using var same = await client.PutAsJsonAsync(route, new SetDefaultLocationV1(first));

        Assert.Equal(HttpStatusCode.Conflict, move.StatusCode);
        var error = (await ReadErrorAsync(move)).Error;
        Assert.Equal("STOCK_LOCATION_LOCKED", error.Code);
        Assert.Equal("Bu kalemin stoku var; varsayılan konumu değiştirilemez.", error.Message);
        Assert.Equal(HttpStatusCode.Conflict, clear.StatusCode);
        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        Assert.Equal(first, (await same.Content.ReadFromJsonAsync<StockItemV1>())!.DefaultLocationId);
    }

    [Fact]
    public async Task AnUnauthorizedCallerCannotChangeTheDefaultLocation()
    {
        using var client = CreateClient(StockMasterTestDatabase.DeniedToken);

        using var response = await client.PutAsJsonAsync(
            $"/api/v1/management/inventory/stock-items/{Guid.NewGuid():D}/default-location", new SetDefaultLocationV1(null));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task RecordingAPhysicalCountAppliesTheDeltaAndReturnsIt()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var locationId = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], locationId);
        await _database.SeedStockBalanceAsync(stockItemId, locationId, 10m);

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/management/inventory/stock-items/{stockItemId:D}/physical-counts",
            new RecordPhysicalCountV1(locationId, 7m, "Fire tespit edildi"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<PhysicalCountResultV1>();
        Assert.Equal(10m, result!.PreviousOnHandQuantity);
        Assert.Equal(7m, result.NewOnHandQuantity);
        Assert.Equal(-3m, result.Delta);
    }

    [Fact]
    public async Task RecordingAPhysicalCountWithoutASessionIsRejected()
    {
        using var client = CreateClient(null);
        var locationId = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], locationId);

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/management/inventory/stock-items/{stockItemId:D}/physical-counts",
            new RecordPhysicalCountV1(locationId, 5m));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task RecordingAPhysicalCountForAnUnknownStockItemIsNotFound()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var locationId = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/management/inventory/stock-items/{Guid.NewGuid():D}/physical-counts",
            new RecordPhysicalCountV1(locationId, 5m));
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("NOT_FOUND", (await ReadErrorAsync(response)).Error.Code);
    }

    private static string TransferPath(Guid stockItemId) => $"/api/v1/management/inventory/stock-items/{stockItemId:D}/transfers";

    private async Task<(Guid Item, Guid From, Guid To)> SeedTransferAsync(decimal onHand)
    {
        var from = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var to = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var item = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], from);
        await _database.SeedStockBalanceAsync(item, from, onHand);
        return (item, from, to);
    }

    [Fact]
    public async Task ATransferMovesStockBetweenLocationsAsTwoLedgerMovementsAndARepeatedKeyMovesNothingMore()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var (item, from, to) = await SeedTransferAsync(10m);
        var request = new StockTransferV1(from, to, 4m, "Mutfağa taşındı", "transfer-key-1");

        using var first = await client.PostAsJsonAsync(TransferPath(item), request);
        using var replay = await client.PostAsJsonAsync(TransferPath(item), request);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var body = await first.Content.ReadFromJsonAsync<StockTransferResultV1>();
        Assert.Equal((6m, 4m, false), (body!.FromOnHand, body.ToOnHand, body.IsIdempotentReplay));
        var replayBody = await replay.Content.ReadFromJsonAsync<StockTransferResultV1>();
        Assert.Equal((body.TransferId, 6m, 4m, true), (replayBody!.TransferId, replayBody.FromOnHand, replayBody.ToOnHand, replayBody.IsIdempotentReplay));
        Assert.Equal((6m, 4m), (await _database.OnHandAsync(item, from), await _database.OnHandAsync(item, to)));
        Assert.Equal((2L, 1L), (await _database.TransferMovementCountAsync(item), await _database.TransferReferenceCountAsync(item)));
        Assert.Equal($"In:{to:D}:4.0000,Out:{from:D}:4.0000", await _database.TransferLedgerAsync(item));
    }

    [Fact]
    public async Task TwoIdenticalTransfersSentAtTheSameTimeMoveTheStockOnce()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var (item, from, to) = await SeedTransferAsync(10m);
        var request = new StockTransferV1(from, to, 4m, "Taşı", "transfer-key-concurrent");

        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => client.PostAsJsonAsync(TransferPath(item), request)));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal((6m, 4m), (await _database.OnHandAsync(item, from), await _database.OnHandAsync(item, to)));
        Assert.Equal(2L, await _database.TransferMovementCountAsync(item));
    }

    [Fact]
    public async Task ATransferCannotTakeStockThatIsReservedAtTheSource()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var from = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var to = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var item = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], from);
        await _database.SeedStockBalanceAsync(item, from, 10m, reservedQuantity: 8m);

        using var tooMuch = await client.PostAsJsonAsync(TransferPath(item), new StockTransferV1(from, to, 3m, "Taşı", "transfer-key-reserved-1"));
        using var fits = await client.PostAsJsonAsync(TransferPath(item), new StockTransferV1(from, to, 2m, "Taşı", "transfer-key-reserved-2"));

        Assert.Equal(HttpStatusCode.Conflict, tooMuch.StatusCode);
        Assert.Equal(HttpStatusCode.OK, fits.StatusCode);
        Assert.Equal((8m, 2m), (await _database.OnHandAsync(item, from), await _database.OnHandAsync(item, to)));
    }

    [Fact]
    public async Task ARepeatedTransferIsStillAnsweredAfterALocationWasDeactivated()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var (item, from, to) = await SeedTransferAsync(10m);
        var request = new StockTransferV1(from, to, 4m, "Taşı", "transfer-key-deactivated");
        using var first = await client.PostAsJsonAsync(TransferPath(item), request);
        await _database.DeactivateStockLocationAsync(to);

        using var replay = await client.PostAsJsonAsync(TransferPath(item), request);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.True((await replay.Content.ReadFromJsonAsync<StockTransferResultV1>())!.IsIdempotentReplay);
    }

    [Fact]
    public async Task ATransferBiggerThanTheSourceShelfIsRefusedAndNothingChanges()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var (item, from, to) = await SeedTransferAsync(3m);

        using var response = await client.PostAsJsonAsync(TransferPath(item), new StockTransferV1(from, to, 3.5m, "Taşı", "transfer-key-2"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("INSUFFICIENT_STOCK", (await ReadErrorAsync(response)).Error.Code);
        Assert.Equal(3m, await _database.OnHandAsync(item, from));
        Assert.Equal(0, await _database.TransferMovementCountAsync(item));
    }

    [Fact]
    public async Task TheSameKeyForADifferentTransferIsRefused()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var (item, from, to) = await SeedTransferAsync(10m);
        using var first = await client.PostAsJsonAsync(TransferPath(item), new StockTransferV1(from, to, 2m, "Taşı", "transfer-key-3"));

        using var other = await client.PostAsJsonAsync(TransferPath(item), new StockTransferV1(from, to, 5m, "Taşı", "transfer-key-3"));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
        Assert.Equal("IDEMPOTENCY_KEY_REUSED", (await ReadErrorAsync(other)).Error.Code);
        Assert.Equal(8m, await _database.OnHandAsync(item, from));
    }

    [Fact]
    public async Task ATransferNeedsTwoDifferentActiveLocationsAReasonAKeyAPositiveQuantityAndASession()
    {
        using var manager = CreateClient(StockMasterTestDatabase.ManagerToken);
        var (item, from, to) = await SeedTransferAsync(10m);
        var inactive = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8], isActive: false);
        var path = TransferPath(item);

        using var sameLocation = await manager.PostAsJsonAsync(path, new StockTransferV1(from, from, 1m, "Taşı", "k-a"));
        using var noReason = await manager.PostAsJsonAsync(path, new StockTransferV1(from, to, 1m, "  ", "k-b"));
        using var noKey = await manager.PostAsJsonAsync(path, new StockTransferV1(from, to, 1m, "Taşı", " "));
        using var zero = await manager.PostAsJsonAsync(path, new StockTransferV1(from, to, 0m, "Taşı", "k-c"));
        using var tooFine = await manager.PostAsJsonAsync(path, new StockTransferV1(from, to, 1.00001m, "Taşı", "k-g"));
        using var tooBig = await manager.PostAsJsonAsync(path, new StockTransferV1(from, to, 10_000_000_000m, "Taşı", "k-h"));
        using var toInactive = await manager.PostAsJsonAsync(path, new StockTransferV1(from, inactive, 1m, "Taşı", "k-d"));
        using var unknown = await manager.PostAsJsonAsync(path, new StockTransferV1(from, Guid.NewGuid(), 1m, "Taşı", "k-e"));
        using var anonymous = CreateClient(null);
        using var noSession = await anonymous.PostAsJsonAsync(path, new StockTransferV1(from, to, 1m, "Taşı", "k-f"));

        Assert.All(new[] { sameLocation, noReason, noKey, zero, tooFine, tooBig }, response => Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode));
        Assert.Equal(HttpStatusCode.Conflict, toInactive.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, noSession.StatusCode);
        Assert.Equal(10m, await _database.OnHandAsync(item, from));
        Assert.Equal(0, await _database.TransferMovementCountAsync(item));
    }

    [Fact]
    public async Task RecordingWasteRemovesRealStockOnceEvenWhenTheRequestIsRepeated()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var locationId = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], locationId);
        await _database.SeedStockBalanceAsync(stockItemId, locationId, 10m);
        var request = new RecordWasteV1(locationId, "Spoilage", 2.5m, "kg", "Buzdolabı arızası", null, "waste-rmd274-1");

        using var first = await client.PostAsJsonAsync($"/api/v1/management/inventory/stock-items/{stockItemId:D}/waste", request);
        using var replay = await client.PostAsJsonAsync($"/api/v1/management/inventory/stock-items/{stockItemId:D}/waste", request);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var firstBody = await first.Content.ReadFromJsonAsync<RecordWasteResultV1>();
        Assert.False(firstBody!.IsIdempotentReplay);
        Assert.Equal(StockMasterTestDatabase.ManagerUserId, firstBody.Record.RecordedBy);
        var replayBody = await replay.Content.ReadFromJsonAsync<RecordWasteResultV1>();
        Assert.True(replayBody!.IsIdempotentReplay);
        Assert.Equal(firstBody.Record.Id, replayBody.Record.Id);
        Assert.Equal(7.5m, await _database.OnHandAsync(stockItemId, locationId));
        Assert.Equal(1, await _database.WasteRecordCountAsync(stockItemId));
    }

    [Fact]
    public async Task WasteBiggerThanTheShelfIsRefusedAndNothingChanges()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var locationId = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], locationId);
        await _database.SeedStockBalanceAsync(stockItemId, locationId, 1m);

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/management/inventory/stock-items/{stockItemId:D}/waste",
            new RecordWasteV1(locationId, "Spoilage", 5m, "kg", "Çürüdü"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("INSUFFICIENT_STOCK", (await ReadErrorAsync(response)).Error.Code);
        Assert.Equal(1m, await _database.OnHandAsync(stockItemId, locationId));
        Assert.Equal(0, await _database.WasteRecordCountAsync(stockItemId));
    }

    [Fact]
    public async Task WasteNeedsAReasonAndAKnownSourceAndASession()
    {
        var locationId = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], locationId);
        await _database.SeedStockBalanceAsync(stockItemId, locationId, 5m);
        var path = $"/api/v1/management/inventory/stock-items/{stockItemId:D}/waste";

        using var manager = CreateClient(StockMasterTestDatabase.ManagerToken);
        using var noReason = await manager.PostAsJsonAsync(path, new RecordWasteV1(locationId, "Spoilage", 1m, "kg", "  "));
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        using var badSource = await manager.PostAsJsonAsync(path, new RecordWasteV1(locationId, "Nonsense", 1m, "kg", "x"));
        Assert.Equal(HttpStatusCode.BadRequest, badSource.StatusCode);
        Assert.Equal(5m, await _database.OnHandAsync(stockItemId, locationId));

        using var anonymous = CreateClient(null);
        using var noSession = await anonymous.PostAsJsonAsync(path, new RecordWasteV1(locationId, "Spoilage", 1m, "kg", "x"));
        Assert.Equal(HttpStatusCode.Unauthorized, noSession.StatusCode);
    }

    [Fact]
    public async Task WasteRecordsCanBeListedBySourceReference()
    {
        using var client = CreateClient(StockMasterTestDatabase.ManagerToken);
        var locationId = await _database.SeedStockLocationAsync("LOC-" + Guid.NewGuid().ToString("N")[..8]);
        var stockItemId = await _database.SeedStockItemAsync("ITEM-" + Guid.NewGuid().ToString("N")[..8], locationId);
        await _database.SeedStockBalanceAsync(stockItemId, locationId, 10m);
        var reference = Guid.NewGuid();
        using var recorded = await client.PostAsJsonAsync(
            $"/api/v1/management/inventory/stock-items/{stockItemId:D}/waste",
            new RecordWasteV1(locationId, "Production", 1m, "kg", "Üretim firesi", reference));
        Assert.Equal(HttpStatusCode.OK, recorded.StatusCode);

        var listed = await client.GetFromJsonAsync<WasteRecordV1[]>($"/api/v1/management/inventory/waste?wasteSource=Production&sourceReferenceId={reference:D}");

        Assert.Single(listed!);
        Assert.Equal(stockItemId, listed![0].StockItemId);
    }

    private HttpClient CreateClient(string? token)
    {
        var client = new HttpClient { BaseAddress = _baseAddress };
        if (token is not null)
            client.DefaultRequestHeaders.Add("Cookie", $"{StockMasterEndpoints.ManagerCookieName}={token}");
        return client;
    }

    private static async Task<StockMasterApiErrorEnvelopeV1> ReadErrorAsync(HttpResponseMessage response)
        => await response.Content.ReadFromJsonAsync<StockMasterApiErrorEnvelopeV1>()
            ?? throw new InvalidOperationException("Expected a stock master error response.");
}

[CollectionDefinition("Inventory management PostgreSQL HTTP", DisableParallelization = true)]
public sealed class StockMasterPostgresqlDefinition;
