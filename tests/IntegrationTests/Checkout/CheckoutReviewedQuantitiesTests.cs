#nullable enable

using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.ApplicationCore.Exceptions;
using Microsoft.eShopWeb.Infrastructure.Data;
using Microsoft.eShopWeb.ApplicationCore.Specifications;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Checkout;

/// <summary>
/// Checkout compares the lines the buyer reviewed with the basket as it stands once checkout has
/// locked it. Any difference places no order and leaves the committed basket as it was.
/// </summary>
public class CheckoutReviewedQuantitiesTests
{
    private const string BuyerId = "reviewed-quantities-buyer";
    private static readonly Address ShipToAddress = new("123 Main St.", "Kent", "OH", "United States", "44240");

    [Fact]
    public async Task StaleFormQuantityAfterAnotherTabRaisedItPlacesNoOrderAndKeepsTheRaisedQuantity()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 1));
        var mugLineId = basket.Items.Single().Id.ToString();

        await using var checkoutContext = database.CreateContext();
        // The checkout page loads the basket into the request's context before checkout runs.
        await new EfRepository<Basket>(checkoutContext).FirstOrDefaultAsync(new BasketWithItemsSpecification(basket.Id));
        await SetStoredQuantityAsync(database, quantity: 4);

        var checkoutService = database.CreateCheckoutService(checkoutContext);
        await Assert.ThrowsAsync<ReviewedQuantitiesChangedException>(() => checkoutService.CheckoutAsync(basket.Id,
            new Dictionary<string, int> { [mugLineId] = 1 }, ShipToAddress));

        await using var verifyContext = database.CreateContext();
        Assert.False(await verifyContext.Orders.AnyAsync());
        var storedBasket = await verifyContext.Baskets.Include(b => b.Items).SingleAsync(b => b.Id == basket.Id);
        Assert.Equal(4, Assert.Single(storedBasket.Items).Quantity);
    }

    [Fact]
    public async Task RepostingAStaleFormNeverOrdersAndReviewingAgainOrdersTheCommittedQuantityOnce()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 1));
        var mugLineId = basket.Items.Single().Id.ToString();
        await SetStoredQuantityAsync(database, quantity: 4);
        var staleForm = new Dictionary<string, int> { [mugLineId] = 1 };

        for (var attempt = 0; attempt < 2; attempt++)
        {
            await using var staleContext = database.CreateContext();
            await Assert.ThrowsAsync<ReviewedQuantitiesChangedException>(
                () => database.CreateCheckoutService(staleContext).CheckoutAsync(basket.Id, staleForm, ShipToAddress));
        }

        await using (var reviewedContext = database.CreateContext())
        {
            await database.CreateCheckoutService(reviewedContext).CheckoutAsync(basket.Id,
                new Dictionary<string, int> { [mugLineId] = 4 }, ShipToAddress);
        }

        await using var verifyContext = database.CreateContext();
        var order = await verifyContext.Orders.Include(o => o.OrderItems).SingleAsync();
        Assert.Equal(4, Assert.Single(order.OrderItems).Units);
        Assert.False(await verifyContext.Baskets.AnyAsync());
    }

    [Fact]
    public async Task ReviewedLineRemovedInAnotherTabPlacesNoOrderAndKeepsTheOtherLine()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var shirtId = database.SeedCatalogItem("Shirt", 19.49m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 1), (shirtId, 19.49m, 2));
        var reviewedLines = basket.Items.ToDictionary(i => i.Id.ToString(), i => i.Quantity);

        await using (var otherTabContext = database.CreateContext())
        {
            otherTabContext.BasketItems.Remove(await otherTabContext.BasketItems.SingleAsync(i => i.CatalogItemId == mugId));
            await otherTabContext.SaveChangesAsync();
        }

        await using (var checkoutContext = database.CreateContext())
        {
            await Assert.ThrowsAsync<ReviewedQuantitiesChangedException>(() =>
                database.CreateCheckoutService(checkoutContext).CheckoutAsync(basket.Id, reviewedLines, ShipToAddress));
        }

        await using var verifyContext = database.CreateContext();
        Assert.False(await verifyContext.Orders.AnyAsync());
        var storedBasket = await verifyContext.Baskets.Include(b => b.Items).SingleAsync(b => b.Id == basket.Id);
        var shirtLine = Assert.Single(storedBasket.Items);
        Assert.Equal(shirtId, shirtLine.CatalogItemId);
        Assert.Equal(2, shirtLine.Quantity);
    }

    [Fact]
    public async Task LineAddedInAnotherTabAfterReviewPlacesNoOrderAndKeepsBothLines()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var shirtId = database.SeedCatalogItem("Shirt", 19.49m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 1));
        var reviewedLines = basket.Items.ToDictionary(i => i.Id.ToString(), i => i.Quantity);

        await using (var otherTabContext = database.CreateContext())
        {
            var storedBasket = await otherTabContext.Baskets.Include(b => b.Items).SingleAsync(b => b.Id == basket.Id);
            storedBasket.AddItem(shirtId, 19.49m, 1);
            await otherTabContext.SaveChangesAsync();
        }

        await using (var checkoutContext = database.CreateContext())
        {
            await Assert.ThrowsAsync<ReviewedQuantitiesChangedException>(() =>
                database.CreateCheckoutService(checkoutContext).CheckoutAsync(basket.Id, reviewedLines, ShipToAddress));
        }

        await using var verifyContext = database.CreateContext();
        Assert.False(await verifyContext.Orders.AnyAsync());
        Assert.Equal(2, await verifyContext.BasketItems.CountAsync(i => i.BasketId == basket.Id));
    }

    [Fact]
    public async Task EmptyPostForABasketWithLinesPlacesNoOrder()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 1));

        await using (var checkoutContext = database.CreateContext())
        {
            await Assert.ThrowsAsync<ReviewedQuantitiesChangedException>(() => database.CreateCheckoutService(checkoutContext)
                .CheckoutAsync(basket.Id, new Dictionary<string, int>(), ShipToAddress));
        }

        await using var verifyContext = database.CreateContext();
        Assert.False(await verifyContext.Orders.AnyAsync());
        Assert.Equal(1, (await verifyContext.BasketItems.SingleAsync()).Quantity);
    }

    [Fact]
    public async Task CheckoutReadsTheLinesItComparesOnlyAfterWritingTheBasketRow()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 1));
        var commands = new ReviewedQuantitiesCommandRecorder();

        await using (var checkoutContext = database.CreateContext(commands))
        {
            await Assert.ThrowsAsync<ReviewedQuantitiesChangedException>(() => database.CreateCheckoutService(checkoutContext)
                .CheckoutAsync(basket.Id, new Dictionary<string, int> { [basket.Items.Single().Id.ToString()] = 2 }, ShipToAddress));
        }

        var basketRowWrite = commands.Texts.FindIndex(text => text.Contains("UPDATE \"Baskets\""));
        var firstLineRead = commands.Texts.FindIndex(text => text.StartsWith("SELECT") && text.Contains("\"BasketItems\""));
        Assert.True(basketRowWrite >= 0, "Checkout never wrote the basket row.");
        Assert.True(firstLineRead > basketRowWrite,
            $"Checkout read the basket lines (command {firstLineRead}) before writing the basket row (command {basketRowWrite}).");
    }

    private static async Task SetStoredQuantityAsync(SqliteCheckoutDatabase database, int quantity)
    {
        await using var otherTabContext = database.CreateContext();
        var line = await otherTabContext.BasketItems.SingleAsync();
        line.SetQuantity(quantity);
        await otherTabContext.SaveChangesAsync();
    }

    /// <summary>Records the text of every command a context sends, in order.</summary>
    private sealed class ReviewedQuantitiesCommandRecorder : DbCommandInterceptor
    {
        public List<string> Texts { get; } = new();

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Texts.Add(command.CommandText.TrimStart());
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Texts.Add(command.CommandText.TrimStart());
            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}
