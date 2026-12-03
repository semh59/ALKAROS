using ALKAROS.Host.DualScreen;
using System.Net;
using System.Net.Http.Json;
using ALKAROS.Catalog.Pricing;
using ALKAROS.Catalog.ProductCatalog;
using ALKAROS.Host.Experience.Catalog;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace ALKAROS.Host.Experience.Catalog.Tests;

public sealed class CatalogManagementHttpTests : IClassFixture<CatalogApiTestDatabase>, IAsyncLifetime
{
    private readonly CatalogApiTestDatabase _database;
    private WebApplication? _application;
    private Uri? _baseAddress;

    public CatalogManagementHttpTests(CatalogApiTestDatabase database)
    {
        _database = database;
    }

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [] });
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddSingleton(_database.DataSource);
        // AddCatalogManagement() now registers its own filter dependencies
        // (IRoleRepository/IDenialEventSink/IAuthorizationService) — found
        // missing by an independent audit (2026-09-05); this test used to
        // paper over the gap by registering them here by hand.
        builder.Services.AddCatalogManagement();

        _application = builder.Build();
        _application.MapCatalogManagement();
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
    }

    [Fact]
    public async Task MissingAndUnpermissionedSessionsReturnStableErrorsWithoutMutation()
    {
        var code = "AUTH-" + Guid.NewGuid().ToString("N")[..8];
        var request = new CreateCategoryV1(Guid.NewGuid(), code, "Protected category");

        using var anonymous = CreateClient(null);
        using var unauthorized = await anonymous.PostAsJsonAsync("/api/v1/management/catalog/categories", request);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorized.StatusCode);
        Assert.Equal("UNAUTHORIZED", (await ReadErrorAsync(unauthorized)).Error.Code);

        using var denied = CreateClient(CatalogApiTestDatabase.DeniedToken);
        using var forbidden = await denied.PostAsJsonAsync("/api/v1/management/catalog/categories", request);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        var forbiddenError = (await ReadErrorAsync(forbidden)).Error;
        Assert.Equal("FORBIDDEN", forbiddenError.Code);
        Assert.Equal("Katalog yönetimi izni gerekiyor.", forbiddenError.Message); // V1-RMD-426: no English on screen

        Assert.Equal(
            0L,
            await ScalarAsync<long>("SELECT count(*) FROM catalog.categories WHERE code = @value;", code));
        Assert.Equal(
            1L,
            await ScalarAsync<long>(
                "SELECT count(*) FROM identity.denial_events WHERE user_id = @value;",
                CatalogApiTestDatabase.DeniedUserId));
    }

    [Fact]
    public async Task ManagerCanCreateAndReadEveryCatalogResourceOverHttp()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var categoryId = Guid.NewGuid();
        var taxProfileId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var modifierGroupId = Guid.NewGuid();
        var modifierId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();
        var priceId = Guid.NewGuid();
        var effectiveFrom = DateTimeOffset.UtcNow.AddMinutes(-10);

        await AssertCreatedAsync(client, "/api/v1/management/catalog/categories",
            new CreateCategoryV1(categoryId, $"CAT-{suffix}", "Meals"));
        await AssertCreatedAsync(client, "/api/v1/management/catalog/tax-profiles",
            new CreateTaxProfileV1(taxProfileId, $"TAX-{suffix}", "Food VAT", 10));
        await AssertCreatedAsync(client, "/api/v1/management/catalog/products",
            new CreateProductV1(
                productId,
                $"SKU-{suffix}",
                "Soup",
                ProductType.MenuItem,
                StockMode.Untracked,
                categoryId,
                taxProfileId));
        await AssertCreatedAsync(client, "/api/v1/management/catalog/modifier-groups",
            new CreateModifierGroupV1(
                modifierGroupId,
                $"GRP-{suffix}",
                "Extras",
                SelectionType.SelectMany,
                0,
                2));
        await AssertCreatedAsync(client, "/api/v1/management/catalog/modifiers",
            new CreateModifierV1(
                modifierId,
                modifierGroupId,
                $"MOD-{suffix}",
                "Croutons",
                5,
                productId));
        await AssertCreatedAsync(client, "/api/v1/management/catalog/product-modifier-assignments",
            new CreateProductModifierAssignmentV1(assignmentId, productId, modifierGroupId));
        await AssertCreatedAsync(client, "/api/v1/management/catalog/prices",
            new CreateProductPriceV1(priceId, productId, PriceType.SalePrice, 125, effectiveFrom));

        Assert.Contains(categoryId, await ReadIdsAsync<CategoryV1>(client, "categories", value => value.Id));
        Assert.Contains(taxProfileId, await ReadIdsAsync<TaxProfileV1>(client, "tax-profiles", value => value.Id));
        Assert.Contains(productId, await ReadIdsAsync<ProductV1>(client, "products", value => value.Id));
        Assert.Contains(modifierGroupId, await ReadIdsAsync<ModifierGroupV1>(client, "modifier-groups", value => value.Id));
        Assert.Contains(modifierId, await ReadIdsAsync<ModifierV1>(client, "modifiers", value => value.Id));
        Assert.Contains(
            assignmentId,
            await ReadIdsAsync<ProductModifierAssignmentV1>(
                client,
                "product-modifier-assignments",
                value => value.Id));
        Assert.Contains(priceId, await ReadIdsAsync<ProductPriceV1>(client, "prices", value => value.Id));

        var at = Uri.EscapeDataString(DateTimeOffset.UtcNow.ToString("O"));
        using var effectiveResponse = await client.GetAsync(
            $"/api/v1/management/catalog/effective-price?productId={productId:D}&priceType=1&currencyCode=TRY&at={at}");
        effectiveResponse.EnsureSuccessStatusCode();
        var effective = await effectiveResponse.Content.ReadFromJsonAsync<ProductPriceV1>();
        Assert.NotNull(effective);
        Assert.Equal(priceId, effective.Id);
    }

    [Fact]
    public async Task CursorIsDeterministicResourceBoundAndPageSizeIsBounded()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        foreach (var ending in new[] { "A", "B", "C" })
        {
            await AssertCreatedAsync(
                client,
                "/api/v1/management/catalog/categories",
                new CreateCategoryV1(Guid.NewGuid(), $"000-{suffix}-{ending}", ending));
        }

        var first = await client.GetFromJsonAsync<CatalogPageV1<CategoryV1>>(
            "/api/v1/management/catalog/categories?limit=2");
        Assert.NotNull(first);
        Assert.Equal(new[] { $"000-{suffix}-A", $"000-{suffix}-B" }, first.Items.Select(item => item.Code));
        Assert.NotNull(first.NextCursor);

        var second = await client.GetFromJsonAsync<CatalogPageV1<CategoryV1>>(
            $"/api/v1/management/catalog/categories?limit=2&cursor={Uri.EscapeDataString(first.NextCursor)}");
        Assert.NotNull(second);
        Assert.Equal($"000-{suffix}-C", second.Items[0].Code);

        using var invalidLimit = await client.GetAsync("/api/v1/management/catalog/categories?limit=101");
        Assert.Equal(HttpStatusCode.BadRequest, invalidLimit.StatusCode);
        Assert.Equal("VALIDATION_FAILED", (await ReadErrorAsync(invalidLimit)).Error.Code);

        using var wrongResource = await client.GetAsync(
            $"/api/v1/management/catalog/products?limit=2&cursor={Uri.EscapeDataString(first.NextCursor)}");
        Assert.Equal(HttpStatusCode.BadRequest, wrongResource.StatusCode);
        Assert.Equal("VALIDATION_FAILED", (await ReadErrorAsync(wrongResource)).Error.Code);
    }

    [Fact]
    public async Task DuplicateNegativeAndOverlappingMutationsAreAtomicAndCorrectable()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var productId = Guid.NewGuid();
        var sku = $"ATOMIC-{suffix}";
        await AssertCreatedAsync(
            client,
            "/api/v1/management/catalog/products",
            new CreateProductV1(productId, sku, "Atomic", ProductType.MenuItem, StockMode.Untracked, TaxProfileId: CatalogApiTestDatabase.TaxProfileId));

        using var duplicate = await client.PostAsJsonAsync(
            "/api/v1/management/catalog/products",
            new CreateProductV1(Guid.NewGuid(), sku, "Duplicate", ProductType.MenuItem, StockMode.Untracked, TaxProfileId: CatalogApiTestDatabase.TaxProfileId));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("DUPLICATE_SKU", (await ReadErrorAsync(duplicate)).Error.Code);
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM catalog.products WHERE sku = @value;", sku));

        var failedPriceId = Guid.NewGuid();
        using var negative = await client.PostAsJsonAsync(
            "/api/v1/management/catalog/prices",
            new CreateProductPriceV1(
                failedPriceId,
                productId,
                PriceType.SalePrice,
                -1,
                DateTimeOffset.UtcNow));
        Assert.Equal(HttpStatusCode.BadRequest, negative.StatusCode);
        Assert.Equal("VALIDATION_FAILED", (await ReadErrorAsync(negative)).Error.Code);
        Assert.Equal(
            0L,
            await ScalarAsync<long>(
                "SELECT count(*) FROM catalog.product_prices WHERE product_price_id = @value;",
                failedPriceId));

        var start = DateTimeOffset.UtcNow.AddHours(-1);
        await AssertCreatedAsync(
            client,
            "/api/v1/management/catalog/prices",
            new CreateProductPriceV1(Guid.NewGuid(), productId, PriceType.SalePrice, 100, start, "TRY", start.AddHours(2)));

        var correctedPriceId = Guid.NewGuid();
        using var overlap = await client.PostAsJsonAsync(
            "/api/v1/management/catalog/prices",
            new CreateProductPriceV1(
                correctedPriceId,
                productId,
                PriceType.SalePrice,
                110,
                start.AddMinutes(-30),
                "TRY",
                start.AddHours(1)));
        Assert.Equal(HttpStatusCode.Conflict, overlap.StatusCode);
        Assert.Equal("OVERLAPPING_EFFECTIVE_PRICE", (await ReadErrorAsync(overlap)).Error.Code);
        Assert.Equal(
            0L,
            await ScalarAsync<long>(
                "SELECT count(*) FROM catalog.product_prices WHERE product_price_id = @value;",
                correctedPriceId));

        await AssertCreatedAsync(
            client,
            "/api/v1/management/catalog/prices",
            new CreateProductPriceV1(
                correctedPriceId,
                productId,
                PriceType.SalePrice,
                110,
                start.AddHours(2),
                "TRY",
                start.AddHours(3)));
    }

    [Fact]
    public async Task ConcurrentDuplicateSkuRequestsHaveOneWinnerAndNoPartialRow()
    {
        using var firstClient = CreateClient(CatalogApiTestDatabase.ManagerToken);
        using var secondClient = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var sku = "RACE-" + Guid.NewGuid().ToString("N")[..8];
        var firstRequest = new CreateProductV1(
            Guid.NewGuid(), sku, "First", ProductType.MenuItem, StockMode.Untracked, TaxProfileId: CatalogApiTestDatabase.TaxProfileId);
        var secondRequest = firstRequest with { Id = Guid.NewGuid(), Name = "Second" };

        var responses = await Task.WhenAll(
            firstClient.PostAsJsonAsync("/api/v1/management/catalog/products", firstRequest),
            secondClient.PostAsJsonAsync("/api/v1/management/catalog/products", secondRequest));
        try
        {
            Assert.Equal(1, responses.Count(response => response.StatusCode == HttpStatusCode.Created));
            var conflict = Assert.Single(
                responses,
                response => response.StatusCode == HttpStatusCode.Conflict);
            Assert.Equal("DUPLICATE_SKU", (await ReadErrorAsync(conflict)).Error.Code);
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }

        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM catalog.products WHERE sku = @value;", sku));
    }

    [Fact]
    public async Task SettingAvailabilityChangesRowVersionAndReturnsTheProduct()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = Guid.NewGuid();
        var sku = "AVAIL-" + Guid.NewGuid().ToString("N")[..8];
        await AssertCreatedAsync(client, "/api/v1/management/catalog/products",
            new CreateProductV1(productId, sku, "Suspendable", ProductType.MenuItem, StockMode.Untracked, TaxProfileId: CatalogApiTestDatabase.TaxProfileId));

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/management/catalog/products/{productId:D}/availability",
            new SetProductAvailabilityV1(false));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.Content.ReadFromJsonAsync<ProductV1>();
        Assert.NotNull(updated);
        Assert.False(updated.IsAvailable);
        // Regression coverage for an independent audit finding (2026-09-05,
        // B6): catalog.products had no row_version at all. The genuine
        // concurrency race (a second writer racing between this endpoint's
        // internal read and write) is exercised at the repository level in
        // PostgresRepositoryTests — an HTTP-level Task.WhenAll race is not
        // reliable here since both requests would need to land their reads
        // before either write, which two independent HttpClient calls
        // cannot guarantee.
        Assert.Equal(
            2L,
            await ScalarAsync<long>("SELECT row_version FROM catalog.products WHERE product_id = @value;", productId));
    }

    [Fact]
    public async Task SettingPrepTimeStoresItAndClearingItSetsNullAgain()
    {
        // V1-WTR-017: same single-field-update shape and evidence pattern as
        // SettingAvailabilityChangesRowVersionAndReturnsTheProduct above.
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = Guid.NewGuid();
        var sku = "PREP-" + Guid.NewGuid().ToString("N")[..8];
        await AssertCreatedAsync(client, "/api/v1/management/catalog/products",
            new CreateProductV1(productId, sku, "Kavurma", ProductType.MenuItem, StockMode.Untracked, TaxProfileId: CatalogApiTestDatabase.TaxProfileId));

        using var setResponse = await client.PostAsJsonAsync(
            $"/api/v1/management/catalog/products/{productId:D}/prep-time",
            new SetProductPrepTimeV1(25));
        Assert.Equal(HttpStatusCode.OK, setResponse.StatusCode);
        var afterSet = await setResponse.Content.ReadFromJsonAsync<ProductV1>();
        Assert.Equal(25, afterSet?.PrepTimeMinutes);
        Assert.Equal(
            25,
            await ScalarAsync<int>("SELECT prep_time_minutes FROM catalog.products WHERE product_id = @value;", productId));

        using var clearResponse = await client.PostAsJsonAsync(
            $"/api/v1/management/catalog/products/{productId:D}/prep-time",
            new SetProductPrepTimeV1(null));
        Assert.Equal(HttpStatusCode.OK, clearResponse.StatusCode);
        var afterClear = await clearResponse.Content.ReadFromJsonAsync<ProductV1>();
        Assert.Null(afterClear?.PrepTimeMinutes);
    }

    [Fact]
    public async Task TheHalfPortionFlagIsCreatedOffAndTheDetailsUpdateSwitchesItAndLeavesItAloneWhenOmitted()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = Guid.NewGuid();
        var sku = "HALF-" + Guid.NewGuid().ToString("N")[..8];
        using var created = await client.PostAsJsonAsync("/api/v1/management/catalog/products",
            new CreateProductV1(productId, sku, "Pilav", ProductType.MenuItem, StockMode.Untracked, TaxProfileId: CatalogApiTestDatabase.TaxProfileId));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.False((await created.Content.ReadFromJsonAsync<ProductV1>())!.AllowsHalfPortion);

        using var on = await client.PostAsJsonAsync(
            $"/api/v1/management/catalog/products/{productId:D}/details",
            new UpdateProductDetailsV1(sku, "Pilav", null, CatalogApiTestDatabase.TaxProfileId, AllowsHalfPortion: true));
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.True((await on.Content.ReadFromJsonAsync<ProductV1>())!.AllowsHalfPortion);

        using var renamed = await client.PostAsJsonAsync(
            $"/api/v1/management/catalog/products/{productId:D}/details",
            new UpdateProductDetailsV1(sku, "Pilav büyük", null, CatalogApiTestDatabase.TaxProfileId));
        Assert.True((await renamed.Content.ReadFromJsonAsync<ProductV1>())!.AllowsHalfPortion);

        using var off = await client.PostAsJsonAsync(
            $"/api/v1/management/catalog/products/{productId:D}/details",
            new UpdateProductDetailsV1(sku, "Pilav büyük", null, CatalogApiTestDatabase.TaxProfileId, AllowsHalfPortion: false));
        Assert.False((await off.Content.ReadFromJsonAsync<ProductV1>())!.AllowsHalfPortion);
        Assert.False(await ScalarAsync<bool>("SELECT allows_half_portion FROM catalog.products WHERE product_id = @value;", productId));
    }

    [Fact]
    public async Task AProductCreatedAllowingHalfPortionsStoresAndListsTheFlag()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = Guid.NewGuid();
        using var created = await client.PostAsJsonAsync("/api/v1/management/catalog/products",
            new CreateProductV1(productId, "HALFC-" + Guid.NewGuid().ToString("N")[..8], "Pilav", ProductType.MenuItem, StockMode.Untracked,
                TaxProfileId: CatalogApiTestDatabase.TaxProfileId, AllowsHalfPortion: true));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.True((await created.Content.ReadFromJsonAsync<ProductV1>())!.AllowsHalfPortion);

        var page = await client.GetFromJsonAsync<CatalogPageV1<ProductV1>>("/api/v1/management/catalog/products?limit=100");

        Assert.True(await ScalarAsync<bool>("SELECT allows_half_portion FROM catalog.products WHERE product_id = @value;", productId));
        Assert.True(page!.Items.Single(p => p.Id == productId).AllowsHalfPortion);
    }

    [Fact]
    public async Task TheAgeRestrictionFlagIsCreatedOffSwitchedByTheDetailsUpdateAndLeftAloneWhenOmitted()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = Guid.NewGuid();
        var sku = "AGE-" + Guid.NewGuid().ToString("N")[..8];
        using var created = await client.PostAsJsonAsync("/api/v1/management/catalog/products",
            new CreateProductV1(productId, sku, "Rakı", ProductType.MenuItem, StockMode.Untracked, TaxProfileId: CatalogApiTestDatabase.TaxProfileId));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.False((await created.Content.ReadFromJsonAsync<ProductV1>())!.IsAgeRestricted);

        using var on = await client.PostAsJsonAsync(
            $"/api/v1/management/catalog/products/{productId:D}/details",
            new UpdateProductDetailsV1(sku, "Rakı", null, CatalogApiTestDatabase.TaxProfileId, IsAgeRestricted: true));
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.True((await on.Content.ReadFromJsonAsync<ProductV1>())!.IsAgeRestricted);

        using var renamed = await client.PostAsJsonAsync(
            $"/api/v1/management/catalog/products/{productId:D}/details",
            new UpdateProductDetailsV1(sku, "Rakı büyük", null, CatalogApiTestDatabase.TaxProfileId));
        Assert.True((await renamed.Content.ReadFromJsonAsync<ProductV1>())!.IsAgeRestricted);
        Assert.True(await ScalarAsync<bool>("SELECT is_age_restricted FROM catalog.products WHERE product_id = @value;", productId));

        using var off = await client.PostAsJsonAsync(
            $"/api/v1/management/catalog/products/{productId:D}/details",
            new UpdateProductDetailsV1(sku, "Rakı büyük", null, CatalogApiTestDatabase.TaxProfileId, IsAgeRestricted: false));
        Assert.False((await off.Content.ReadFromJsonAsync<ProductV1>())!.IsAgeRestricted);
        Assert.False(await ScalarAsync<bool>("SELECT is_age_restricted FROM catalog.products WHERE product_id = @value;", productId));
    }

    [Fact]
    public async Task TheProductListReturnsTheAgeRestrictionFlag()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = Guid.NewGuid();
        var sku = "AGEL-" + Guid.NewGuid().ToString("N")[..8];
        using var created = await client.PostAsJsonAsync("/api/v1/management/catalog/products",
            new CreateProductV1(productId, sku, "Rakı", ProductType.MenuItem, StockMode.Untracked, TaxProfileId: CatalogApiTestDatabase.TaxProfileId));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var flagged = await client.PostAsJsonAsync(
            $"/api/v1/management/catalog/products/{productId:D}/details",
            new UpdateProductDetailsV1(sku, "Rakı", null, CatalogApiTestDatabase.TaxProfileId, IsAgeRestricted: true));
        Assert.Equal(HttpStatusCode.OK, flagged.StatusCode);

        var page = await client.GetFromJsonAsync<CatalogPageV1<ProductV1>>("/api/v1/management/catalog/products?limit=100");

        Assert.True(page!.Items.Single(p => p.Id == productId).IsAgeRestricted);
    }

    [Fact]
    public async Task AnOutOfRangePrepTimeIsRejected()
    {
        // Product.WithPrepTimeMinutes throws ArgumentOutOfRangeException,
        // which CatalogManagerEndpointFilter's ArgumentException catch maps
        // to 400 VALIDATION_FAILED (CatalogManagementEndpoints.MapError) -
        // the database CHECK constraint is defense in depth, never reached
        // through this endpoint.
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = Guid.NewGuid();
        var sku = "PREPX-" + Guid.NewGuid().ToString("N")[..8];
        await AssertCreatedAsync(client, "/api/v1/management/catalog/products",
            new CreateProductV1(productId, sku, "Aşırı yavaş", ProductType.MenuItem, StockMode.Untracked, TaxProfileId: CatalogApiTestDatabase.TaxProfileId));

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/management/catalog/products/{productId:D}/prep-time",
            new SetProductPrepTimeV1(181));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("VALIDATION_FAILED", (await ReadErrorAsync(response)).Error.Code);
    }

    [Fact]
    public async Task CreatingAScheduledFuturePriceClearsAnAlreadyExpiredCurrentPrice()
    {
        // Found by an independent audit (2026-09-07): CreatePriceAsync only
        // ever set current_price when the JUST-INSERTED row itself was
        // already effective at that instant — inserting a future price left
        // whatever stale value was already cached untouched, even when that
        // cached value belonged to a price that had since expired with no
        // compensating write. Regression: an expired price is cached as
        // current_price (simulating a product nobody has touched since its
        // price window closed); inserting a scheduled future price for the
        // same product must now clear it to null, not leave the expired
        // amount silently charging.
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = Guid.NewGuid();
        var sku = "STALE-" + Guid.NewGuid().ToString("N")[..8];
        await AssertCreatedAsync(client, "/api/v1/management/catalog/products",
            new CreateProductV1(productId, sku, "Stale price product", ProductType.MenuItem, StockMode.Untracked, TaxProfileId: CatalogApiTestDatabase.TaxProfileId));

        var expiredFrom = DateTimeOffset.UtcNow.AddHours(-2);
        var expiredTo = DateTimeOffset.UtcNow.AddHours(-1);
        await _database.ExecuteAsync(
            """
            INSERT INTO catalog.product_prices (product_price_id, product_id, price_type, price, currency_code, effective_from, effective_to)
            VALUES (@id, @product_id, 1, 100, 'TRY', @from, @to);
            """,
            ("id", Guid.NewGuid()), ("product_id", productId), ("from", expiredFrom), ("to", expiredTo));
        // Simulates the real bug's end state directly: this expired price's
        // amount is still cached, exactly as if nobody had called POST
        // /prices since it lapsed.
        await _database.ExecuteAsync(
            "UPDATE catalog.products SET current_price = 100 WHERE product_id = @product_id;",
            ("product_id", productId));

        await AssertCreatedAsync(client, "/api/v1/management/catalog/prices",
            new CreateProductPriceV1(
                Guid.NewGuid(), productId, PriceType.SalePrice, 150, DateTimeOffset.UtcNow.AddHours(1)));

        Assert.Null(await CurrentPriceAsync(productId));
    }

    [Fact]
    public async Task RecomputeAllAsyncActivatesScheduledPricesAndClearsExpiredOnesWithNoAccompanyingWrite()
    {
        // Regression coverage for the half CreatePriceAsync's own write-time
        // fix cannot reach: a scheduled/expiry boundary crossed with NOTHING
        // ever written again for that product. CatalogPriceRecomputeHostedService's
        // periodic sweep is the only thing that revisits current_price on
        // its own; this calls its static recompute pass directly rather than
        // waiting on the real interval.
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var suffix = Guid.NewGuid().ToString("N")[..8];

        var activatingProductId = Guid.NewGuid();
        await AssertCreatedAsync(client, "/api/v1/management/catalog/products",
            new CreateProductV1(activatingProductId, $"ACT-{suffix}", "Now-active product", ProductType.MenuItem, StockMode.Untracked, TaxProfileId: CatalogApiTestDatabase.TaxProfileId));
        // A price whose window already started, inserted directly (bypassing
        // the HTTP endpoint's own instant recompute) to simulate a price that
        // was scheduled well ahead of time and simply crossed into effect
        // with no one calling POST /prices at that moment.
        await _database.ExecuteAsync(
            """
            INSERT INTO catalog.product_prices (product_price_id, product_id, price_type, price, currency_code, effective_from, effective_to)
            VALUES (@id, @product_id, 1, 250, 'TRY', @from, NULL);
            """,
            ("id", Guid.NewGuid()), ("product_id", activatingProductId), ("from", DateTimeOffset.UtcNow.AddHours(-1)));
        Assert.Null(await CurrentPriceAsync(activatingProductId));

        var expiringProductId = Guid.NewGuid();
        await AssertCreatedAsync(client, "/api/v1/management/catalog/products",
            new CreateProductV1(expiringProductId, $"EXP-{suffix}", "Newly-expired product", ProductType.MenuItem, StockMode.Untracked, TaxProfileId: CatalogApiTestDatabase.TaxProfileId));
        await _database.ExecuteAsync(
            """
            INSERT INTO catalog.product_prices (product_price_id, product_id, price_type, price, currency_code, effective_from, effective_to)
            VALUES (@id, @product_id, 1, 75, 'TRY', @from, @to);
            """,
            ("id", Guid.NewGuid()), ("product_id", expiringProductId),
            ("from", DateTimeOffset.UtcNow.AddHours(-2)), ("to", DateTimeOffset.UtcNow.AddMinutes(-1)));
        await _database.ExecuteAsync(
            "UPDATE catalog.products SET current_price = 75 WHERE product_id = @product_id;",
            ("product_id", expiringProductId));

        await CatalogPriceRecomputeHostedService.RecomputeAllAsync(_database.DataSource, CancellationToken.None);

        Assert.Equal(250m, await CurrentPriceAsync(activatingProductId));
        Assert.Null(await CurrentPriceAsync(expiringProductId));
    }

    [Fact]
    public async Task RecomputeAllAsyncNeverClearsASeedPriceForAProductWithNoPricingHistoryRow()
    {
        // Caught by a real regression while verifying this same wave: the
        // first version of RecomputeAllAsync's "expire" pass nulled out
        // EVERY product with no currently-effective product_prices row —
        // including a product that has NEVER had one at all, whose
        // current_price is a plain seed value set directly on the product
        // record (CreateProductV1.CurrentPrice, deep-catalog's own H-3
        // finding: creating a product this way never creates a
        // product_prices row). That is a legitimate, currently-supported
        // way to price a product; the sweep must only clear current_price
        // for a product that has actually entered the dated pricing system.
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = Guid.NewGuid();
        await AssertCreatedAsync(client, "/api/v1/management/catalog/products",
            new CreateProductV1(
                productId, "SEED-" + Guid.NewGuid().ToString("N")[..8], "Seed-priced product",
                ProductType.MenuItem, StockMode.Untracked, CurrentPrice: 42m, TaxProfileId: CatalogApiTestDatabase.TaxProfileId));
        Assert.Equal(42m, await CurrentPriceAsync(productId));

        await CatalogPriceRecomputeHostedService.RecomputeAllAsync(_database.DataSource, CancellationToken.None);

        Assert.Equal(42m, await CurrentPriceAsync(productId));
    }

    [Fact]
    public async Task NewPriceEndsTheRunningOneAtItsStartSoAPriceChangeIsAccepted()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = await CreateTaxedProductAsync(client);
        var now = DateTimeOffset.UtcNow;
        var firstId = Guid.NewGuid();
        await AssertCreatedAsync(client, "/api/v1/management/catalog/prices",
            new CreateProductPriceV1(firstId, productId, PriceType.SalePrice, 100, now.AddDays(-2)));
        Assert.Equal(100m, await CurrentPriceAsync(productId));

        var tomorrow = now.AddDays(1);
        await AssertCreatedAsync(client, "/api/v1/management/catalog/prices",
            new CreateProductPriceV1(Guid.NewGuid(), productId, PriceType.SalePrice, 120, tomorrow));

        Assert.Equal(100m, await CurrentPriceAsync(productId));
        var end = await PriceEndAsync(firstId);
        Assert.NotNull(end);
        Assert.Equal(tomorrow.UtcDateTime, end!.Value.UtcDateTime, TimeSpan.FromMilliseconds(1));

        var nowRaise = Guid.NewGuid();
        await AssertCreatedAsync(client, "/api/v1/management/catalog/prices",
            new CreateProductPriceV1(nowRaise, productId, PriceType.SalePrice, 110, now.AddMinutes(-1), "TRY", tomorrow));
        Assert.Equal(110m, await CurrentPriceAsync(productId));
    }

    [Fact]
    public async Task OverlappingNewPriceStillConflictsWhenALaterPriceAlreadyExists()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = await CreateTaxedProductAsync(client);
        var now = DateTimeOffset.UtcNow;
        await AssertCreatedAsync(client, "/api/v1/management/catalog/prices",
            new CreateProductPriceV1(Guid.NewGuid(), productId, PriceType.SalePrice, 100, now.AddDays(-2)));
        await AssertCreatedAsync(client, "/api/v1/management/catalog/prices",
            new CreateProductPriceV1(Guid.NewGuid(), productId, PriceType.SalePrice, 130, now.AddDays(2)));

        using var response = await client.PostAsJsonAsync("/api/v1/management/catalog/prices",
            new CreateProductPriceV1(Guid.NewGuid(), productId, PriceType.SalePrice, 120, now.AddDays(1), "TRY", now.AddDays(3)));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task FirstFuturePriceKeepsTheSeedPriceUntilItStartsAndSweepDoesNotClearIt()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = Guid.NewGuid();
        await AssertCreatedAsync(client, "/api/v1/management/catalog/products",
            new CreateProductV1(productId, "FUT-" + Guid.NewGuid().ToString("N")[..8], "Seed then future", ProductType.MenuItem, StockMode.Untracked, CurrentPrice: 42m, TaxProfileId: CatalogApiTestDatabase.TaxProfileId));

        await AssertCreatedAsync(client, "/api/v1/management/catalog/prices",
            new CreateProductPriceV1(Guid.NewGuid(), productId, PriceType.SalePrice, 50, DateTimeOffset.UtcNow.AddDays(1)));
        Assert.Equal(42m, await CurrentPriceAsync(productId));

        await CatalogPriceRecomputeHostedService.RecomputeAllAsync(_database.DataSource, CancellationToken.None);
        Assert.Equal(42m, await CurrentPriceAsync(productId));
    }

    [Fact]
    public async Task SweepIgnoresAPriceInAnotherCurrencyWhenDecidingToClearTheSeedPrice()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = Guid.NewGuid();
        await AssertCreatedAsync(client, "/api/v1/management/catalog/products",
            new CreateProductV1(productId, "USD-" + Guid.NewGuid().ToString("N")[..8], "Seed with foreign row", ProductType.MenuItem, StockMode.Untracked, CurrentPrice: 42m, TaxProfileId: CatalogApiTestDatabase.TaxProfileId));
        await _database.ExecuteAsync(
            """
            INSERT INTO catalog.product_prices (product_price_id, product_id, price_type, price, currency_code, effective_from, effective_to)
            VALUES (@id, @product_id, 1, 2, 'USD', @from, NULL);
            """,
            ("id", Guid.NewGuid()), ("product_id", productId), ("from", DateTimeOffset.UtcNow.AddHours(-1)));

        await CatalogPriceRecomputeHostedService.RecomputeAllAsync(_database.DataSource, CancellationToken.None);

        Assert.Equal(42m, await CurrentPriceAsync(productId));
    }

    [Fact]
    public async Task SalePriceInAnotherCurrencyIsRejectedAndNotInserted()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = await CreateTaxedProductAsync(client);
        var priceId = Guid.NewGuid();
        using var response = await client.PostAsJsonAsync("/api/v1/management/catalog/prices",
            new CreateProductPriceV1(priceId, productId, PriceType.SalePrice, 2, DateTimeOffset.UtcNow.AddHours(-1), "USD"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(await PriceEndAsync(priceId));
        Assert.Equal(0L, await PriceCountAsync(priceId));
    }

    [Fact]
    public async Task ProductDetailsCanBeCorrectedWithoutTouchingTheCachedPrice()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = await CreateTaxedProductAsync(client);
        var categoryId = Guid.NewGuid();
        await AssertCreatedAsync(client, "/api/v1/management/catalog/categories",
            new CreateCategoryV1(categoryId, "FIX-" + Guid.NewGuid().ToString("N")[..8], "Düzeltme"));
        await _database.ExecuteAsync(
            "UPDATE catalog.products SET current_price = 99 WHERE product_id = @product_id;",
            ("product_id", productId));
        var sku = "FIXED-" + Guid.NewGuid().ToString("N")[..8];

        using var response = await client.PostAsJsonAsync(
            $"/api/v1/management/catalog/products/{productId:D}/details",
            new UpdateProductDetailsV1(sku, "Doğru ad", categoryId, CatalogApiTestDatabase.TaxProfileId, "Açıklama", 7));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Doğru ad", await ScalarAsync<string>("SELECT name FROM catalog.products WHERE product_id = @value;", productId));
        Assert.Equal(sku, await ScalarAsync<string>("SELECT sku FROM catalog.products WHERE product_id = @value;", productId));
        Assert.Equal(categoryId, await ScalarAsync<Guid>("SELECT category_id FROM catalog.products WHERE product_id = @value;", productId));
        Assert.Equal(7, await ScalarAsync<int>("SELECT display_order FROM catalog.products WHERE product_id = @value;", productId));
        Assert.Equal(99m, await CurrentPriceAsync(productId));
    }

    [Fact]
    public async Task ProductDetailsRejectAMissingUnknownOrInactiveTaxProfileAndKeepTheRow()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = await CreateTaxedProductAsync(client);
        var inactiveId = Guid.NewGuid();
        await AssertCreatedAsync(client, "/api/v1/management/catalog/tax-profiles",
            new CreateTaxProfileV1(inactiveId, "OFF-" + Guid.NewGuid().ToString("N")[..8], "Pasif KDV", 10, Active: false));
        foreach (var taxProfileId in new Guid?[] { null, Guid.NewGuid(), inactiveId })
        {
            using var response = await client.PostAsJsonAsync(
                $"/api/v1/management/catalog/products/{productId:D}/details",
                new UpdateProductDetailsV1("CHANGED-" + Guid.NewGuid().ToString("N")[..8], "Değişti", null, taxProfileId));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("Priced", await ScalarAsync<string>("SELECT name FROM catalog.products WHERE product_id = @value;", productId));
        }
    }

    [Fact]
    public async Task ProductDetailsReportDuplicateSkuAndUnknownProduct()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var first = await CreateTaxedProductAsync(client);
        var second = await CreateTaxedProductAsync(client);
        var firstSku = await ScalarAsync<string>("SELECT sku FROM catalog.products WHERE product_id = @value;", first);

        using var duplicate = await client.PostAsJsonAsync(
            $"/api/v1/management/catalog/products/{second:D}/details",
            new UpdateProductDetailsV1(firstSku, "Aynı SKU", null, CatalogApiTestDatabase.TaxProfileId));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal("DUPLICATE_SKU", (await ReadErrorAsync(duplicate)).Error.Code);

        using var missing = await client.PostAsJsonAsync(
            $"/api/v1/management/catalog/products/{Guid.NewGuid():D}/details",
            new UpdateProductDetailsV1("NOPE-1", "Yok", null, CatalogApiTestDatabase.TaxProfileId));
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task EverySuccessfulCatalogWriteLeavesAnAuditEventWithTheActor()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = await CreateTaxedProductAsync(client);
        await AssertCreatedAsync(client, "/api/v1/management/catalog/prices",
            new CreateProductPriceV1(Guid.NewGuid(), productId, PriceType.SalePrice, 80, DateTimeOffset.UtcNow.AddHours(-1)));
        using var response = await client.PostAsJsonAsync(
            $"/api/v1/management/catalog/products/{productId:D}/availability", new SetProductAvailabilityV1(false));
        response.EnsureSuccessStatusCode();

        var events = await AuditEventsAsync(productId);
        Assert.Contains("catalog.products.create", events);
        Assert.Contains("catalog.products.availability", events);
        Assert.Equal("catalog.products", await ScalarAsync<string>(
            "SELECT aggregate_type FROM audit.audit_events WHERE aggregate_id = @value AND event_name = 'catalog.products.create';", productId));
        Assert.Equal(CatalogApiTestDatabase.ManagerUserId, await ScalarAsync<Guid>(
            "SELECT actor_id FROM audit.audit_events WHERE aggregate_id = @value AND event_name = 'catalog.products.create';", productId));
        Assert.Contains("\"Sku\"", await ScalarAsync<string>(
            "SELECT after_state_json::text FROM audit.audit_events WHERE aggregate_id = @value AND event_name = 'catalog.products.create';", productId), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RejectedAndReadOnlyCatalogRequestsLeaveNoAuditEvent()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = Guid.NewGuid();
        using var rejected = await client.PostAsJsonAsync("/api/v1/management/catalog/products",
            new CreateProductV1(productId, "AUD-" + Guid.NewGuid().ToString("N")[..8], "No tax", ProductType.MenuItem, StockMode.Untracked));
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var read = await client.GetAsync("/api/v1/management/catalog/products?limit=1");
        read.EnsureSuccessStatusCode();

        Assert.Empty(await AuditEventsAsync(productId));
        var unknown = Guid.NewGuid();
        using var notFound = await client.PostAsJsonAsync($"/api/v1/management/catalog/products/{unknown:D}/availability", new SetProductAvailabilityV1(false));
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        Assert.Empty(await AuditEventsAsync(unknown));
    }

    [Fact]
    public async Task ProductWithoutAnExistingActiveTaxProfileIsRejectedAndNotInserted()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var inactiveId = Guid.NewGuid();
        await AssertCreatedAsync(client, "/api/v1/management/catalog/tax-profiles",
            new CreateTaxProfileV1(inactiveId, "OFF-" + Guid.NewGuid().ToString("N")[..8], "Pasif KDV", 10, Active: false));
        var taxProfiles = new Guid?[] { null, Guid.NewGuid(), inactiveId };
        foreach (var taxProfileId in taxProfiles)
        {
            var productId = Guid.NewGuid();
            using var response = await client.PostAsJsonAsync(
                "/api/v1/management/catalog/products",
                new CreateProductV1(
                    productId, "TAX-" + Guid.NewGuid().ToString("N")[..8], "No tax",
                    ProductType.MenuItem, StockMode.Untracked, TaxProfileId: taxProfileId));
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("VALIDATION_FAILED", (await ReadErrorAsync(response)).Error.Code);
            Assert.Equal(0L, await ProductCountAsync(productId));
        }
    }

    [Fact]
    public async Task MissingForeignKeyIsStableValidationAndDoesNotInsertProduct()
    {
        using var client = CreateClient(CatalogApiTestDatabase.ManagerToken);
        var productId = Guid.NewGuid();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/management/catalog/products",
            new CreateProductV1(
                productId,
                "FK-" + Guid.NewGuid().ToString("N")[..8],
                "Invalid reference",
                ProductType.MenuItem,
                StockMode.Untracked,
                Guid.NewGuid(),
                CatalogApiTestDatabase.TaxProfileId));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("REFERENCE_NOT_FOUND", (await ReadErrorAsync(response)).Error.Code);
        Assert.Equal(
            0L,
            await ScalarAsync<long>("SELECT count(*) FROM catalog.products WHERE product_id = @value;", productId));
    }

    private HttpClient CreateClient(string? token)
    {
        var client = new HttpClient { BaseAddress = _baseAddress };
        if (token is not null)
        {
            client.DefaultRequestHeaders.Add(
                "Cookie",
                $"{CatalogManagementEndpoints.ManagerCookieName}={token}");
        }
        return client;
    }

    private static async Task AssertCreatedAsync<T>(HttpClient client, string path, T request)
    {
        using var response = await client.PostAsJsonAsync(path, request);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    private static async Task<IReadOnlyList<Guid>> ReadIdsAsync<T>(
        HttpClient client,
        string resource,
        Func<T, Guid> id)
    {
        var page = await client.GetFromJsonAsync<CatalogPageV1<T>>(
            $"/api/v1/management/catalog/{resource}?limit=100");
        Assert.NotNull(page);
        return page.Items.Select(id).ToArray();
    }

    private static async Task<ApiErrorEnvelope> ReadErrorAsync(HttpResponseMessage response)
        => await response.Content.ReadFromJsonAsync<ApiErrorEnvelope>()
            ?? throw new InvalidOperationException("Expected a catalog error response.");

    private async Task<T> ScalarAsync<T>(string sql, object value)
    {
        await using var command = _database.DataSource.CreateCommand(sql);
        command.Parameters.AddWithValue("value", value);
        return (T)(await command.ExecuteScalarAsync() ?? throw new InvalidOperationException("Scalar result was null."));
    }

    private async Task<decimal?> CurrentPriceAsync(Guid productId)
    {
        await using var command = _database.DataSource.CreateCommand(
            "SELECT current_price FROM catalog.products WHERE product_id = @product_id;");
        command.Parameters.AddWithValue("product_id", productId);
        var result = await command.ExecuteScalarAsync();
        return result is null or DBNull ? null : (decimal)result;
    }

    private async Task<long> ProductCountAsync(Guid productId)
    {
        await using var command = _database.DataSource.CreateCommand(
            "SELECT count(*) FROM catalog.products WHERE product_id = @product_id;");
        command.Parameters.AddWithValue("product_id", productId);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<Guid> CreateTaxedProductAsync(HttpClient client)
    {
        var productId = Guid.NewGuid();
        await AssertCreatedAsync(client, "/api/v1/management/catalog/products",
            new CreateProductV1(productId, "PRC-" + Guid.NewGuid().ToString("N")[..8], "Priced", ProductType.MenuItem, StockMode.Untracked, TaxProfileId: CatalogApiTestDatabase.TaxProfileId));
        return productId;
    }

    private async Task<DateTimeOffset?> PriceEndAsync(Guid priceId)
    {
        await using var command = _database.DataSource.CreateCommand(
            "SELECT effective_to FROM catalog.product_prices WHERE product_price_id = @id;");
        command.Parameters.AddWithValue("id", priceId);
        var result = await command.ExecuteScalarAsync();
        return result is null or DBNull ? null : new DateTimeOffset(DateTime.SpecifyKind((DateTime)result, DateTimeKind.Utc));
    }

    private async Task<long> PriceCountAsync(Guid priceId)
    {
        await using var command = _database.DataSource.CreateCommand(
            "SELECT count(*) FROM catalog.product_prices WHERE product_price_id = @id;");
        command.Parameters.AddWithValue("id", priceId);
        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<List<string>> AuditEventsAsync(Guid aggregateId)
    {
        await using var command = _database.DataSource.CreateCommand(
            "SELECT event_name FROM audit.audit_events WHERE aggregate_id = @id ORDER BY occurred_at;");
        command.Parameters.AddWithValue("id", aggregateId);
        await using var reader = await command.ExecuteReaderAsync();
        var names = new List<string>();
        while (await reader.ReadAsync())
            names.Add(reader.GetString(0));
        return names;
    }
}
