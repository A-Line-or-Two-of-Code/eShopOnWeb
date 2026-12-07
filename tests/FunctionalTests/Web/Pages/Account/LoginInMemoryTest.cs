using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.eShopWeb.FunctionalTests.Web.Pages.Basket;
using Microsoft.eShopWeb.Infrastructure.Data;
using Microsoft.eShopWeb.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Microsoft.eShopWeb.FunctionalTests.Web.Pages.Account;

/// <summary>
/// Sign-in with an anonymous basket under the app's UseOnlyInMemoryDatabase catalog
/// registration, whose database cannot run the transaction the basket move needs.
/// </summary>
[Collection("Sequential")]
public class LoginInMemoryTest : IClassFixture<CheckoutInMemoryTest.InMemoryCatalogTestApplication>
{
    private const string DemoUserEmail = "demouser@microsoft.com";
    private const string DemoUserPassword = "Pass@word1";
    private const int KeptCatalogItemId = 2;

    private readonly CheckoutInMemoryTest.InMemoryCatalogTestApplication _factory;

    public LoginInMemoryTest(CheckoutInMemoryTest.InMemoryCatalogTestApplication factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task InMemorySignInSucceedsAndKeepsTheAnonymousBasketAndCookie()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var addItemResponse = await PostAnonymousBasketItemForInMemoryLoginTestAsync(client, KeptCatalogItemId);
        Assert.Equal(HttpStatusCode.Redirect, addItemResponse.StatusCode);
        var anonymousBuyerId = GetInMemoryLoginSetCookieValue(addItemResponse, Constants.BASKET_COOKIENAME);
        Assert.False(string.IsNullOrEmpty(anonymousBuyerId));
        var userQuantityBeforeSignIn = GetBasketQuantityInMemory(DemoUserEmail, KeptCatalogItemId);

        var loginResponse = await PostLoginForInMemoryLoginTestAsync(client);

        Assert.Equal(HttpStatusCode.Redirect, loginResponse.StatusCode);
        Assert.Equal("/", loginResponse.Headers.Location?.OriginalString);
        Assert.DoesNotContain(GetInMemoryLoginSetCookieHeaders(loginResponse),
            value => value.StartsWith(Constants.BASKET_COOKIENAME + "=", StringComparison.Ordinal));
        Assert.Equal(1, GetBasketQuantityInMemory(anonymousBuyerId, KeptCatalogItemId));
        Assert.Equal(userQuantityBeforeSignIn, GetBasketQuantityInMemory(DemoUserEmail, KeptCatalogItemId));
    }

    private static async Task<HttpResponseMessage> PostAnonymousBasketItemForInMemoryLoginTestAsync(HttpClient client, int catalogItemId)
    {
        var homePage = await client.GetStringAsync("/");
        var addItemForm = new List<KeyValuePair<string, string>>
        {
            new("id", catalogItemId.ToString()),
            new("name", "item"),
            new(WebPageHelpers.TokenTag, WebPageHelpers.GetRequestVerificationToken(homePage))
        };
        return await client.PostAsync("/basket/index", new FormUrlEncodedContent(addItemForm));
    }

    private static async Task<HttpResponseMessage> PostLoginForInMemoryLoginTestAsync(HttpClient client)
    {
        var loginPage = await client.GetStringAsync("/Identity/Account/Login");
        var loginForm = new List<KeyValuePair<string, string>>
        {
            new("email", DemoUserEmail),
            new("password", DemoUserPassword),
            new(WebPageHelpers.TokenTag, WebPageHelpers.GetRequestVerificationToken(loginPage))
        };
        return await client.PostAsync("/Identity/Account/Login", new FormUrlEncodedContent(loginForm));
    }

    private static IEnumerable<string> GetInMemoryLoginSetCookieHeaders(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values) ? values : Enumerable.Empty<string>();

    private static string GetInMemoryLoginSetCookieValue(HttpResponseMessage response, string cookieName)
    {
        var prefix = cookieName + "=";
        var header = GetInMemoryLoginSetCookieHeaders(response).Single(value => value.StartsWith(prefix, StringComparison.Ordinal));
        return header.Substring(prefix.Length).Split(';')[0];
    }

    private int GetBasketQuantityInMemory(string buyerId, int catalogItemId)
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<CatalogContext>().Baskets
            .Where(basket => basket.BuyerId == buyerId)
            .SelectMany(basket => basket.Items)
            .Where(item => item.CatalogItemId == catalogItemId)
            .Sum(item => item.Quantity);
    }
}
