using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.ApplicationCore.Exceptions;
using Microsoft.eShopWeb.Infrastructure;
using Microsoft.eShopWeb.Infrastructure.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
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
        var reviewedLines = basket.Items.ToDictionary(i => i.Id.ToString(), i => i.Quantity);

        await using (var failingContext = database.CreateContext(new FailBasketDeleteInterceptor()))
        {
            var checkoutService = database.CreateCheckoutService(failingContext);
            await Assert.ThrowsAsync<InjectedCheckoutFailureException>(
                () => checkoutService.CheckoutAsync(basket.Id, reviewedLines, ShipToAddress));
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
            await database.CreateCheckoutService(retryContext).CheckoutAsync(basket.Id, reviewedLines, ShipToAddress);
        }

        await using var verifyContext = database.CreateContext();
        var order = await verifyContext.Orders.Include(o => o.OrderItems).SingleAsync();
        Assert.Equal(2, order.OrderItems.Count);
        Assert.Equal(1, order.OrderItems.Single(i => i.ItemOrdered.CatalogItemId == mugId).Units);
        Assert.Equal(2, order.OrderItems.Single(i => i.ItemOrdered.CatalogItemId == shirtId).Units);
        Assert.False(await verifyContext.Baskets.AnyAsync());
    }

    [Fact]
    public async Task RepeatingCompletedCheckoutOfSameBasketPlacesNoSecondOrder()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 1));
        var reviewedLines = new Dictionary<string, int> { [basket.Items.Single().Id.ToString()] = 1 };

        await using (var firstContext = database.CreateContext())
        {
            await database.CreateCheckoutService(firstContext).CheckoutAsync(basket.Id, reviewedLines, ShipToAddress);
        }

        await using (var repeatContext = database.CreateContext())
        {
            var checkoutService = database.CreateCheckoutService(repeatContext);
            await Assert.ThrowsAsync<BasketNotFoundException>(
                () => checkoutService.CheckoutAsync(basket.Id, reviewedLines, ShipToAddress));
        }

        await using var verifyContext = database.CreateContext();
        Assert.Equal(1, await verifyContext.Orders.CountAsync());
    }

    [Fact]
    public async Task CheckoutPostingZeroForAStoredQuantityKeepsTheQuantityAndPlacesNoOrder()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 3));
        var removeEverything = new Dictionary<string, int> { [basket.Items.Single().Id.ToString()] = 0 };

        await using (var requestContext = database.CreateContext())
        {
            var checkoutService = database.CreateCheckoutService(requestContext);
            await Assert.ThrowsAsync<ReviewedQuantitiesChangedException>(
                () => checkoutService.CheckoutAsync(basket.Id, removeEverything, ShipToAddress));
        }

        await using var verifyContext = database.CreateContext();
        Assert.False(await verifyContext.Orders.AnyAsync());
        var storedBasket = await verifyContext.Baskets.Include(b => b.Items).SingleAsync(b => b.Id == basket.Id);
        Assert.Equal(3, Assert.Single(storedBasket.Items).Quantity);
    }

    [Fact]
    public async Task CheckoutOfABasketHoldingOnlyAZeroQuantityLineRemovesItAndReportsEmptyBasket()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 0));
        var reviewedLines = new Dictionary<string, int> { [basket.Items.Single().Id.ToString()] = 0 };

        await using (var requestContext = database.CreateContext())
        {
            var checkoutService = database.CreateCheckoutService(requestContext);
            await Assert.ThrowsAsync<EmptyBasketOnCheckoutException>(
                () => checkoutService.CheckoutAsync(basket.Id, reviewedLines, ShipToAddress));
        }

        await using var verifyContext = database.CreateContext();
        Assert.False(await verifyContext.Orders.AnyAsync());
        var storedBasket = await verifyContext.Baskets.Include(b => b.Items).SingleAsync(b => b.Id == basket.Id);
        Assert.Empty(storedBasket.Items);
    }

    [Fact]
    public async Task InMemoryCheckoutDoesNotKeepAnOrderWhenBasketDeleteFails()
    {
        // The app's own UseOnlyInMemoryDatabase registration, with the basket delete set to fail.
        var configuration = new Mock<IConfiguration>();
        configuration.Setup(c => c["UseOnlyInMemoryDatabase"]).Returns("true");
        var services = new ServiceCollection();
        Dependencies.ConfigureServices(configuration.Object, services);
        services.ConfigureDbContext<CatalogContext>(options => options.AddInterceptors(new FailBasketDeleteInterceptor()));
        await using var provider = services.BuildServiceProvider();

        const string inMemoryBuyerId = "in-memory-failure-buyer";
        int basketId;
        int lineId;
        await using (var seedScope = provider.CreateAsyncScope())
        {
            var seedContext = seedScope.ServiceProvider.GetRequiredService<CatalogContext>();
            var basket = new Basket(inMemoryBuyerId);
            basket.AddItem(catalogItemId: 1, unitPrice: 8.50m, quantity: 1);
            seedContext.Baskets.Add(basket);
            await seedContext.SaveChangesAsync();
            basketId = basket.Id;
            lineId = basket.Items.Single().Id;
        }

        await using (var requestScope = provider.CreateAsyncScope())
        {
            var checkoutService = SqliteCheckoutDatabase.CreateCheckoutServiceOn(
                requestScope.ServiceProvider.GetRequiredService<CatalogContext>());
            await Assert.ThrowsAsync<TransactionsNotSupportedException>(() => checkoutService.CheckoutAsync(basketId,
                new Dictionary<string, int> { [lineId.ToString()] = 5 }, ShipToAddress));
        }

        await using var verifyScope = provider.CreateAsyncScope();
        var verifyContext = verifyScope.ServiceProvider.GetRequiredService<CatalogContext>();
        Assert.False(await verifyContext.Orders.AnyAsync(o => o.BuyerId == inMemoryBuyerId));
        var storedBasket = await verifyContext.Baskets.Include(b => b.Items).SingleAsync(b => b.Id == basketId);
        Assert.Equal(1, storedBasket.Items.Single().Quantity);
    }
}
