using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.eShopWeb.Infrastructure.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace Microsoft.eShopWeb.FunctionalTests.Web.Pages.Basket;

/// <summary>
/// Checkout with the app's own UseOnlyInMemoryDatabase catalog registration, whose database
/// cannot run transactions.
/// </summary>
[Collection("Sequential")]
public class CheckoutInMemoryTest : IClassFixture<CheckoutInMemoryTest.InMemoryCatalogTestApplication>
{
    private const string DemoUserEmail = "demouser@microsoft.com";
    private const string DemoUserPassword = "Pass@word1";
    // The URL that the /Basket/Index page is routed to.
    private const string BasketIndexPath = "/Basket";

    private readonly InMemoryCatalogTestApplication _factory;

    public CheckoutInMemoryTest(InMemoryCatalogTestApplication factory)
    {
        _factory = factory;
    }

    /// <summary>The functional test app with the app's UseOnlyInMemoryDatabase catalog registration.</summary>
    public sealed class InMemoryCatalogTestApplication : TestApplication
    {
        protected override void ConfigureCatalogDatabase(IServiceCollection services)
        {
            services.RemoveAll<DbContextOptions<CatalogContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<CatalogContext>>();
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["UseOnlyInMemoryDatabase"] = "true" })
                .Build();
            Microsoft.eShopWeb.Infrastructure.Dependencies.ConfigureServices(configuration, services);
        }
    }

    [Fact]
    public async Task CheckoutInMemoryPreservesTheEmptyBasketRedirect()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = true });
        await SignInAsync(client);
        await AddCatalogItemToBasketAsync(client, catalogItemId: 2);
        var checkoutPage = await client.GetStringAsync("/Basket/Checkout");
        var ordersBeforePost = CountOrdersForDemoUser();
        RemoveDemoUserBasketItems();

        var response = await client.PostAsync("/basket/checkout", new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
        {
            new(WebPageHelpers.TokenTag, WebPageHelpers.GetRequestVerificationToken(checkoutPage))
        }));

        Assert.Equal(BasketIndexPath, response.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Equal(ordersBeforePost, CountOrdersForDemoUser());
    }

    [Fact]
    public async Task CheckoutInMemoryTellsTheBuyerCheckoutIsUnavailable()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = true });
        await SignInAsync(client);
        await AddCatalogItemToBasketAsync(client, catalogItemId: 2);
        var checkoutPage = await client.GetStringAsync("/Basket/Checkout");
        var ordersBeforePost = CountOrdersForDemoUser();
        var itemsBeforePost = GetDemoUserBasketCatalogItemIds();

        var response = await client.PostAsync("/basket/checkout", new FormUrlEncodedContent(new List<KeyValuePair<string, string>>
        {
            new(WebPageHelpers.TokenTag, WebPageHelpers.GetRequestVerificationToken(checkoutPage))
        }));
        var body = await response.Content.ReadAsStringAsync();

        response.EnsureSuccessStatusCode();
        Assert.Contains("Checkout is not available on this site right now.", body);
        Assert.Equal(ordersBeforePost, CountOrdersForDemoUser());
        Assert.Equal(itemsBeforePost, GetDemoUserBasketCatalogItemIds());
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

    private static CatalogContext CreateCatalogContext(IServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<CatalogContext>();

    private int CountOrdersForDemoUser()
    {
        using var scope = _factory.Services.CreateScope();
        return CreateCatalogContext(scope).Orders.Count(order => order.BuyerId == DemoUserEmail);
    }

    private List<int> GetDemoUserBasketCatalogItemIds()
    {
        using var scope = _factory.Services.CreateScope();
        return CreateCatalogContext(scope).Baskets
            .Include(basket => basket.Items)
            .Where(basket => basket.BuyerId == DemoUserEmail)
            .SelectMany(basket => basket.Items.Select(item => item.CatalogItemId))
            .OrderBy(id => id)
            .ToList();
    }

    /// <summary>Empties the demo user's basket and keeps the basket itself, as another tab would.</summary>
    private void RemoveDemoUserBasketItems()
    {
        using var scope = _factory.Services.CreateScope();
        var context = CreateCatalogContext(scope);
        var basket = context.Baskets.Include(b => b.Items).Single(b => b.BuyerId == DemoUserEmail);
        foreach (var item in basket.Items)
        {
            item.SetQuantity(0);
        }
        basket.RemoveEmptyItems();
        context.SaveChanges();
    }
}
