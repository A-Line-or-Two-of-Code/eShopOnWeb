using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Checkout;

/// <summary>
/// Checks the comparison against stored line ids, which only a saved basket has.
/// </summary>
public class BasketReviewedLinesTests
{
    private const string BuyerId = "reviewed-lines-buyer";

    [Fact]
    public async Task ReviewedLinesWithStoredQuantitiesMatch()
    {
        var (basket, mugLine, shirtLine) = await SeedMugAndShirtBasketAsync();

        Assert.False(basket.HasLinesOtherThan(Reviewed((mugLine, 1), (shirtLine, 2))));
    }

    [Fact]
    public async Task EmptyReviewOfBasketWithLinesDiffers()
    {
        var (basket, _, _) = await SeedMugAndShirtBasketAsync();

        Assert.True(basket.HasLinesOtherThan(new Dictionary<string, int>()));
    }

    [Fact]
    public async Task ChangedQuantityDiffers()
    {
        var (basket, mugLine, shirtLine) = await SeedMugAndShirtBasketAsync();

        Assert.True(basket.HasLinesOtherThan(Reviewed((mugLine, 4), (shirtLine, 2))));
    }

    [Fact]
    public async Task ReviewedZeroAgainstStoredQuantityDiffers()
    {
        var (basket, mugLine, shirtLine) = await SeedMugAndShirtBasketAsync();

        Assert.True(basket.HasLinesOtherThan(Reviewed((mugLine, 0), (shirtLine, 2))));
    }

    [Fact]
    public async Task StoredLineMissingFromReviewDiffers()
    {
        var (basket, mugLine, _) = await SeedMugAndShirtBasketAsync();

        Assert.True(basket.HasLinesOtherThan(Reviewed((mugLine, 1))));
    }

    [Fact]
    public async Task ReviewedLineIdWithNoStoredLineDiffers()
    {
        var (basket, mugLine, shirtLine) = await SeedMugAndShirtBasketAsync();
        var reviewed = new Dictionary<string, int>(Reviewed((mugLine, 1), (shirtLine, 2))) { ["999999"] = 1 };

        Assert.True(basket.HasLinesOtherThan(reviewed));
    }

    [Fact]
    public async Task MalformedReviewedLineIdDiffers()
    {
        var (basket, mugLine, shirtLine) = await SeedMugAndShirtBasketAsync();
        var reviewed = new Dictionary<string, int>(Reviewed((mugLine, 1), (shirtLine, 2))) { ["abc"] = 1 };

        Assert.True(basket.HasLinesOtherThan(reviewed));
    }

    [Fact]
    public async Task EmptyReviewOfBasketWithNoLinesMatches()
    {
        using var database = new SqliteCheckoutDatabase();
        var basket = await database.SeedBasketAsync(BuyerId);

        Assert.False(basket.HasLinesOtherThan(new Dictionary<string, int>()));
    }

    private static async Task<(Basket Basket, BasketItem MugLine, BasketItem ShirtLine)> SeedMugAndShirtBasketAsync()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var shirtId = database.SeedCatalogItem("Shirt", 19.49m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 1), (shirtId, 19.49m, 2));
        return (basket,
            basket.Items.Single(item => item.CatalogItemId == mugId),
            basket.Items.Single(item => item.CatalogItemId == shirtId));
    }

    private static Dictionary<string, int> Reviewed(params (BasketItem Line, int Quantity)[] lines) =>
        lines.ToDictionary(line => line.Line.Id.ToString(), line => line.Quantity);
}
