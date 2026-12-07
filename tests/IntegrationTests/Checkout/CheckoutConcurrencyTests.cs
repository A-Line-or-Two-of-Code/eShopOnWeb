#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.ApplicationCore.Exceptions;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.ApplicationCore.Services;
using Microsoft.eShopWeb.ApplicationCore.Specifications;
using Microsoft.eShopWeb.Infrastructure.Data;
using Moq;
using Xunit;
using Xunit.Abstractions;

namespace Microsoft.eShopWeb.IntegrationTests.Checkout;

public class CheckoutConcurrencyTests
{
    private const string BuyerId = "concurrent-checkout-buyer";
    private const int OverlapRepetitions = 10;
    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(20);
    private static readonly Address ShipToAddress = new("123 Main St.", "Kent", "OH", "United States", "44240");

    private readonly ITestOutputHelper _output;

    public CheckoutConcurrencyTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task OverlappingCheckoutsOfOneBasketPlaceExactlyOneOrder()
    {
        for (var run = 1; run <= OverlapRepetitions; run++)
        {
            using var database = new SqliteCheckoutDatabase();
            var mugId = database.SeedCatalogItem("Mug", 8.50m);
            var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 1));
            var started = new[]
            {
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
                new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            };

            // Each request, once it has inserted its order, waits until the other one has begun
            // its own transaction. So the two always overlap, and a wait that times out fails
            // the holding request, and with it the test.
            Task<Exception?> CheckoutAsRequest(int self) => TryCheckoutAsync(database, basket,
                new SignalOnTransactionStartInterceptor(started[self]),
                new HoldAfterOrderInsertInterceptor(() => started[1 - self].Task.WaitAsync(SignalTimeout)));

            var outcomes = await Task.WhenAll(Task.Run(() => CheckoutAsRequest(0)), Task.Run(() => CheckoutAsRequest(1)));

            Assert.All(started, signal => Assert.True(signal.Task.IsCompletedSuccessfully));
            await using var verifyContext = database.CreateContext();
            Assert.Equal(1, await verifyContext.Orders.CountAsync());
            Assert.False(await verifyContext.Baskets.AnyAsync());
            Assert.Single(outcomes, outcome => outcome is null);
            Assert.Single(outcomes, outcome => outcome is BasketNotFoundException);
        }
    }

    [Fact]
    public async Task DeleteThatFindsBasketAlreadyRemovedRollsBackTheOrder()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 2));

        var outcome = await TryCheckoutAsync(database, basket, new RemoveBasketBeforeDeleteInterceptor());

        Assert.IsType<BasketNotFoundException>(outcome);
        await using var verifyContext = database.CreateContext();
        Assert.False(await verifyContext.Orders.AnyAsync());
        var storedBasket = await verifyContext.Baskets.Include(b => b.Items).SingleAsync(b => b.Id == basket.Id);
        var line = Assert.Single(storedBasket.Items);
        Assert.Equal(2, line.Quantity);
    }

    [Fact]
    public async Task ItemAddedWhileCheckoutIsHeldIsOrderedOrRejected()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var shirtId = database.SeedCatalogItem("Shirt", 19.49m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 1));

        var checkoutHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var addReachedItsWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Checkout stays held after its order insert until the add has read the basket and
        // started its save; a wait that times out fails the checkout, and with it the test.
        var holdCheckout = new HoldAfterOrderInsertInterceptor(() =>
        {
            checkoutHeld.TrySetResult();
            return addReachedItsWrite.Task.WaitAsync(SignalTimeout);
        });

        var checkout = Task.Run(() => TryCheckoutAsync(database, basket, holdCheckout));
        await checkoutHeld.Task.WaitAsync(SignalTimeout);
        var addFailure = await Task.Run(() => TryAddItemAsync(database, shirtId, new SignalOnFirstSaveInterceptor(addReachedItsWrite)));

        Assert.Null(await checkout);
        // The add read the basket that checkout then removed, so its save must fail rather
        // than report success for an item that is neither ordered nor kept.
        _output.WriteLine($"The add failed with {addFailure?.GetType().Name ?? "no exception"}: {addFailure?.Message}");
        Assert.IsAssignableFrom<DbUpdateException>(addFailure);

        await using var verifyContext = database.CreateContext();
        var order = await verifyContext.Orders.Include(o => o.OrderItems).SingleAsync();
        Assert.Equal(mugId, Assert.Single(order.OrderItems).ItemOrdered.CatalogItemId);
        Assert.False(await verifyContext.BasketItems.AnyAsync(i => i.CatalogItemId == shirtId));
        Assert.False(await verifyContext.Baskets.AnyAsync());
    }

    [Fact]
    public async Task CheckoutOfTrackedBasketIncludesCommittedQuantityIncrease()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 1));

        await using var checkoutContext = database.CreateContext();
        // The checkout page loads the basket into the request's context before checkout runs.
        await new EfRepository<Basket>(checkoutContext).FirstOrDefaultAsync(new BasketWithItemsSpecification(basket.Id));

        await using (var otherTabContext = database.CreateContext())
        {
            var line = await otherTabContext.BasketItems.SingleAsync();
            line.SetQuantity(4);
            await otherTabContext.SaveChangesAsync();
        }

        // The buyer reviews the basket after the other tab's change, so the form shows 4.
        var reviewedAfterIncrease = new Dictionary<string, int> { [basket.Items.Single().Id.ToString()] = 4 };
        await database.CreateCheckoutService(checkoutContext).CheckoutAsync(basket.Id, reviewedAfterIncrease, ShipToAddress);

        await using var verifyContext = database.CreateContext();
        var order = await verifyContext.Orders.Include(o => o.OrderItems).SingleAsync();
        Assert.Equal(4, Assert.Single(order.OrderItems).Units);
        Assert.False(await verifyContext.Baskets.AnyAsync());
    }

    /// <summary>Checks out the seeded basket, posting its lines as the checkout page shows them.</summary>
    private static async Task<Exception?> TryCheckoutAsync(SqliteCheckoutDatabase database, Basket basket, params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors)
    {
        await using var context = database.CreateContext(interceptors);
        try
        {
            var reviewedLines = basket.Items.ToDictionary(item => item.Id.ToString(), item => item.Quantity);
            await database.CreateCheckoutService(context).CheckoutAsync(basket.Id, reviewedLines, ShipToAddress);
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private static async Task<Exception?> TryAddItemAsync(SqliteCheckoutDatabase database, int catalogItemId, params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors)
    {
        await using var context = database.CreateContext(interceptors);
        var basketService = new BasketService(new EfRepository<Basket>(context), new Mock<IAppLogger<BasketService>>().Object);
        try
        {
            await basketService.AddItemToBasket(BuyerId, catalogItemId, 19.49m);
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }
}
