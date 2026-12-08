using ALKAROS.Host.Composition;
using ALKAROS.Host.DualScreen;
using ALKAROS.Host.Experience.Orders;
using ALKAROS.Host.Tests.Fixtures;
using ALKAROS.Identity.DeviceSessions;
using Npgsql;
using Xunit;

namespace ALKAROS.Host.Tests.DualScreen;

[Collection("Host database password environment")]
public sealed class DualScreenStoreTests : IAsyncLifetime
{
    private static readonly System.Text.Json.JsonSerializerOptions WebJson = new(System.Text.Json.JsonSerializerDefaults.Web);

    private readonly TestDatabase _database = new();
    private NpgsqlDataSource? _dataSource;
    private DualScreenStore? _store;
    private Guid _productId;

    public async Task InitializeAsync()
    {
        await _database.InitializeMigratedAsync(FindRepositoryRoot());

        _dataSource = NpgsqlDataSource.Create(CreateConnectionString());
        _store = new DualScreenStore(_dataSource);
        _productId = Guid.NewGuid();
        await SeedProductAsync(_productId);
    }

    public async Task DisposeAsync()
    {
        if (_dataSource is not null)
            await _dataSource.DisposeAsync();
        await _database.DisposeAsync();
    }

    [Fact]
    public async Task SequentialAddsCommit999AndRejectCumulative1000WithoutChangingRevision()
    {
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);

        var accepted = await _store.AddItemAsync(
            terminalId,
            order.OrderId,
            new AddOrderItemRequest(_productId, 999m, order.Revision),
            CancellationToken.None);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _store.AddItemAsync(
            terminalId,
            order.OrderId,
            new AddOrderItemRequest(_productId, 1m, accepted.Revision),
            CancellationToken.None));

        Assert.Equal(999m, await ScalarAsync<decimal>(
            "SELECT sum(quantity) FROM orders.order_items WHERE order_id = @order_id AND product_id = @product_id;",
            ("order_id", order.OrderId),
            ("product_id", _productId)));
        Assert.Equal(accepted.Revision, await ScalarAsync<long>(
            "SELECT row_version FROM orders.orders WHERE order_id = @order_id;",
            ("order_id", order.OrderId)));
    }

    [Fact]
    public async Task APairingIsApprovedThenCompletedWithExpiriesFromTheDatabaseClock()
    {
        var displayId = Guid.NewGuid();
        var terminalId = Guid.NewGuid();
        var created = await _store!.CreatePairingRequestAsync(displayId, CancellationToken.None);
        await _store.ApprovePairingAsync(terminalId, created.Code, CancellationToken.None);

        var (completed, token) = await _store.CompletePairingAsync(created.RequestId, created.Secret, CancellationToken.None);

        Assert.False(string.IsNullOrEmpty(token));
        Assert.Equal(displayId, completed.DisplayId);
        Assert.Equal(terminalId, completed.TerminalId);
        // The pairing code lives two minutes and the display session twelve hours, both counted from the database now().
        Assert.InRange(created.ExpiresAt - DateTimeOffset.UtcNow, TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(2.1));
        Assert.Equal(120, created.ExpiresInSeconds);
        Assert.Contains("\"expiresInSeconds\":120", System.Text.Json.JsonSerializer.Serialize(created, WebJson));
        Assert.InRange(completed.ExpiresAt - DateTimeOffset.UtcNow, TimeSpan.FromHours(11.9), TimeSpan.FromHours(12.1));
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM customer_display.display_sessions WHERE display_id = @id AND expires_at > now();",
            ("id", displayId)));
    }

    [Fact]
    public async Task AnExpiredPairingCannotBeCompleted()
    {
        var created = await _store!.CreatePairingRequestAsync(Guid.NewGuid(), CancellationToken.None);
        await _store.ApprovePairingAsync(Guid.NewGuid(), created.Code, CancellationToken.None);
        await using (var expire = _dataSource!.CreateCommand(
            "UPDATE customer_display.pairing_requests SET created_at = now() - interval '1 hour', expires_at = now() - interval '1 second' WHERE request_id = @id;"))
        {
            expire.Parameters.AddWithValue("id", created.RequestId);
            await expire.ExecuteNonQueryAsync();
        }

        var exception = await Assert.ThrowsAsync<DualScreenPairingException>(() =>
            _store.CompletePairingAsync(created.RequestId, created.Secret, CancellationToken.None));

        Assert.Equal(DualScreenPairingException.Expired, exception.Code);
    }

    [Fact]
    public async Task EveryOrderMutationWorksOnASingleConnectionPool()
    {
        // A mutation holds the order's row lock on its own connection; reading the order through a second pooled
        // connection would wait for a free one that the first still holds.
        await using var tiny = NpgsqlDataSource.Create(
            new NpgsqlConnectionStringBuilder(CreateConnectionString()) { MaxPoolSize = 1, Timeout = 5 }.ConnectionString);
        var store = new DualScreenStore(tiny);
        var terminalId = Guid.NewGuid();
        var order = await store.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);

        var added = await store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, order.Revision), CancellationToken.None);
        var merged = await store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, added.Revision), CancellationToken.None);
        var itemId = await ScalarAsync<Guid>(
            "SELECT order_item_id FROM orders.order_items WHERE order_id = @order_id;", ("order_id", order.OrderId));
        var changed = await store.ChangeItemQuantityAsync(
            terminalId, order.OrderId, itemId, new ChangeOrderItemQuantityRequest(5m, merged.Revision), CancellationToken.None);
        await store.RemoveItemAsync(terminalId, order.OrderId, itemId, changed.Revision, CancellationToken.None);

        Assert.Equal(0L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.order_items WHERE order_id = @order_id;", ("order_id", order.OrderId)));
    }

    [Fact]
    public async Task AddingTheSameProductAgainDoesNotMergeIntoALineWithModifiers()
    {
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);
        var first = await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, order.Revision), CancellationToken.None);
        var groupId = Guid.NewGuid();
        var suffix = groupId.ToString("N")[..12];
        await using (var seed = _dataSource!.CreateCommand(
            """
            INSERT INTO catalog.modifier_groups (modifier_group_id, code, name, selection_type) VALUES (@group_id, @code, 'Ekstra', 1);
            INSERT INTO catalog.modifiers (modifier_id, modifier_group_id, code, name, price_delta) VALUES (@modifier_id, @group_id, @code, 'Peynir', 2.50);
            INSERT INTO orders.order_item_modifiers (order_item_modifier_id, order_item_id, modifier_id, modifier_name_snapshot, price_delta, quantity)
            SELECT gen_random_uuid(), order_item_id, @modifier_id, 'Peynir', 2.50, 1 FROM orders.order_items WHERE order_id = @order_id;
            """))
        {
            seed.Parameters.AddWithValue("group_id", groupId);
            seed.Parameters.AddWithValue("modifier_id", Guid.NewGuid());
            seed.Parameters.AddWithValue("code", "MOD" + suffix);
            seed.Parameters.AddWithValue("order_id", order.OrderId);
            await seed.ExecuteNonQueryAsync();
        }

        await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, first.Revision), CancellationToken.None);

        Assert.Equal(2L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.order_items WHERE order_id = @order_id;", ("order_id", order.OrderId)));
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.order_item_modifiers m JOIN orders.order_items i USING (order_item_id) WHERE i.order_id = @order_id;",
            ("order_id", order.OrderId)));
    }

    [Fact]
    public async Task ALineNoteIsStoredTrimmedAndABlankOneIsNoNote()
    {
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);

        var noted = await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, order.Revision, null, "  soğansız  "), CancellationToken.None);
        await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, noted.Revision, null, "   "), CancellationToken.None);

        Assert.Equal("soğansız", await ScalarAsync<string>(
            "SELECT notes FROM orders.order_items WHERE order_id = @order_id AND notes IS NOT NULL;", ("order_id", order.OrderId)));
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.order_items WHERE order_id = @order_id AND notes IS NULL;", ("order_id", order.OrderId)));
    }

    [Fact]
    public async Task ANoteOfTheLimitIsAcceptedAndOneCharacterMoreIsRefusedWithoutChangingTheOrder()
    {
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);
        var limit = DualScreenStore.MaxSpecialInstructionsLength;

        var accepted = await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, order.Revision, null, new string('a', limit)), CancellationToken.None);
        var tooLong = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, accepted.Revision, null, new string('a', limit + 1)), CancellationToken.None));

        Assert.Equal("specialInstructions", tooLong.ParamName);
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.order_items WHERE order_id = @order_id;", ("order_id", order.OrderId)));
        Assert.Equal(accepted.Revision, await ScalarAsync<long>(
            "SELECT row_version FROM orders.orders WHERE order_id = @order_id;", ("order_id", order.OrderId)));
    }

    [Theory]
    [InlineData("soğansız\naz pişmiş")]
    [InlineData("soğansız\raz pişmiş")]
    [InlineData("soğansız\u2028az pişmiş")]
    [InlineData("soğansız\u2029az pişmiş")]
    [InlineData("soğansız\x200baz pişmiş")]
    [InlineData("soğansız\taz pişmiş")]
    public async Task ANoteWithAControlCharacterIsRefusedBecauseItWouldBreakTheKitchenTicket(string note)
    {
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);

        var refused = await Assert.ThrowsAsync<ArgumentException>(() => _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, order.Revision, null, note), CancellationToken.None));

        Assert.Equal("specialInstructions", refused.ParamName);
        Assert.Equal(0L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.order_items WHERE order_id = @order_id;", ("order_id", order.OrderId)));
    }

    [Fact]
    public async Task ANotedAddIsItsOwnLineAndABareAddNeverJoinsANotedLine()
    {
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);

        var revision = order.Revision;
        foreach (var note in new string?[] { null, "soğansız", null, "soğansız", "az pişmiş" })
        {
            revision = (await _store.AddItemAsync(
                terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, revision, null, note), CancellationToken.None)).Revision;
        }

        Assert.Equal(
            "bare=2;soğansız=1;soğansız=1;az pişmiş=1",
            string.Join(';', (await LineQuantitiesAsync(order.OrderId)).Select(line => $"{line.Note ?? "bare"}={line.Quantity:0.##}")));
    }

    [Fact]
    public async Task TheTillSnapshotCarriesALineNoteAndTheCustomerSnapshotNeverDoes()
    {
        var terminalId = Guid.NewGuid();
        var displayId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);
        var noted = await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, order.Revision, null, "soğansız"), CancellationToken.None);
        await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, noted.Revision), CancellationToken.None);

        var forTheTill = await _store.GetSnapshotAsync(displayId, terminalId, CancellationToken.None, includeLineIds: true);
        var forTheCustomer = await _store.GetSnapshotAsync(displayId, terminalId, CancellationToken.None);

        Assert.Equal(new string?[] { "soğansız", null }, forTheTill.Lines.Select(line => line.SpecialInstructions).Order().Reverse().ToArray());
        Assert.All(forTheCustomer.Lines, line => Assert.Null(line.SpecialInstructions));
    }

    private async Task<IReadOnlyList<(string? Note, decimal Quantity)>> LineQuantitiesAsync(Guid orderId)
    {
        await using var command = _dataSource!.CreateCommand(
            "SELECT notes, quantity FROM orders.order_items WHERE order_id = @order_id ORDER BY created_at, order_item_id;");
        command.Parameters.AddWithValue("order_id", orderId);
        var lines = new List<(string?, decimal)>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            lines.Add((reader.IsDBNull(0) ? null : reader.GetString(0), reader.GetDecimal(1)));
        return lines;
    }

    [Fact]
    public async Task ARequiredOptionGroupRefusesALineWithoutASelection()
    {
        await SeedOptionGroupAsync(minSelections: 1, maxSelections: 1);
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, order.Revision), CancellationToken.None));

        Assert.Equal(0L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.order_items WHERE order_id = @order_id;", ("order_id", order.OrderId)));
    }

    [Fact]
    public async Task ASelectedOptionIsStoredWithTheCatalogNameAndPriceAndStaysItsOwnLine()
    {
        var (first, _) = await SeedOptionGroupAsync(minSelections: 1, maxSelections: 1);
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);
        var selection = new[] { new OrderItemModifierSelectionDto(first) };

        var added = await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, order.Revision, selection), CancellationToken.None);
        await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, added.Revision, selection), CancellationToken.None);

        Assert.Equal(2L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.order_items WHERE order_id = @order_id;", ("order_id", order.OrderId)));
        Assert.Equal(2L, await ScalarAsync<long>(
            """
            SELECT count(*) FROM orders.order_item_modifiers m JOIN orders.order_items i USING (order_item_id)
            WHERE i.order_id = @order_id AND m.modifier_id = @modifier_id
              AND m.modifier_name_snapshot = 'Büyük boy' AND m.price_delta = 5.00;
            """,
            ("order_id", order.OrderId), ("modifier_id", first)));
    }

    [Fact]
    public async Task RaisingTheQuantityOfALineWithAnOptionChargesTheOptionOnEveryPortion()
    {
        var (first, _) = await SeedOptionGroupAsync(minSelections: 1, maxSelections: 1);
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);
        var added = await _store.AddItemAsync(
            terminalId,
            order.OrderId,
            new AddOrderItemRequest(_productId, 1m, order.Revision, [new OrderItemModifierSelectionDto(first)]),
            CancellationToken.None);
        var itemId = await ScalarAsync<Guid>(
            "SELECT order_item_id FROM orders.order_items WHERE order_id = @order_id;", ("order_id", order.OrderId));

        await _store.ChangeItemQuantityAsync(
            terminalId, order.OrderId, itemId, new ChangeOrderItemQuantityRequest(3m, added.Revision), CancellationToken.None);

        Assert.Equal(3m, await ScalarAsync<decimal>(
            "SELECT quantity FROM orders.order_item_modifiers WHERE order_item_id = @id;", ("id", itemId)));
        Assert.Equal(18m, await ScalarAsync<decimal>(
            "SELECT gross_amount FROM orders.order_items WHERE order_item_id = @id;", ("id", itemId)));
    }

    [Fact]
    public async Task AnOptionQuantityBeyondTheWaiterPathLimitIsRefused()
    {
        var (first, _) = await SeedOptionGroupAsync(minSelections: 0, maxSelections: 1);
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _store.AddItemAsync(
            terminalId,
            order.OrderId,
            new AddOrderItemRequest(_productId, 1m, order.Revision, [new OrderItemModifierSelectionDto(first, 10000m)]),
            CancellationToken.None));
    }

    [Fact]
    public async Task AnOptionThatDoesNotBelongToTheProductIsRefused()
    {
        await SeedOptionGroupAsync(minSelections: 0, maxSelections: 1);
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);

        await Assert.ThrowsAsync<DualScreenNotFoundException>(() => _store.AddItemAsync(
            terminalId,
            order.OrderId,
            new AddOrderItemRequest(_productId, 1m, order.Revision, [new OrderItemModifierSelectionDto(Guid.NewGuid())]),
            CancellationToken.None));
    }

    [Fact]
    public async Task MoreSelectionsThanTheGroupAllowsAreRefused()
    {
        var (first, second) = await SeedOptionGroupAsync(minSelections: 0, maxSelections: 1);
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _store.AddItemAsync(
            terminalId,
            order.OrderId,
            new AddOrderItemRequest(
                _productId, 1m, order.Revision, [new OrderItemModifierSelectionDto(first), new OrderItemModifierSelectionDto(second)]),
            CancellationToken.None));
    }

    [Fact]
    public async Task AddingTheSameProductAgainMergesOnlyIntoABareLine()
    {
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);
        var first = await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, order.Revision), CancellationToken.None);
        var second = await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 2m, first.Revision), CancellationToken.None);

        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.order_items WHERE order_id = @order_id;", ("order_id", order.OrderId)));
        Assert.Equal(3m, await ScalarAsync<decimal>(
            "SELECT sum(quantity) FROM orders.order_items WHERE order_id = @order_id;", ("order_id", order.OrderId)));

        await using (var price = _dataSource!.CreateCommand(
            "UPDATE catalog.products SET current_price = 2.00 WHERE product_id = @id;"))
        {
            price.Parameters.AddWithValue("id", _productId);
            await price.ExecuteNonQueryAsync();
        }

        var beforePrice = await ScalarAsync<long>(
            "SELECT count(*) FROM orders.order_items WHERE order_id = @order_id;", ("order_id", order.OrderId));
        second = await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, second.Revision), CancellationToken.None);
        Assert.Equal(beforePrice + 1, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.order_items WHERE order_id = @order_id;", ("order_id", order.OrderId)));

        await using (var priceBack = _dataSource!.CreateCommand(
            "UPDATE catalog.products SET current_price = 1.00 WHERE product_id = @id;"))
        {
            priceBack.Parameters.AddWithValue("id", _productId);
            await priceBack.ExecuteNonQueryAsync();
        }

        foreach (var extra in new[] { "notes = 'soğansız'", "seat_id = gen_random_uuid()", "course_number = 2", "discount_amount = 1" })
        {
            await using (var command = _dataSource!.CreateCommand(
                $"UPDATE orders.order_items SET {extra} WHERE order_id = @order_id;"))
            {
                command.Parameters.AddWithValue("order_id", order.OrderId);
                await command.ExecuteNonQueryAsync();
            }

            var before = await ScalarAsync<long>(
                "SELECT count(*) FROM orders.order_items WHERE order_id = @order_id;", ("order_id", order.OrderId));
            second = await _store.AddItemAsync(
                terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, second.Revision), CancellationToken.None);

            Assert.Equal(before + 1, await ScalarAsync<long>(
                "SELECT count(*) FROM orders.order_items WHERE order_id = @order_id;", ("order_id", order.OrderId)));

            await using var reset = _dataSource!.CreateCommand(
                "UPDATE orders.order_items SET notes = NULL, seat_id = NULL, course_number = NULL, discount_amount = 0 WHERE order_id = @order_id;");
            reset.Parameters.AddWithValue("order_id", order.OrderId);
            await reset.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task AnUnknownLineIsNotFoundButALineThatIsNoLongerDraftIsAConflict()
    {
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);
        var added = await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, order.Revision), CancellationToken.None);
        var itemId = await ScalarAsync<Guid>(
            "SELECT order_item_id FROM orders.order_items WHERE order_id = @order_id;", ("order_id", order.OrderId));

        await Assert.ThrowsAsync<DualScreenNotFoundException>(() => _store.RemoveItemAsync(
            terminalId, order.OrderId, Guid.NewGuid(), added.Revision, CancellationToken.None));

        await using (var command = _dataSource!.CreateCommand(
            "UPDATE orders.order_items SET status = 'Active' WHERE order_item_id = @id;"))
        {
            command.Parameters.AddWithValue("id", itemId);
            await command.ExecuteNonQueryAsync();
        }

        await Assert.ThrowsAsync<DualScreenConflictException>(() => _store.RemoveItemAsync(
            terminalId, order.OrderId, itemId, added.Revision, CancellationToken.None));
        await Assert.ThrowsAsync<DualScreenConflictException>(() => _store.ChangeItemQuantityAsync(
            terminalId, order.OrderId, itemId, new ChangeOrderItemQuantityRequest(2m, added.Revision), CancellationToken.None));
    }

    [Fact]
    public async Task ConcurrentAddsWithSameRevisionCannotCommitCumulative1000()
    {
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);
        var seeded = await _store.AddItemAsync(
            terminalId,
            order.OrderId,
            new AddOrderItemRequest(_productId, 998m, order.Revision),
            CancellationToken.None);

        var first = CaptureAsync(() => _store.AddItemAsync(
            terminalId,
            order.OrderId,
            new AddOrderItemRequest(_productId, 1m, seeded.Revision),
            CancellationToken.None));
        var second = CaptureAsync(() => _store.AddItemAsync(
            terminalId,
            order.OrderId,
            new AddOrderItemRequest(_productId, 1m, seeded.Revision),
            CancellationToken.None));

        var results = await Task.WhenAll(first, second);

        Assert.Single(results, result => result.Result is not null);
        Assert.Single(results, result => result.Exception is DualScreenConflictException);
        Assert.Equal(999m, await ScalarAsync<decimal>(
            "SELECT sum(quantity) FROM orders.order_items WHERE order_id = @order_id AND product_id = @product_id;",
            ("order_id", order.OrderId),
            ("product_id", _productId)));
        Assert.Equal(seeded.Revision + 1, await ScalarAsync<long>(
            "SELECT row_version FROM orders.orders WHERE order_id = @order_id;",
            ("order_id", order.OrderId)));
    }

    [Fact]
    public async Task AComplimentaryLineIsShownAtItsTaxInclusivePriceNotWithTaxAddedOnTop()
    {
        var terminalId = Guid.NewGuid();
        var displayId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, displayId, CancellationToken.None);
        await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 4m, order.Revision), CancellationToken.None);
        await using (var comp = _dataSource!.CreateCommand(
            """
            UPDATE orders.order_items
            SET status = 'Complimentary', tax_rate = 10, discount_amount = 4, net_amount = 0, tax_amount = 0, gross_amount = 0
            WHERE order_id = @order_id;
            """))
        {
            comp.Parameters.AddWithValue("order_id", order.OrderId);
            await comp.ExecuteNonQueryAsync();
        }

        var snapshot = await _store.GetSnapshotAsync(displayId, terminalId, CancellationToken.None);

        var line = Assert.Single(snapshot.Lines);
        Assert.Equal(4.00m, line.LineTotal);
        Assert.Equal(4.00m, line.DiscountAmount);
    }

    [Fact]
    public async Task AnOrderBuiltThroughTheStoreShowsLinesThatAddUpToItsTotals()
    {
        var terminalId = Guid.NewGuid();
        var displayId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, displayId, CancellationToken.None);
        var added = await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 3m, order.Revision), CancellationToken.None);
        await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 2m, added.Revision), CancellationToken.None);

        var snapshot = await _store.GetSnapshotAsync(displayId, terminalId, CancellationToken.None);

        var line = Assert.Single(snapshot.Lines);
        Assert.Equal(5m, line.Quantity);
        Assert.Equal(5.00m, line.LineTotal);
        Assert.Equal(5.00m, snapshot.Subtotal);
        Assert.Equal(0m, snapshot.DiscountTotal);
        Assert.Equal(5.00m, snapshot.Total);
    }

    [Fact]
    public async Task ALineCarriesItsProductAndOptionIdsSoARemovedLineCanBeRebuilt()
    {
        var terminalId = Guid.NewGuid();
        var displayId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, displayId, CancellationToken.None);
        await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, order.Revision), CancellationToken.None);
        var groupId = Guid.NewGuid();
        var modifierId = Guid.NewGuid();
        var suffix = groupId.ToString("N")[..12];
        await using (var seed = _dataSource!.CreateCommand(
            """
            INSERT INTO catalog.modifier_groups (modifier_group_id, code, name, selection_type) VALUES (@group_id, @code, 'Ekstra', 1);
            INSERT INTO catalog.modifiers (modifier_id, modifier_group_id, code, name, price_delta) VALUES (@modifier_id, @group_id, @code, 'Peynir', 2.50);
            INSERT INTO orders.order_item_modifiers (order_item_modifier_id, order_item_id, modifier_id, modifier_name_snapshot, price_delta, quantity)
            SELECT gen_random_uuid(), order_item_id, @modifier_id, 'Peynir', 2.50, 1 FROM orders.order_items WHERE order_id = @order_id;
            """))
        {
            seed.Parameters.AddWithValue("group_id", groupId);
            seed.Parameters.AddWithValue("modifier_id", modifierId);
            seed.Parameters.AddWithValue("code", "MOD" + suffix);
            seed.Parameters.AddWithValue("order_id", order.OrderId);
            await seed.ExecuteNonQueryAsync();
        }

        var forTheTill = await _store.GetSnapshotAsync(displayId, terminalId, CancellationToken.None, includeLineIds: true);
        var forTheCustomer = await _store.GetSnapshotAsync(displayId, terminalId, CancellationToken.None);

        var line = Assert.Single(forTheTill.Lines);
        Assert.Equal(_productId, line.ProductId);
        Assert.Equal([modifierId], line.ModifierIds);
        var shown = Assert.Single(forTheCustomer.Lines);
        Assert.Equal(Guid.Empty, shown.ProductId);
        Assert.Null(shown.ModifierIds);
    }

    [Fact]
    public async Task TheTillSnapshotNamesEachLinesOptionsWithTheirPriceAndTheCustomerSnapshotNeverDoes()
    {
        var terminalId = Guid.NewGuid();
        var displayId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, displayId, CancellationToken.None);
        var first = await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, order.Revision, null, "a"), CancellationToken.None);
        var second = await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, first.Revision, null, "b"), CancellationToken.None);
        await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, second.Revision, null, "c"), CancellationToken.None);
        var groupId = Guid.NewGuid();
        await using (var seed = _dataSource!.CreateCommand(
            """
            INSERT INTO catalog.modifier_groups (modifier_group_id, code, name, selection_type) VALUES (@group_id, @code, 'Ekstra', 2);
            INSERT INTO catalog.modifiers (modifier_id, modifier_group_id, code, name, price_delta) VALUES
                (@spicy, @group_id, @code || 'S', 'Az acılı', 0), (@cheese, @group_id, @code || 'C', 'Ekstra peynir', 15);
            INSERT INTO orders.order_item_modifiers (order_item_modifier_id, order_item_id, modifier_id, modifier_name_snapshot, price_delta, quantity)
            SELECT gen_random_uuid(), order_item_id, @cheese, 'Ekstra peynir', 15, 2 FROM orders.order_items WHERE order_id = @order_id AND notes = 'a'
            UNION ALL
            SELECT gen_random_uuid(), order_item_id, @spicy, 'Az acılı', 0, 1 FROM orders.order_items WHERE order_id = @order_id AND notes = 'a'
            UNION ALL
            SELECT gen_random_uuid(), order_item_id, @spicy, 'Az acılı', 0, 1 FROM orders.order_items WHERE order_id = @order_id AND notes = 'b';
            """))
        {
            seed.Parameters.AddWithValue("group_id", groupId);
            seed.Parameters.AddWithValue("code", "MOD" + groupId.ToString("N")[..10]);
            seed.Parameters.AddWithValue("spicy", Guid.NewGuid());
            seed.Parameters.AddWithValue("cheese", Guid.NewGuid());
            seed.Parameters.AddWithValue("order_id", order.OrderId);
            await seed.ExecuteNonQueryAsync();
        }

        var forTheTill = await _store.GetSnapshotAsync(displayId, terminalId, CancellationToken.None, includeLineIds: true);
        var forTheCustomer = await _store.GetSnapshotAsync(displayId, terminalId, CancellationToken.None);

        var byNote = forTheTill.Lines.ToDictionary(line => line.SpecialInstructions!);
        Assert.Equal(["Az acılı=0", "2× Ekstra peynir=30"], byNote["a"].Options!.Select(option => $"{option.Name}={option.Price:0.##}"));
        Assert.Equal(["Az acılı=0"], byNote["b"].Options!.Select(option => $"{option.Name}={option.Price:0.##}"));
        Assert.Null(byNote["c"].Options);
        Assert.All(forTheCustomer.Lines, line => Assert.Null(line.Options));
    }

    [Fact]
    public async Task ADiscountedLineIsShownBeforeItsDiscountSoTheLinesAddUpToTheSubtotal()
    {
        var terminalId = Guid.NewGuid();
        var displayId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, displayId, CancellationToken.None);
        await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 2m, order.Revision), CancellationToken.None);
        await using (var discount = _dataSource!.CreateCommand(
            """
            UPDATE orders.order_items
            SET discount_amount = 0.50, net_amount = 1.50, tax_amount = 0, gross_amount = 1.50
            WHERE order_id = @order_id;
            UPDATE orders.orders
            SET subtotal = 2.00, discount_total = 0.50, total = 1.50
            WHERE order_id = @order_id;
            """))
        {
            discount.Parameters.AddWithValue("order_id", order.OrderId);
            await discount.ExecuteNonQueryAsync();
        }

        var snapshot = await _store.GetSnapshotAsync(displayId, terminalId, CancellationToken.None);

        var line = Assert.Single(snapshot.Lines);
        Assert.Equal(2.00m, line.LineTotal);
        Assert.Equal(0.50m, line.DiscountAmount);
        Assert.Equal(2.00m, snapshot.Subtotal);
        Assert.Equal(0.50m, snapshot.DiscountTotal);
        Assert.Equal(1.50m, snapshot.Total);
    }

    [Fact]
    public async Task AComplimentaryLineWithAModifierIsShownAtItsFullPrice()
    {
        var terminalId = Guid.NewGuid();
        var displayId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, displayId, CancellationToken.None);
        await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 2m, order.Revision), CancellationToken.None);
        var groupId = Guid.NewGuid();
        var modifierId = Guid.NewGuid();
        var suffix = groupId.ToString("N")[..12];
        await using (var seed = _dataSource!.CreateCommand(
            """
            INSERT INTO catalog.modifier_groups (modifier_group_id, code, name, selection_type) VALUES (@group_id, @code, 'Ekstra', 1);
            INSERT INTO catalog.modifiers (modifier_id, modifier_group_id, code, name, price_delta) VALUES (@modifier_id, @group_id, @code, 'Peynir', 2.50);
            INSERT INTO orders.order_item_modifiers (order_item_modifier_id, order_item_id, modifier_id, modifier_name_snapshot, price_delta, quantity)
            SELECT gen_random_uuid(), order_item_id, @modifier_id, 'Peynir', 2.50, 2 FROM orders.order_items WHERE order_id = @order_id;
            UPDATE orders.order_items
            SET status = 'Complimentary', discount_amount = 2, net_amount = 0, tax_amount = 0, gross_amount = 0
            WHERE order_id = @order_id;
            """))
        {
            seed.Parameters.AddWithValue("group_id", groupId);
            seed.Parameters.AddWithValue("modifier_id", modifierId);
            seed.Parameters.AddWithValue("code", "MOD" + suffix);
            seed.Parameters.AddWithValue("order_id", order.OrderId);
            await seed.ExecuteNonQueryAsync();
        }

        var snapshot = await _store.GetSnapshotAsync(displayId, terminalId, CancellationToken.None);

        var line = Assert.Single(snapshot.Lines);
        Assert.Equal(7.00m, line.LineTotal);
        Assert.Equal(7.00m, line.DiscountAmount);
    }

    [Fact]
    public async Task TableBoundOrderCommitsOrderAndTablePointersTogether()
    {
        var terminalId = Guid.NewGuid();
        var tableId = await SeedTableAsync("S-BOUND", "Available", 1);

        var order = await _store!.StartOrderAsync(
            terminalId,
            Guid.NewGuid(),
            new StartOrderRequest(tableId, 1),
            CancellationToken.None);

        Assert.Equal(tableId, await ScalarAsync<Guid>(
            "SELECT table_id FROM orders.orders WHERE order_id = @order_id;",
            ("order_id", order.OrderId)));
        Assert.Equal(order.OrderId, await ScalarAsync<Guid>(
            "SELECT current_order_id FROM table_mgmt.tables WHERE table_id = @table_id;",
            ("table_id", tableId)));
        Assert.Equal("Occupied", await ScalarAsync<string>(
            "SELECT current_status FROM table_mgmt.tables WHERE table_id = @table_id;",
            ("table_id", tableId)));
        Assert.Equal(2L, await ScalarAsync<long>(
            "SELECT row_version FROM table_mgmt.tables WHERE table_id = @table_id;",
            ("table_id", tableId)));
        Assert.Equal(order.OrderId, await ScalarAsync<Guid>(
            "SELECT active_order_id FROM customer_display.terminals WHERE terminal_id = @terminal_id;",
            ("terminal_id", terminalId)));
    }

    [Fact]
    public async Task StaleTableVersionStillSeatsAnAvailableTableButBusyTableIsRejected()
    {
        var firstTerminalId = Guid.NewGuid();
        var secondTerminalId = Guid.NewGuid();
        var tableId = await SeedTableAsync("S-CONFLICT", "Available", 1);

        // Stale ExpectedTableRowVersion (real version is 1) must NOT block a seat
        // when the table is genuinely available: the waiter's screen being one
        // version behind is not a real conflict (V1-RMD-090).
        var first = await _store!.StartOrderAsync(
            firstTerminalId,
            Guid.NewGuid(),
            new StartOrderRequest(tableId, 2),
            CancellationToken.None);
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.orders WHERE table_id = @table_id;",
            ("table_id", tableId)));
        Assert.Equal("Occupied", await ScalarAsync<string>(
            "SELECT current_status FROM table_mgmt.tables WHERE table_id = @table_id;",
            ("table_id", tableId)));

        // A different terminal trying to seat the now-busy table is still a real
        // conflict and is rejected without creating a second order.
        await Assert.ThrowsAsync<DualScreenConflictException>(() => _store.StartOrderAsync(
            secondTerminalId,
            Guid.NewGuid(),
            new StartOrderRequest(tableId, 2),
            CancellationToken.None));

        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.orders WHERE table_id = @table_id;",
            ("table_id", tableId)));
        Assert.Equal(first.OrderId, await ScalarAsync<Guid>(
            "SELECT current_order_id FROM table_mgmt.tables WHERE table_id = @table_id;",
            ("table_id", tableId)));
        Assert.Equal(0L, await ScalarAsync<long>(
            "SELECT count(*) FROM customer_display.terminals WHERE terminal_id = @terminal_id AND active_order_id IS NOT NULL;",
            ("terminal_id", secondTerminalId)));
    }

    [Fact]
    public async Task NonAvailableTableIsRejectedEvenWithAMatchingVersion()
    {
        var terminalId = Guid.NewGuid();
        var tableId = await SeedTableAsync("S-RESERVED", "Reserved", 1);

        // A genuine blocker (table not Available) still rejects with a specific
        // error even when the caller's version is exactly right.
        await Assert.ThrowsAsync<DualScreenConflictException>(() => _store!.StartOrderAsync(
            terminalId,
            Guid.NewGuid(),
            new StartOrderRequest(tableId, 1),
            CancellationToken.None));
        Assert.Equal(0L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.orders WHERE table_id = @table_id;",
            ("table_id", tableId)));
    }

    [Fact]
    public async Task ResumingTheTerminalsOwnTableOrderReturnsItInsteadOfAConflict()
    {
        var terminalId = Guid.NewGuid();
        var tableId = await SeedTableAsync("S-RESUME", "Available", 1);
        var first = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), new StartOrderRequest(tableId, 1), CancellationToken.None);

        var again = await _store.StartOrderAsync(terminalId, Guid.NewGuid(), new StartOrderRequest(tableId, 2), CancellationToken.None);

        Assert.Equal(first.OrderId, again.OrderId);
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM orders.orders WHERE table_id = @table_id;", ("table_id", tableId)));
    }

    [Fact]
    public async Task ASubmittedTableOrderIsResumedAndTakesAnotherRoundOnTheSameCheck()
    {
        var terminalId = Guid.NewGuid();
        var displayId = Guid.NewGuid();
        var tableId = await SeedTableAsync("S-ROUND", "Available", 1);
        var first = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), new StartOrderRequest(tableId, 1), CancellationToken.None);
        var added = await _store.AddItemAsync(
            terminalId, first.OrderId, new AddOrderItemRequest(_productId, 1m, first.Revision), CancellationToken.None);
        await MarkSubmittedAsync(first.OrderId);

        var resumed = await _store.StartOrderAsync(terminalId, Guid.NewGuid(), new StartOrderRequest(tableId, 2), CancellationToken.None);
        var round = await _store.AddItemAsync(
            terminalId, resumed.OrderId, new AddOrderItemRequest(_productId, 2m, resumed.Revision), CancellationToken.None);

        Assert.Equal(first.OrderId, resumed.OrderId);
        Assert.True(round.Revision > added.Revision);
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM orders.orders WHERE table_id = @table_id;", ("table_id", tableId)));
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.order_items WHERE order_id = @order_id AND status = 'Active';", ("order_id", first.OrderId)));
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.order_items WHERE order_id = @order_id AND status = 'Draft';", ("order_id", first.OrderId)));
        var snapshot = await _store.GetSnapshotAsync(displayId, terminalId, CancellationToken.None);
        Assert.True(snapshot.Editable);
        var tillLines = (await _store.GetSnapshotAsync(displayId, terminalId, CancellationToken.None, includeLineIds: true)).Lines;
        Assert.Equal([false, true], tillLines.Select(line => line.Unsent));
        Assert.All(snapshot.Lines, line => Assert.False(line.Unsent));
    }

    [Fact]
    public async Task ASentLineOfAResumedTableOrderCannotBeRemoved()
    {
        var terminalId = Guid.NewGuid();
        var tableId = await SeedTableAsync("S-SENT", "Available", 1);
        var first = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), new StartOrderRequest(tableId, 1), CancellationToken.None);
        await _store.AddItemAsync(terminalId, first.OrderId, new AddOrderItemRequest(_productId, 1m, first.Revision), CancellationToken.None);
        var itemId = await ScalarAsync<Guid>("SELECT order_item_id FROM orders.order_items WHERE order_id = @order_id;", ("order_id", first.OrderId));
        await MarkSubmittedAsync(first.OrderId);
        var resumed = await _store.StartOrderAsync(terminalId, Guid.NewGuid(), new StartOrderRequest(tableId, 2), CancellationToken.None);

        await Assert.ThrowsAsync<DualScreenConflictException>(() => _store.RemoveItemAsync(
            terminalId, resumed.OrderId, itemId, resumed.Revision, CancellationToken.None));
        var snapshot = await _store.GetSnapshotAsync(Guid.NewGuid(), terminalId, CancellationToken.None);
        Assert.True(snapshot.AcceptsRound);
        Assert.False(snapshot.Editable);
    }

    [Fact]
    public async Task ASubmittedQuickSaleWithoutATableTakesNoMoreItems()
    {
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);
        await _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, order.Revision), CancellationToken.None);
        await MarkSubmittedAsync(order.OrderId);
        var revision = await ScalarAsync<long>("SELECT row_version FROM orders.orders WHERE order_id = @order_id;", ("order_id", order.OrderId));
        await Assert.ThrowsAsync<DualScreenConflictException>(() => _store.AddItemAsync(
            terminalId, order.OrderId, new AddOrderItemRequest(_productId, 1m, revision), CancellationToken.None));
        var snapshot = await _store.GetSnapshotAsync(Guid.NewGuid(), terminalId, CancellationToken.None);
        Assert.False(snapshot.Editable);
    }

    [Fact]
    public async Task ASubmittedTableOrderWithAnOpenBillIsStillRefused()
    {
        var terminalId = Guid.NewGuid();
        var tableId = await SeedTableAsync("S-BILLED", "Available", 1);
        var first = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), new StartOrderRequest(tableId, 1), CancellationToken.None);
        await _store.AddItemAsync(terminalId, first.OrderId, new AddOrderItemRequest(_productId, 1m, first.Revision), CancellationToken.None);
        await MarkSubmittedAsync(first.OrderId);
        await using (var bill = _dataSource!.CreateCommand(
            "UPDATE table_mgmt.tables SET current_bill_id = gen_random_uuid() WHERE table_id = @table_id;"))
        {
            bill.Parameters.AddWithValue("table_id", tableId);
            await bill.ExecuteNonQueryAsync();
        }

        var refused = await Assert.ThrowsAsync<DualScreenConflictException>(() => _store.StartOrderAsync(
            terminalId, Guid.NewGuid(), new StartOrderRequest(tableId, 2), CancellationToken.None));

        Assert.Contains("active bill", refused.Message, StringComparison.Ordinal);
        Assert.Contains("hesabı açık", refused.UserMessage, StringComparison.Ordinal);
        var revision = await ScalarAsync<long>("SELECT row_version FROM orders.orders WHERE order_id = @order_id;", ("order_id", first.OrderId));
        await Assert.ThrowsAsync<DualScreenConflictException>(() => _store.AddItemAsync(
            terminalId, first.OrderId, new AddOrderItemRequest(_productId, 1m, revision), CancellationToken.None));
        Assert.False((await _store.GetSnapshotAsync(Guid.NewGuid(), terminalId, CancellationToken.None)).AcceptsRound);
    }

    [Theory]
    [InlineData("Cancelled")]
    [InlineData("Rejected")]
    public async Task AnOrderThatEndedWithoutASaleLeavesTheScreenIdleSayingSo(string status)
    {
        var terminalId = Guid.NewGuid();
        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);
        await ScalarAsync<int>(
            "UPDATE orders.orders SET status = @status, cancelled_at = now() WHERE order_id = @order_id RETURNING 1;",
            ("status", status), ("order_id", order.OrderId));

        var snapshot = await _store.GetSnapshotAsync(Guid.NewGuid(), terminalId, CancellationToken.None);

        Assert.Equal("Idle", snapshot.State);
        Assert.Equal("Sipariş iptal edildi.", snapshot.Message);
    }

    private async Task MarkSubmittedAsync(Guid orderId)
    {
        await using var command = _dataSource!.CreateCommand(
            """
            UPDATE orders.order_items SET status = 'Active' WHERE order_id = @order_id;
            UPDATE orders.orders SET status = 'Submitted', row_version = row_version + 1 WHERE order_id = @order_id;
            """);
        command.Parameters.AddWithValue("order_id", orderId);
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task AnotherTablesOrderIsStillRefusedWhileTheTerminalHoldsADraftTableOrder()
    {
        var terminalId = Guid.NewGuid();
        var firstTable = await SeedTableAsync("S-HOLD-A", "Available", 1);
        var secondTable = await SeedTableAsync("S-HOLD-B", "Available", 1);
        await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), new StartOrderRequest(firstTable, 1), CancellationToken.None);

        var otherTable = await Assert.ThrowsAsync<DualScreenConflictException>(() => _store.StartOrderAsync(
            terminalId, Guid.NewGuid(), new StartOrderRequest(secondTable, 1), CancellationToken.None));
        var quickOrder = await Assert.ThrowsAsync<DualScreenConflictException>(() => _store.StartOrderAsync(
            terminalId, Guid.NewGuid(), CancellationToken.None));
        Assert.Contains("taslağı açık", otherTable.UserMessage, StringComparison.Ordinal);
        Assert.Contains("taslağı açık", quickOrder.UserMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheSnapshotNamesTheTableOfATableOrderAndOnlyThatOne()
    {
        var tableTerminal = Guid.NewGuid();
        var quickTerminal = Guid.NewGuid();
        var tableId = await SeedTableAsync("S-NAMED", "Available", 1);
        await _store!.StartOrderAsync(tableTerminal, Guid.NewGuid(), new StartOrderRequest(tableId, 1), CancellationToken.None);
        await _store.StartOrderAsync(quickTerminal, Guid.NewGuid(), CancellationToken.None);

        var table = await _store.GetSnapshotAsync(Guid.Empty, tableTerminal, CancellationToken.None, includeLineIds: true);
        var quick = await _store.GetSnapshotAsync(Guid.Empty, quickTerminal, CancellationToken.None, includeLineIds: true);
        var customerView = await _store.GetSnapshotAsync(Guid.Empty, tableTerminal, CancellationToken.None);

        Assert.Equal("S-NAMED", table.TableNumber);
        Assert.Null(quick.TableNumber);
        Assert.Null(customerView.TableNumber);
    }

    [Fact]
    public async Task AnEmptyQuickDraftIsDiscardedWhenATableOrderIsStarted()
    {
        var terminalId = Guid.NewGuid();
        var emptyDraft = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), CancellationToken.None);
        var tableId = await SeedTableAsync("S-EMPTY-DRAFT", "Available", 1);

        var tableOrder = await _store.StartOrderAsync(terminalId, Guid.NewGuid(), new StartOrderRequest(tableId, 1), CancellationToken.None);

        Assert.NotEqual(emptyDraft.OrderId, tableOrder.OrderId);
        Assert.Equal("Cancelled", await ScalarAsync<string>("SELECT status FROM orders.orders WHERE order_id = @order_id;", ("order_id", emptyDraft.OrderId)));
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM orders.orders WHERE order_id = @order_id AND cancelled_at IS NOT NULL;", ("order_id", emptyDraft.OrderId)));
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.order_status_history WHERE order_id = @order_id AND old_status = 'Draft' AND new_status = 'Cancelled';", ("order_id", emptyDraft.OrderId)));
        Assert.Equal(tableOrder.OrderId, await ScalarAsync<Guid>("SELECT current_order_id FROM table_mgmt.tables WHERE table_id = @table_id;", ("table_id", tableId)));
    }

    [Fact]
    public async Task AQuickDraftWithAnItemStillBlocksATableOrder()
    {
        var terminalId = Guid.NewGuid();
        var cashier = Guid.NewGuid();
        var draft = await _store!.StartOrderAsync(terminalId, cashier, CancellationToken.None);
        await _store.AddItemAsync(terminalId, draft.OrderId, new AddOrderItemRequest(_productId, 1m, draft.Revision), CancellationToken.None);
        var tableId = await SeedTableAsync("S-ITEM-DRAFT", "Available", 1);

        var refused = await Assert.ThrowsAsync<DualScreenConflictException>(() => _store.StartOrderAsync(
            terminalId, cashier, new StartOrderRequest(tableId, 1), CancellationToken.None));

        Assert.Contains("taslağı açık", refused.UserMessage, StringComparison.Ordinal);
        Assert.Equal("Draft", await OrderStatusAsync(draft.OrderId));
        var own = await _store.GetCashierSnapshotAsync(Guid.NewGuid(), terminalId, cashier, CancellationToken.None);
        Assert.Equal(draft.OrderId, own.OrderId);
        Assert.Equal(_productId, Assert.Single(own.Lines).ProductId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnotherCashiersQuickDraftIsHiddenAndDroppedWhenAnOrderIsStarted(bool forATable)
    {
        var terminalId = Guid.NewGuid();
        var draft = await StartDraftWithAnItemAsync(terminalId, Guid.NewGuid());
        var next = Guid.NewGuid();

        var seen = await _store!.GetCashierSnapshotAsync(Guid.NewGuid(), terminalId, next, CancellationToken.None);

        Assert.Equal("Idle", seen.State);
        Assert.Null(seen.OrderId);
        Assert.Empty(seen.Lines);
        Assert.Equal("Draft", await OrderStatusAsync(draft));

        var request = forATable ? new StartOrderRequest(await SeedTableAsync("S-OTHER-DRAFT", "Available", 1), 1) : new StartOrderRequest();
        var order = await _store.StartOrderAsync(terminalId, next, request, CancellationToken.None);

        Assert.NotEqual(draft, order.OrderId);
        Assert.Equal("Cancelled", await OrderStatusAsync(draft));
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.order_status_history WHERE order_id = @order_id AND new_status = 'Cancelled' AND changed_by = @user AND reason LIKE 'Başka kullanıcının%';",
            ("order_id", draft), ("user", next)));
        Assert.Equal(order.OrderId, (await _store.GetCashierSnapshotAsync(Guid.NewGuid(), terminalId, next, CancellationToken.None)).OrderId);
    }

    [Fact]
    public async Task AQuickDraftWithNoOwnerBelongsToNobodyAndIsHiddenFromEveryCashier()
    {
        var terminalId = Guid.NewGuid();
        var orphan = await StartDraftWithAnItemAsync(terminalId, Guid.NewGuid());
        await ScalarAsync<int>("UPDATE orders.orders SET serving_user_id = NULL WHERE order_id = @order_id RETURNING 1;", ("order_id", orphan));

        var seen = await _store!.GetCashierSnapshotAsync(Guid.NewGuid(), terminalId, Guid.NewGuid(), CancellationToken.None);

        Assert.Null(seen.OrderId);
    }

    [Fact]
    public async Task AnotherCashiersTableDraftStaysVisibleAndStillBlocks()
    {
        var terminalId = Guid.NewGuid();
        var tableId = await SeedTableAsync("S-OTHER-TABLE", "Available", 1);
        var draft = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), new StartOrderRequest(tableId, 1), CancellationToken.None);
        var next = Guid.NewGuid();

        Assert.Equal(draft.OrderId, (await _store.GetCashierSnapshotAsync(Guid.NewGuid(), terminalId, next, CancellationToken.None)).OrderId);
        await Assert.ThrowsAsync<DualScreenConflictException>(() => _store.StartOrderAsync(terminalId, next, CancellationToken.None));
        Assert.Equal("Draft", await OrderStatusAsync(draft.OrderId));
    }

    [Fact]
    public async Task AnotherCashiersSentQuickSaleStaysVisibleAndIsNotCancelled()
    {
        var terminalId = Guid.NewGuid();
        var sent = await StartDraftWithAnItemAsync(terminalId, Guid.NewGuid());
        await MarkSubmittedAsync(sent);
        var next = Guid.NewGuid();

        Assert.Equal(sent, (await _store!.GetCashierSnapshotAsync(Guid.NewGuid(), terminalId, next, CancellationToken.None)).OrderId);
        await _store.StartOrderAsync(terminalId, next, CancellationToken.None);

        Assert.Equal("Submitted", await OrderStatusAsync(sent));
    }

    [Fact]
    public async Task AnotherCashiersDraftThatHasABillIsKeptVisibleAndStillBlocks()
    {
        var terminalId = Guid.NewGuid();
        var billed = await StartDraftWithAnItemAsync(terminalId, Guid.NewGuid());
        await ScalarAsync<int>(
            """
            INSERT INTO billing.bills (bill_id, bill_number, order_id, status, opened_at, created_at, updated_at)
            VALUES (gen_random_uuid(), 'B-FOREIGN-DRAFT', @order_id, 'Open', now(), now(), now()) RETURNING 1;
            """,
            ("order_id", billed));
        var next = Guid.NewGuid();

        Assert.Equal(billed, (await _store!.GetCashierSnapshotAsync(Guid.NewGuid(), terminalId, next, CancellationToken.None)).OrderId);
        await Assert.ThrowsAsync<DualScreenConflictException>(() => _store.StartOrderAsync(terminalId, next, CancellationToken.None));
        Assert.Equal("Draft", await OrderStatusAsync(billed));
    }

    [Fact]
    public async Task TheActiveOrderEndpointReadsForTheSignedInCashier()
    {
        var terminalId = Guid.NewGuid();
        var foreign = await StartDraftWithAnItemAsync(terminalId, Guid.NewGuid());
        await SeedCashierSessionAsync(terminalId, "next-cashier-token", "Kasiyer Ece");
        var signedIn = await ScalarAsync<Guid>("SELECT user_id FROM identity.device_sessions WHERE device_id = @device;", ("device", $"cashier:{terminalId:D}"));
        var webRoot = Directory.CreateTempSubdirectory("alkaros-draft-owner-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "index.html"), "<!doctype html>");
            var database = new NpgsqlConnectionStringBuilder(CreateConnectionString()).ConnectionString;
            await using var app = DualScreenApplication.Build(new DualScreenOptions(database, webRoot.FullName, "http://127.0.0.1:0", [System.Net.IPAddress.Loopback]));
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

            async Task<System.Text.Json.JsonElement> ReadActiveAsync()
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/terminals/{terminalId:D}/orders/active");
                request.Headers.Add("Cookie", $"{DualScreenApplication.CashierCookieName}=next-cashier-token");
                request.Headers.Add("X-Forwarded-For", "198.51.100.77");
                request.Headers.Add("X-Forwarded-Proto", "https");
                using var response = await client.SendAsync(request);
                response.EnsureSuccessStatusCode();
                return System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
            }

            Assert.Equal("Idle", (await ReadActiveAsync()).GetProperty("state").GetString());
            Assert.Equal("Draft", await OrderStatusAsync(foreign));

            await ScalarAsync<int>("UPDATE orders.orders SET serving_user_id = @user WHERE order_id = @order_id RETURNING 1;", ("user", signedIn), ("order_id", foreign));
            Assert.Equal(foreign, (await ReadActiveAsync()).GetProperty("orderId").GetGuid());
        }
        finally
        {
            webRoot.Delete(recursive: true);
        }
    }

    private async Task<Guid> StartDraftWithAnItemAsync(Guid terminalId, Guid cashier)
    {
        var draft = await _store!.StartOrderAsync(terminalId, cashier, CancellationToken.None);
        await _store.AddItemAsync(terminalId, draft.OrderId, new AddOrderItemRequest(_productId, 1m, draft.Revision), CancellationToken.None);
        return draft.OrderId;
    }

    private Task<string> OrderStatusAsync(Guid orderId)
        => ScalarAsync<string>("SELECT status FROM orders.orders WHERE order_id = @order_id;", ("order_id", orderId));

    [Fact]
    public async Task ADraftThatTheTableDoesNotPointAtIsNotResumedAndLeavesNoSecondOrder()
    {
        var terminalId = Guid.NewGuid();
        var tableId = await SeedTableAsync("S-STALE", "Available", 1);
        await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), new StartOrderRequest(tableId, 1), CancellationToken.None);
        await using (var clear = _dataSource!.CreateCommand(
            "UPDATE table_mgmt.tables SET current_order_id = NULL, current_status = 'Available' WHERE table_id = @table_id;"))
        {
            clear.Parameters.AddWithValue("table_id", tableId);
            await clear.ExecuteNonQueryAsync();
        }

        var refused = await Assert.ThrowsAsync<DualScreenConflictException>(() => _store.StartOrderAsync(
            terminalId, Guid.NewGuid(), new StartOrderRequest(tableId, 1), CancellationToken.None));

        Assert.Contains("taslağı açık", refused.UserMessage, StringComparison.Ordinal);
        Assert.Equal(1L, await ScalarAsync<long>("SELECT count(*) FROM orders.orders WHERE table_id = @table_id;", ("table_id", tableId)));
    }

    [Fact]
    public async Task ATableMergedIntoAnotherTablesCheckTakesNoOrderOfItsOwn()
    {
        var terminalId = Guid.NewGuid();
        var primary = await SeedTableAsync("S-MERGE-A", "Occupied", 1);
        var merged = await SeedTableAsync("S-MERGE-B", "Occupied", 1);
        await using (var merge = _dataSource!.CreateCommand(
            """
            SET LOCAL session_replication_role = replica;
            INSERT INTO table_mgmt.table_merges
                (table_merge_id, merge_group_id, primary_table_id, merged_table_id, status, reason, merged_by, merged_at)
            VALUES (gen_random_uuid(), gen_random_uuid(), @primary, @merged, 'Active', 'test', gen_random_uuid(), now());
            """))
        {
            merge.Parameters.AddWithValue("primary", primary);
            merge.Parameters.AddWithValue("merged", merged);
            await merge.ExecuteNonQueryAsync();
        }

        var refused = await Assert.ThrowsAsync<DualScreenConflictException>(() => _store!.StartOrderAsync(
            terminalId, Guid.NewGuid(), new StartOrderRequest(merged, 1), CancellationToken.None));

        Assert.Contains("birleştirilmiş", refused.UserMessage, StringComparison.Ordinal);
        Assert.Equal(0L, await ScalarAsync<long>("SELECT count(*) FROM orders.orders WHERE table_id = @table_id;", ("table_id", merged)));
    }

    [Fact]
    public async Task AnOccupiedTableWithoutAnOrderOrBillTakesANewOrder()
    {
        var terminalId = Guid.NewGuid();
        var tableId = await SeedTableAsync("S-SEATED", "Occupied", 1);

        var order = await _store!.StartOrderAsync(terminalId, Guid.NewGuid(), new StartOrderRequest(tableId, 1), CancellationToken.None);

        Assert.Equal(order.OrderId, await ScalarAsync<Guid>("SELECT current_order_id FROM table_mgmt.tables WHERE table_id = @table_id;", ("table_id", tableId)));
        Assert.Equal("Occupied", await ScalarAsync<string>("SELECT current_status FROM table_mgmt.tables WHERE table_id = @table_id;", ("table_id", tableId)));
    }

    [Fact]
    public async Task ConcurrentTableStartsAllowOnlyOneOrderAndLeaveConsistentPointers()
    {
        var firstTerminalId = Guid.NewGuid();
        var secondTerminalId = Guid.NewGuid();
        var tableId = await SeedTableAsync("S-RACE", "Available", 1);

        var first = CaptureAsync(() => _store!.StartOrderAsync(
            firstTerminalId,
            Guid.NewGuid(),
            new StartOrderRequest(tableId, 1),
            CancellationToken.None));
        var second = CaptureAsync(() => _store!.StartOrderAsync(
            secondTerminalId,
            Guid.NewGuid(),
            new StartOrderRequest(tableId, 1),
            CancellationToken.None));
        var results = await Task.WhenAll(first, second);

        Assert.Single(results, result => result.Result is not null);
        Assert.Single(results, result => result.Exception is DualScreenConflictException);
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM orders.orders WHERE table_id = @table_id;",
            ("table_id", tableId)));
        Assert.Equal(1L, await ScalarAsync<long>(
            "SELECT count(*) FROM table_mgmt.tables WHERE table_id = @table_id AND current_status = 'Occupied' AND current_order_id IS NOT NULL;",
            ("table_id", tableId)));
    }

    [Fact]
    public async Task AuthenticateCashierByCookieResolvesBoundTerminalFromDeviceId()
    {
        var terminalId = Guid.NewGuid();
        await _store!.EnsureTerminalAsync(terminalId, CancellationToken.None);
        await SeedCashierSessionAsync(terminalId, "raw-cookie-token", "Kasiyer Ada");

        var principal = await _store.AuthenticateCashierByCookieAsync("raw-cookie-token", CancellationToken.None);

        Assert.NotNull(principal);
        Assert.Equal(terminalId, principal!.TerminalId);
        Assert.Equal("Kasiyer Ada", principal.DisplayName);
    }

    [Fact]
    public async Task AuthenticateCashierByCookieRejectsUnknownToken()
    {
        var principal = await _store!.AuthenticateCashierByCookieAsync("no-such-token", CancellationToken.None);
        Assert.Null(principal);
    }

    // V1-WTR-054: the shared terminal catalog (Garson + Kasa) reports how
    // many more units a directly stock-mapped product can still sell.

    [Fact]
    public async Task GetCatalogAsyncReturnsRemainingCountFromDirectStockMapping()
    {
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId);
        await SeedStockMappingAsync(productId, quantityMultiplier: 1.0m, onHand: 2.0m);

        var page = await _store!.GetCatalogAsync(null, 50, null, CancellationToken.None);

        var item = Assert.Single(page.Items, p => p.ProductId == productId);
        Assert.Equal(2, item.RemainingCount);
    }

    [Fact]
    public async Task GetCatalogAsyncLeavesRemainingCountNullWithoutStockMapping()
    {
        // _productId (seeded in InitializeAsync) carries no stock mapping.
        var page = await _store!.GetCatalogAsync(null, 50, null, CancellationToken.None);

        var item = Assert.Single(page.Items, p => p.ProductId == _productId);
        Assert.Null(item.RemainingCount);
    }

    // V1-RMD-233: found by an independent audit (2026-09-17) — a product
    // with more than one product_stock_mappings row (a real BOM scenario,
    // same reasoning as OrderDtoAssembler.WithAvailableStockAsync,
    // V1-RMD-143) had never been tested here; only the single-mapping case
    // above was covered.
    [Fact]
    public async Task GetCatalogAsyncPicksTheMostRestrictiveMappingWhenAProductHasMultipleStockMappings()
    {
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId);
        // Mapping A alone would allow 10; mapping B alone would allow 3
        // (FLOOR(6 / 2)) — the limiting one (B) must win.
        await SeedStockMappingAsync(productId, quantityMultiplier: 1.0m, onHand: 10.0m);
        await SeedStockMappingAsync(productId, quantityMultiplier: 2.0m, onHand: 6.0m);

        var page = await _store!.GetCatalogAsync(null, 50, null, CancellationToken.None);

        var item = Assert.Single(page.Items, p => p.ProductId == productId);
        Assert.Equal(3, item.RemainingCount);
    }

    // V1-RMD-233: a mapping row with no corresponding stock_balances row is
    // an INTENTIONAL "unlimited" (RemainingCount stays null), not a bug —
    // the LATERAL join's MIN() ignores NULL rows the same way
    // OrderDtoAssembler.WithAvailableStockAsync's own loop `continue`s past
    // a mapping with no balance (same V1-RMD-143 reasoning, referenced
    // directly in this query's own comment). Decision: keep "unlimited",
    // not "0" — a mapping that exists but has never had a balance entered
    // (e.g. a brand-new stock item awaiting its first count) is a data-
    // entry gap, not proof the product is out of stock; showing "0" would
    // hide the product from sale for a reason the operator never intended,
    // whereas "unlimited" matches what every other unmapped product already
    // shows and is silently corrected the moment a balance is recorded.
    [Fact]
    public async Task GetCatalogAsyncLeavesRemainingCountNullWhenMappingHasNoBalanceRow()
    {
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId);
        await SeedStockMappingWithNoBalanceAsync(productId, quantityMultiplier: 1.0m);

        var page = await _store!.GetCatalogAsync(null, 50, null, CancellationToken.None);

        var item = Assert.Single(page.Items, p => p.ProductId == productId);
        Assert.Null(item.RemainingCount);
    }

    [Fact]
    public async Task GetCatalogAsyncKeepsAProductWhoseOnlyMappedItemHasNoDefaultLocation()
    {
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId);
        await SeedUnlocatedStockMappingAsync(productId, quantityMultiplier: 1.0m);

        var page = await _store!.GetCatalogAsync(null, 50, null, CancellationToken.None);

        var item = Assert.Single(page.Items, p => p.ProductId == productId);
        Assert.Null(item.RemainingCount);
    }

    private async Task SeedUnlocatedStockMappingAsync(Guid productId, decimal quantityMultiplier)
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        await using var command = _dataSource!.CreateCommand(
            """
            INSERT INTO inventory.stock_items (id, code, name, item_type, tracking_unit_code, default_location_id)
            VALUES (@stock_item_id, @stock_item_code, 'Unlocated Test Stock Item', 'Portion', 'adet', NULL);
            INSERT INTO inventory.product_stock_mappings (product_id, stock_item_id, quantity_multiplier)
            VALUES (@product_id, @stock_item_id, @quantity_multiplier);
            """);
        command.Parameters.AddWithValue("stock_item_id", Guid.NewGuid());
        command.Parameters.AddWithValue("stock_item_code", "UNLOC-" + suffix);
        command.Parameters.AddWithValue("product_id", productId);
        command.Parameters.AddWithValue("quantity_multiplier", quantityMultiplier);
        await command.ExecuteNonQueryAsync();
    }

    [Fact]
    public async Task GetCatalogAsyncDropsProductWhenStockExhausted()
    {
        var productId = Guid.NewGuid();
        await SeedProductAsync(productId);
        await SeedStockMappingAsync(productId, quantityMultiplier: 1.0m, onHand: 0.0m);

        var page = await _store!.GetCatalogAsync(null, 50, null, CancellationToken.None);

        Assert.DoesNotContain(page.Items, p => p.ProductId == productId);
    }

    [Fact]
    public async Task GetCatalogAsyncPaginationIsUnaffectedByAnExhaustedProduct()
    {
        // The already-seeded _productId (no mapping, always visible) is the
        // only product this page should ever see once the exhausted one is
        // filtered out — a page-size-1 request must not come back empty or
        // report a phantom next page because of the dropped row.
        var exhaustedProductId = Guid.NewGuid();
        await SeedProductAsync(exhaustedProductId);
        await SeedStockMappingAsync(exhaustedProductId, quantityMultiplier: 1.0m, onHand: 0.0m);

        var page = await _store!.GetCatalogAsync(null, 1, null, CancellationToken.None);

        var item = Assert.Single(page.Items);
        Assert.Equal(_productId, item.ProductId);
        Assert.Null(page.NextCursor);
    }

    [Fact]
    public async Task TheCatalogIsOrderedByTurkishAlphabetAcrossPages()
    {
        foreach (var name in new[] { "Dolma", "Çay", "Cacık" })
        {
            await using var insert = _dataSource!.CreateCommand(
                """
                INSERT INTO catalog.products (
                    product_id, sku, name, category_id, tax_profile_id, product_type,
                    stock_mode, active, display_order, current_price)
                VALUES (gen_random_uuid(), @sku, @name, NULL, NULL, 1, 1, true, 0, 1.00);
                """);
            insert.Parameters.AddWithValue("sku", $"TR-{name}");
            insert.Parameters.AddWithValue("name", name);
            await insert.ExecuteNonQueryAsync();
        }

        var names = new List<string>();
        string? cursor = null;
        do
        {
            var page = await _store!.GetCatalogAsync(null, 1, cursor, CancellationToken.None);
            names.AddRange(page.Items.Select(item => item.Name));
            cursor = page.NextCursor;
        }
        while (cursor is not null);

        Assert.Equal(["Cacık", "Çay", "Dolma", "Quantity invariant product"], names);
    }

    private async Task SeedStockMappingAsync(Guid productId, decimal quantityMultiplier, decimal onHand)
    {
        var locationId = Guid.NewGuid();
        var stockItemId = Guid.NewGuid();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        await using var command = _dataSource!.CreateCommand(
            """
            INSERT INTO inventory.stock_locations (id, code, name, location_type)
            VALUES (@location_id, @location_code, 'V1-WTR-054 Test Location', 'Counter');
            INSERT INTO inventory.stock_items (id, code, name, item_type, tracking_unit_code, default_location_id)
            VALUES (@stock_item_id, @stock_item_code, 'V1-WTR-054 Test Stock Item', 'Portion', 'adet', @location_id);
            INSERT INTO inventory.product_stock_mappings (product_id, stock_item_id, quantity_multiplier)
            VALUES (@product_id, @stock_item_id, @quantity_multiplier);
            INSERT INTO inventory.stock_balances (stock_balance_id, stock_item_id, stock_location_id, on_hand_quantity, reserved_quantity, available_quantity)
            VALUES (@balance_id, @stock_item_id, @location_id, @on_hand, 0, @on_hand);
            """);
        command.Parameters.AddWithValue("location_id", locationId);
        command.Parameters.AddWithValue("location_code", "WTR054-" + suffix);
        command.Parameters.AddWithValue("stock_item_id", stockItemId);
        command.Parameters.AddWithValue("stock_item_code", "WTR054-" + suffix);
        command.Parameters.AddWithValue("product_id", productId);
        command.Parameters.AddWithValue("quantity_multiplier", quantityMultiplier);
        command.Parameters.AddWithValue("balance_id", Guid.NewGuid());
        command.Parameters.AddWithValue("on_hand", onHand);
        await command.ExecuteNonQueryAsync();
    }

    private async Task SeedStockMappingWithNoBalanceAsync(Guid productId, decimal quantityMultiplier)
    {
        var locationId = Guid.NewGuid();
        var stockItemId = Guid.NewGuid();
        var suffix = Guid.NewGuid().ToString("N")[..8];
        await using var command = _dataSource!.CreateCommand(
            """
            INSERT INTO inventory.stock_locations (id, code, name, location_type)
            VALUES (@location_id, @location_code, 'V1-RMD-233 Test Location', 'Counter');
            INSERT INTO inventory.stock_items (id, code, name, item_type, tracking_unit_code, default_location_id)
            VALUES (@stock_item_id, @stock_item_code, 'V1-RMD-233 Test Stock Item', 'Portion', 'adet', @location_id);
            INSERT INTO inventory.product_stock_mappings (product_id, stock_item_id, quantity_multiplier)
            VALUES (@product_id, @stock_item_id, @quantity_multiplier);
            """);
        command.Parameters.AddWithValue("location_id", locationId);
        command.Parameters.AddWithValue("location_code", "RMD233-" + suffix);
        command.Parameters.AddWithValue("stock_item_id", stockItemId);
        command.Parameters.AddWithValue("stock_item_code", "RMD233-" + suffix);
        command.Parameters.AddWithValue("product_id", productId);
        command.Parameters.AddWithValue("quantity_multiplier", quantityMultiplier);
        await command.ExecuteNonQueryAsync();
    }

    private async Task SeedCashierSessionAsync(Guid terminalId, string rawToken, string displayName)
    {
        var userId = Guid.NewGuid();
        await using (var userCommand = _dataSource!.CreateCommand(
            """
            INSERT INTO identity.users (user_id, username, password_hash, display_name, active)
            VALUES (@user_id, @username, 'x', @display_name, true);
            """))
        {
            userCommand.Parameters.AddWithValue("user_id", userId);
            userCommand.Parameters.AddWithValue("username", $"cashier-{userId:N}");
            userCommand.Parameters.AddWithValue("display_name", displayName);
            await userCommand.ExecuteNonQueryAsync();
        }

        await using var sessionCommand = _dataSource!.CreateCommand(
            """
            INSERT INTO identity.device_sessions (session_id, user_id, device_id, token_hash, expires_at)
            VALUES (@session_id, @user_id, @device_id, @token_hash, now() + interval '1 hour');
            """);
        sessionCommand.Parameters.AddWithValue("session_id", Guid.NewGuid());
        sessionCommand.Parameters.AddWithValue("user_id", userId);
        sessionCommand.Parameters.AddWithValue("device_id", $"cashier:{terminalId:D}");
        sessionCommand.Parameters.AddWithValue("token_hash", DeviceSessionToken.Hash(rawToken));
        await sessionCommand.ExecuteNonQueryAsync();
    }

    private static async Task<MutationAttempt<T>> CaptureAsync<T>(Func<Task<T>> action)
        where T : class
    {
        try
        {
            return new MutationAttempt<T>(await action(), null);
        }
        catch (Exception exception)
        {
            return new MutationAttempt<T>(null, exception);
        }
    }

    private async Task<(Guid First, Guid Second)> SeedOptionGroupAsync(int minSelections, int maxSelections)
    {
        var groupId = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var suffix = groupId.ToString("N")[..12];
        await using var seed = _dataSource!.CreateCommand(
            """
            INSERT INTO catalog.modifier_groups (modifier_group_id, code, name, selection_type, min_selections, max_selections, active)
            VALUES (@group_id, @code, 'Boy', 1, @min, @max, true);
            INSERT INTO catalog.modifiers (modifier_id, modifier_group_id, code, name, price_delta, active)
            VALUES (@first, @group_id, @code || 'A', 'Büyük boy', 5.00, true),
                   (@second, @group_id, @code || 'B', 'Küçük boy', 0, true);
            INSERT INTO catalog.product_modifier_groups (product_modifier_group_id, product_id, modifier_group_id)
            VALUES (gen_random_uuid(), @product_id, @group_id);
            """);
        seed.Parameters.AddWithValue("group_id", groupId);
        seed.Parameters.AddWithValue("code", "OPT" + suffix);
        seed.Parameters.AddWithValue("min", minSelections);
        seed.Parameters.AddWithValue("max", maxSelections);
        seed.Parameters.AddWithValue("first", first);
        seed.Parameters.AddWithValue("second", second);
        seed.Parameters.AddWithValue("product_id", _productId);
        await seed.ExecuteNonQueryAsync();
        return (first, second);
    }

    private async Task SeedProductAsync(Guid productId)
    {
        await using var command = _dataSource!.CreateCommand(
            """
            INSERT INTO catalog.products (
                product_id, sku, name, category_id, tax_profile_id, product_type,
                stock_mode, active, display_order, current_price)
            VALUES (
                @product_id, @sku, 'Quantity invariant product', NULL, NULL, 1,
                1, true, 0, 1.00);
            """);
        command.Parameters.AddWithValue("product_id", productId);
        command.Parameters.AddWithValue("sku", $"QTY-{productId:N}");
        await command.ExecuteNonQueryAsync();
    }

    private async Task<Guid> SeedTableAsync(string tableNumber, string status, long rowVersion)
    {
        var tableId = Guid.NewGuid();
        await using var command = _dataSource!.CreateCommand(
            """
            INSERT INTO table_mgmt.tables
                (table_id, zone_id, table_number, capacity, active, current_status,
                 current_order_id, current_bill_id, row_version)
            VALUES (@table_id, NULL, @table_number, 2, true, @status, NULL, NULL, @row_version);
            """);
        command.Parameters.AddWithValue("table_id", tableId);
        command.Parameters.AddWithValue("table_number", tableNumber);
        command.Parameters.AddWithValue("status", status);
        command.Parameters.AddWithValue("row_version", rowVersion);
        await command.ExecuteNonQueryAsync();
        return tableId;
    }

    private async Task<T> ScalarAsync<T>(string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = _dataSource!.CreateCommand(sql);
        foreach (var parameter in parameters)
            command.Parameters.AddWithValue(parameter.Name, parameter.Value);
        return (T)(await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException("Scalar returned null."));
    }

    private string CreateConnectionString()
    {
        var uri = new Uri(_database.Url);
        return new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port,
            Database = uri.AbsolutePath.Trim('/'),
            Username = uri.UserInfo,
            Password = _database.PsqlOptions.Password,
        }.ConnectionString;
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "database", "MigrationComposition", "order.json")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new DirectoryNotFoundException("Repository root was not found from the test output directory.");
    }

    private sealed record MutationAttempt<T>(T? Result, Exception? Exception) where T : class;
}
