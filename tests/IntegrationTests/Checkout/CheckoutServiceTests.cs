using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Checkout;

public class CheckoutServiceTests
{
    private const string BuyerId = "checkout-buyer";
    private static readonly Address ShipToAddress = new("123 Main St.", "Kent", "OH", "United States", "44240");

    [Fact]
    public async Task CheckoutAppliesPostedQuantitiesPlacesOneOrderAndRemovesBasket()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var shirtId = database.SeedCatalogItem("Shirt", 19.49m);

        int basketId;
        int shirtLineId;
        using (var seedContext = database.CreateContext())
        {
            var basket = new Basket(BuyerId);
            basket.AddItem(mugId, 8.50m, 1);
            basket.AddItem(shirtId, 19.49m, 2);
            seedContext.Baskets.Add(basket);
            await seedContext.SaveChangesAsync();
            basketId = basket.Id;
            shirtLineId = basket.Items.Single(i => i.CatalogItemId == shirtId).Id;
        }

        await using (var requestContext = database.CreateContext())
        {
            var checkoutService = database.CreateCheckoutService(requestContext);
            var postedQuantities = new Dictionary<string, int> { [shirtLineId.ToString()] = 5 };

            await checkoutService.CheckoutAsync(basketId, postedQuantities, ShipToAddress);
        }

        await using var verifyContext = database.CreateContext();
        var orders = await verifyContext.Orders.Include(o => o.OrderItems).ToListAsync();
        var order = Assert.Single(orders);
        Assert.Equal(BuyerId, order.BuyerId);
        Assert.Equal(2, order.OrderItems.Count);
        Assert.Equal(1, order.OrderItems.Single(i => i.ItemOrdered.CatalogItemId == mugId).Units);
        Assert.Equal(5, order.OrderItems.Single(i => i.ItemOrdered.CatalogItemId == shirtId).Units);
        Assert.False(await verifyContext.Baskets.AnyAsync(b => b.Id == basketId));
        Assert.False(await verifyContext.BasketItems.AnyAsync());
    }
}
