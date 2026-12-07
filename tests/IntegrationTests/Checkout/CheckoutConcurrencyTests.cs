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
using Microsoft.eShopWeb.Infrastructure.Data;
using Moq;
using Xunit;
using Xunit.Abstractions;

namespace Microsoft.eShopWeb.IntegrationTests.Checkout;

public class CheckoutConcurrencyTests
{
    private const string BuyerId = "concurrent-checkout-buyer";
    private const int OverlapRepetitions = 10;
    private static readonly TimeSpan HoldTimeout = TimeSpan.FromSeconds(2);
    private static readonly Address ShipToAddress = new("123 Main St.", "Kent", "OH", "United States", "44240");
    private static readonly Dictionary<string, int> NoQuantityChanges = new();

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
            var rendezvous = new CheckoutRendezvous(participants: 2, HoldTimeout);

            var outcomes = await Task.WhenAll(
                Task.Run(() => TryCheckoutAsync(database, basket.Id, new HoldAfterOrderInsertInterceptor(rendezvous.ArriveAndWaitAsync))),
                Task.Run(() => TryCheckoutAsync(database, basket.Id, new HoldAfterOrderInsertInterceptor(rendezvous.ArriveAndWaitAsync))));

            // When both requests reached the point after their order insert, they overlapped.
            // Otherwise the database made the second request wait until the first one finished.
            _output.WriteLine(rendezvous.AllArrived
                ? $"Run {run}: both checkouts inserted an order before either deleted the basket."
                : $"Run {run}: the second checkout waited for the first to commit.");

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

        var outcome = await TryCheckoutAsync(database, basket.Id, new RemoveBasketBeforeDeleteInterceptor());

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

        var addFinished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checkoutHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holdCheckout = new HoldAfterOrderInsertInterceptor(async () =>
        {
            checkoutHeld.TrySetResult();
            await Task.WhenAny(addFinished.Task, Task.Delay(HoldTimeout));
        });

        var checkout = Task.Run(() => TryCheckoutAsync(database, basket.Id, holdCheckout));
        await checkoutHeld.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var addItem = Task.Run(() => TryAddItemAsync(database, shirtId));
        _ = addItem.ContinueWith(_ => addFinished.TrySetResult(), TaskScheduler.Default);

        Assert.Null(await checkout);
        var addFailure = await addItem;

        await using var verifyContext = database.CreateContext();
        var order = await verifyContext.Orders.Include(o => o.OrderItems).SingleAsync();
        var shirtOrdered = order.OrderItems.Any(i => i.ItemOrdered.CatalogItemId == shirtId);
        var shirtInABasket = await verifyContext.BasketItems.AnyAsync(i => i.CatalogItemId == shirtId);
        _output.WriteLine(shirtOrdered
            ? "The added item was included in the order."
            : $"The add failed with {addFailure?.GetType().Name ?? "no exception"}.");
        // The defect is an add that reports success while its item ends up nowhere.
        Assert.True(shirtOrdered || shirtInABasket || addFailure is not null,
            "The item added during checkout was reported as added but was neither ordered nor kept.");
    }

    private static async Task<Exception?> TryCheckoutAsync(SqliteCheckoutDatabase database, int basketId, params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] interceptors)
    {
        await using var context = database.CreateContext(interceptors);
        try
        {
            await database.CreateCheckoutService(context).CheckoutAsync(basketId, NoQuantityChanges, ShipToAddress);
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private static async Task<Exception?> TryAddItemAsync(SqliteCheckoutDatabase database, int catalogItemId)
    {
        await using var context = database.CreateContext();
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
