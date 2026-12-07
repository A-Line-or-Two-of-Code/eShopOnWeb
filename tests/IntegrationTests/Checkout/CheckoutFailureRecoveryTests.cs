using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.ApplicationCore.Exceptions;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Checkout;

public class CheckoutFailureRecoveryTests
{
    private const string BuyerId = "failure-recovery-buyer";
    private static readonly Address ShipToAddress = new("123 Main St.", "Kent", "OH", "United States", "44240");

    [Fact]
    public async Task FailedBasketDeleteKeepsOriginalBasketAndRetryPlacesOneOrder()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var shirtId = database.SeedCatalogItem("Shirt", 19.49m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 1), (shirtId, 19.49m, 2));
        var shirtLineId = basket.Items.Single(i => i.CatalogItemId == shirtId).Id;
        var removeShirt = new Dictionary<string, int> { [shirtLineId.ToString()] = 0 };

        await using (var failingContext = database.CreateContext(new FailBasketDeleteInterceptor()))
        {
            var checkoutService = database.CreateCheckoutService(failingContext);
            await Assert.ThrowsAsync<InjectedCheckoutFailureException>(
                () => checkoutService.CheckoutAsync(basket.Id, removeShirt, ShipToAddress));
        }

        await using (var afterFailureContext = database.CreateContext())
        {
            Assert.False(await afterFailureContext.Orders.AnyAsync());
            var storedBasket = await afterFailureContext.Baskets.Include(b => b.Items).SingleAsync(b => b.Id == basket.Id);
            Assert.Equal(2, storedBasket.Items.Count);
            Assert.Equal(1, storedBasket.Items.Single(i => i.CatalogItemId == mugId).Quantity);
            Assert.Equal(2, storedBasket.Items.Single(i => i.CatalogItemId == shirtId).Quantity);
        }

        await using (var retryContext = database.CreateContext())
        {
            await database.CreateCheckoutService(retryContext).CheckoutAsync(basket.Id, removeShirt, ShipToAddress);
        }

        await using var verifyContext = database.CreateContext();
        var order = await verifyContext.Orders.Include(o => o.OrderItems).SingleAsync();
        var orderedLine = Assert.Single(order.OrderItems);
        Assert.Equal(mugId, orderedLine.ItemOrdered.CatalogItemId);
        Assert.False(await verifyContext.Baskets.AnyAsync());
    }

    [Fact]
    public async Task RepeatingCompletedCheckoutOfSameBasketPlacesNoSecondOrder()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 1));
        var noChanges = new Dictionary<string, int>();

        await using (var firstContext = database.CreateContext())
        {
            await database.CreateCheckoutService(firstContext).CheckoutAsync(basket.Id, noChanges, ShipToAddress);
        }

        await using (var repeatContext = database.CreateContext())
        {
            var checkoutService = database.CreateCheckoutService(repeatContext);
            await Assert.ThrowsAsync<BasketNotFoundException>(
                () => checkoutService.CheckoutAsync(basket.Id, noChanges, ShipToAddress));
        }

        await using var verifyContext = database.CreateContext();
        Assert.Equal(1, await verifyContext.Orders.CountAsync());
    }

    [Fact]
    public async Task CheckoutWithEveryLineAtZeroKeepsQuantityChangeAndReportsEmptyBasket()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 3));
        var removeEverything = new Dictionary<string, int> { [basket.Items.Single().Id.ToString()] = 0 };

        await using (var requestContext = database.CreateContext())
        {
            var checkoutService = database.CreateCheckoutService(requestContext);
            await Assert.ThrowsAsync<EmptyBasketOnCheckoutException>(
                () => checkoutService.CheckoutAsync(basket.Id, removeEverything, ShipToAddress));
        }

        await using var verifyContext = database.CreateContext();
        Assert.False(await verifyContext.Orders.AnyAsync());
        var storedBasket = await verifyContext.Baskets.Include(b => b.Items).SingleAsync(b => b.Id == basket.Id);
        Assert.Empty(storedBasket.Items);
    }
}
