using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.ApplicationCore.Exceptions;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.Infrastructure.Data;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Microsoft.eShopWeb.FunctionalTests.Web.Pages.Basket;

[Collection("Sequential")]
public class CheckoutConflictTest : IClassFixture<TestApplication>
{
    private const string DemoUserEmail = "demouser@microsoft.com";
    private const string DemoUserPassword = "Pass@word1";
    // The URL that the /Basket/Index page is routed to.
    private const string BasketIndexPath = "/Basket";

    private readonly TestApplication _factory;

    public CheckoutConflictTest(TestApplication factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PostingTheFormOfAFinishedCheckoutLeavesTheNewBasketAlone()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = true });
        await SignInAsync(client);
        await AddCatalogItemToBasketAsync(client, catalogItemId: 2);

        var firstCheckoutForm = await GetCheckoutFormAsync(client);
        var firstResponse = await client.PostAsync("/basket/checkout", new FormUrlEncodedContent(firstCheckoutForm));
        Assert.Contains("/Basket/Success", firstResponse.RequestMessage!.RequestUri!.ToString());

        await AddCatalogItemToBasketAsync(client, catalogItemId: 3);
        var ordersBeforeRepost = CountOrdersForDemoUser();

        var repostResponse = await client.PostAsync("/basket/checkout", new FormUrlEncodedContent(firstCheckoutForm));

        Assert.Equal(BasketIndexPath, repostResponse.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Equal(ordersBeforeRepost, CountOrdersForDemoUser());
        Assert.Contains(GetDemoUserBasketCatalogItemIds(), id => id == 3);
    }

    [Fact]
    public async Task PostingAnUnboundFormOfAFinishedCheckoutLeavesTheNewBasketAlone()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = true });
        await SignInAsync(client);
        await AddCatalogItemToBasketAsync(client, catalogItemId: 2);

        var firstCheckoutPage = await client.GetStringAsync("/Basket/Checkout");
        var firstForm = BuildUnboundCheckoutForm(WebPageHelpers.GetRequestVerificationToken(firstCheckoutPage),
            WebPageHelpers.GetCheckoutLineFields(firstCheckoutPage));
        var firstResponse = await client.PostAsync("/basket/checkout", new FormUrlEncodedContent(firstForm));
        Assert.Contains("/Basket/Success", firstResponse.RequestMessage!.RequestUri!.ToString());

        await AddCatalogItemToBasketAsync(client, catalogItemId: 3);
        var ordersBeforeRepost = CountOrdersForDemoUser();

        var repostResponse = await client.PostAsync("/basket/checkout", new FormUrlEncodedContent(firstForm));

        Assert.Equal(BasketIndexPath, repostResponse.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Equal(ordersBeforeRepost, CountOrdersForDemoUser());
        Assert.Contains(GetDemoUserBasketCatalogItemIds(), id => id == 3);
    }

    [Fact]
    public async Task CheckoutPostedWithATokenFromAnotherPagePlacesNoOrder()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = true });
        await SignInAsync(client);
        await AddCatalogItemToBasketAsync(client, catalogItemId: 3);
        var ordersBeforePost = CountOrdersForDemoUser();
        var homePageToken = WebPageHelpers.GetRequestVerificationToken(await client.GetStringAsync("/"));

        var handBuiltLine = new List<KeyValuePair<string, string>> { new("Items[0].Id", "2"), new("Items[0].Quantity", "1") };
        var response = await client.PostAsync("/basket/checkout", new FormUrlEncodedContent(BuildUnboundCheckoutForm(homePageToken, handBuiltLine)));

        Assert.Equal(BasketIndexPath, response.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Equal(ordersBeforePost, CountOrdersForDemoUser());
        Assert.Contains(GetDemoUserBasketCatalogItemIds(), id => id == 3);
    }

    /// <summary>A checkout post built by hand, with no basket field, as older clients sent it.</summary>
    private static List<KeyValuePair<string, string>> BuildUnboundCheckoutForm(string token,
        IEnumerable<KeyValuePair<string, string>> lineFields) =>
    [
        .. lineFields,
        new(WebPageHelpers.TokenTag, token)
    ];

    [Fact]
    public async Task CheckoutFormReviewedBeforeAnotherTabRaisedAQuantityGoesBackToReviewAndKeepsTheRaise()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = true });
        await SignInAsync(client);
        await AddCatalogItemToBasketAsync(client, catalogItemId: 2);

        var staleCheckoutForm = await GetCheckoutFormAsync(client);
        var raisedQuantity = RaiseDemoUserBasketQuantities();
        var ordersBeforePost = CountOrdersForDemoUser();

        var staleResponse = await client.PostAsync("/basket/checkout", new FormUrlEncodedContent(staleCheckoutForm));

        Assert.Equal(BasketIndexPath, staleResponse.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Equal(ordersBeforePost, CountOrdersForDemoUser());
        Assert.All(GetDemoUserBasketQuantities(), quantity => Assert.Equal(raisedQuantity, quantity));

        var reviewedResponse = await client.PostAsync("/basket/checkout", new FormUrlEncodedContent(await GetCheckoutFormAsync(client)));

        Assert.Contains("/Basket/Success", reviewedResponse.RequestMessage!.RequestUri!.ToString());
        Assert.Equal(ordersBeforePost + 1, CountOrdersForDemoUser());
    }

    [Fact]
    public async Task CheckoutOfABasketAlreadyCheckedOutRedirectsToTheBasketPage()
    {
        var factory = _factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.AddScoped<ICheckoutService, BasketAlreadyCheckedOutCheckoutService>()));
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = true });
        await SignInAsync(client);
        await AddCatalogItemToBasketAsync(client, catalogItemId: 2);

        var checkoutForm = await GetCheckoutFormAsync(client);
        var response = await client.PostAsync("/basket/checkout", new FormUrlEncodedContent(checkoutForm));
        var body = await response.Content.ReadAsStringAsync();

        response.EnsureSuccessStatusCode();
        Assert.Equal(BasketIndexPath, response.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.DoesNotContain(BasketAlreadyCheckedOutCheckoutService.MissingBasketMessage, body);
    }

    private static async Task SignInAsync(HttpClient client)
    {
        var loginPage = await client.GetStringAsync("/Identity/Account/Login");
        var loginForm = new List<KeyValuePair<string, string>>
        {
            new("email", DemoUserEmail),
            new("password", DemoUserPassword),
            new(WebPageHelpers.TokenTag, WebPageHelpers.GetRequestVerificationToken(loginPage))
        };
        var response = await client.PostAsync("/Identity/Account/Login", new FormUrlEncodedContent(loginForm));
        response.EnsureSuccessStatusCode();
    }

    private static async Task AddCatalogItemToBasketAsync(HttpClient client, int catalogItemId)
    {
        var homePage = await client.GetStringAsync("/");
        var addItemForm = new List<KeyValuePair<string, string>>
        {
            new("id", catalogItemId.ToString()),
            new("name", "item"),
            new("price", "1.00"),
            new(WebPageHelpers.TokenTag, WebPageHelpers.GetRequestVerificationToken(homePage))
        };
        var response = await client.PostAsync("/basket/index", new FormUrlEncodedContent(addItemForm));
        response.EnsureSuccessStatusCode();
    }

    /// <summary>Reads every hidden field the checkout page posts, as a browser would submit it.</summary>
    private static async Task<List<KeyValuePair<string, string>>> GetCheckoutFormAsync(HttpClient client)
    {
        var checkoutPage = await client.GetStringAsync("/Basket/Checkout");
        var fields = WebPageHelpers.GetCheckoutLineFields(checkoutPage);
        Assert.NotEmpty(fields);
        fields.Add(new(WebPageHelpers.TokenTag, WebPageHelpers.GetRequestVerificationToken(checkoutPage)));
        return fields;
    }

    private int CountOrdersForDemoUser()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<CatalogContext>();
        return context.Orders.Count(order => order.BuyerId == DemoUserEmail);
    }

    /// <summary>
    /// Sets every line of the demo user's basket to one quantity above the largest stored one,
    /// as another tab editing the basket would, and returns that quantity.
    /// </summary>
    private int RaiseDemoUserBasketQuantities()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<CatalogContext>();
        var lines = context.Baskets
            .Include(basket => basket.Items)
            .Where(basket => basket.BuyerId == DemoUserEmail)
            .SelectMany(basket => basket.Items)
            .ToList();
        var raisedQuantity = lines.Max(line => line.Quantity) + 1;
        foreach (var line in lines)
        {
            line.SetQuantity(raisedQuantity);
        }
        context.SaveChanges();
        return raisedQuantity;
    }

    private List<int> GetDemoUserBasketQuantities()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<CatalogContext>();
        return context.Baskets
            .Include(basket => basket.Items)
            .Where(basket => basket.BuyerId == DemoUserEmail)
            .SelectMany(basket => basket.Items.Select(item => item.Quantity))
            .ToList();
    }

    private List<int> GetDemoUserBasketCatalogItemIds()
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<CatalogContext>();
        return context.Baskets
            .Include(basket => basket.Items)
            .Where(basket => basket.BuyerId == DemoUserEmail)
            .SelectMany(basket => basket.Items.Select(item => item.CatalogItemId))
            .ToList();
    }

    private sealed class BasketAlreadyCheckedOutCheckoutService : ICheckoutService
    {
        public const string MissingBasketMessage = "No basket found with id";

        public Task CheckoutAsync(int basketId,
            Dictionary<string, int> quantities,
            Address shipToAddress,
            CancellationToken cancellationToken = default)
        {
            throw new BasketNotFoundException(basketId);
        }
    }
}
