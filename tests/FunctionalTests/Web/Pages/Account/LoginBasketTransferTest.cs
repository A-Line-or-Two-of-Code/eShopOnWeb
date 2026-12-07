using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.eShopWeb.FunctionalTests.Web.Pages.Basket;
using Microsoft.eShopWeb.Infrastructure.Data;
using Microsoft.eShopWeb.Web;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Microsoft.eShopWeb.FunctionalTests.Web.Pages.Account;

/// <summary>
/// Sign-in with an anonymous basket on the functional test app, whose catalog is a SQLite
/// database that supports transactions.
/// </summary>
[Collection("Sequential")]
public class LoginBasketTransferTest : IClassFixture<TestApplication>
{
    private const int TransferredCatalogItemId = 2;

    private readonly TestApplication _factory;

    public LoginBasketTransferTest(TestApplication factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task SignInMovesTheAnonymousBasketIntoTheUserBasketAndDeletesTheCookie()
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var addItemResponse = await LoginBasketTransferRequests.PostAnonymousBasketItemAsync(client, TransferredCatalogItemId);
        Assert.Equal(HttpStatusCode.Redirect, addItemResponse.StatusCode);
        var anonymousBuyerId = LoginBasketTransferRequests.GetSetCookieValue(addItemResponse, Constants.BASKET_COOKIENAME);
        Assert.False(string.IsNullOrEmpty(anonymousBuyerId));
        var quantityBeforeSignIn = LoginBasketTransferRequests.GetBasketQuantity(_factory.Services,
            LoginBasketTransferRequests.DemoUserEmail, TransferredCatalogItemId);

        var loginResponse = await LoginBasketTransferRequests.PostLoginAsync(client);

        Assert.Equal(HttpStatusCode.Redirect, loginResponse.StatusCode);
        Assert.Equal("/", loginResponse.Headers.Location?.OriginalString);
        Assert.True(DeletesCookie(loginResponse, Constants.BASKET_COOKIENAME));
        Assert.Equal(quantityBeforeSignIn + 1, LoginBasketTransferRequests.GetBasketQuantity(_factory.Services,
            LoginBasketTransferRequests.DemoUserEmail, TransferredCatalogItemId));
        Assert.False(BasketExists(anonymousBuyerId));
    }

    /// <summary>A deleted cookie is sent back empty with an expiry date in the past.</summary>
    private static bool DeletesCookie(HttpResponseMessage response, string cookieName) =>
        LoginBasketTransferRequests.GetSetCookieHeaders(response).Any(value =>
            value.StartsWith(cookieName + "=;", StringComparison.Ordinal)
            && value.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));

    private bool BasketExists(string buyerId)
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<CatalogContext>().Baskets
            .Any(basket => basket.BuyerId == buyerId);
    }
}

/// <summary>
/// Sign-in with an anonymous basket under the app's UseOnlyInMemoryDatabase catalog
/// registration, whose database cannot run the transaction the basket move needs.
/// </summary>
[Collection("Sequential")]
public class LoginInMemoryTest : IClassFixture<CheckoutInMemoryTest.InMemoryCatalogTestApplication>
{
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

        var addItemResponse = await LoginBasketTransferRequests.PostAnonymousBasketItemAsync(client, KeptCatalogItemId);
        Assert.Equal(HttpStatusCode.Redirect, addItemResponse.StatusCode);
        var anonymousBuyerId = LoginBasketTransferRequests.GetSetCookieValue(addItemResponse, Constants.BASKET_COOKIENAME);
        Assert.False(string.IsNullOrEmpty(anonymousBuyerId));
        var userQuantityBeforeSignIn = LoginBasketTransferRequests.GetBasketQuantity(_factory.Services,
            LoginBasketTransferRequests.DemoUserEmail, KeptCatalogItemId);

        var loginResponse = await LoginBasketTransferRequests.PostLoginAsync(client);

        Assert.Equal(HttpStatusCode.Redirect, loginResponse.StatusCode);
        Assert.Equal("/", loginResponse.Headers.Location?.OriginalString);
        Assert.DoesNotContain(LoginBasketTransferRequests.GetSetCookieHeaders(loginResponse),
            value => value.StartsWith(Constants.BASKET_COOKIENAME + "=", StringComparison.Ordinal));
        Assert.Equal(1, LoginBasketTransferRequests.GetBasketQuantity(_factory.Services, anonymousBuyerId, KeptCatalogItemId));
        Assert.Equal(userQuantityBeforeSignIn, LoginBasketTransferRequests.GetBasketQuantity(_factory.Services,
            LoginBasketTransferRequests.DemoUserEmail, KeptCatalogItemId));
    }
}

/// <summary>
/// The requests and reads both sign-in tests share. Each returns the response unfollowed, so
/// a test can read the redirect and the cookies it sets.
/// </summary>
internal static class LoginBasketTransferRequests
{
    public const string DemoUserEmail = "demouser@microsoft.com";
    private const string DemoUserPassword = "Pass@word1";

    public static async Task<HttpResponseMessage> PostAnonymousBasketItemAsync(HttpClient client, int catalogItemId)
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

    public static async Task<HttpResponseMessage> PostLoginAsync(HttpClient client)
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

    public static IEnumerable<string> GetSetCookieHeaders(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values) ? values : Enumerable.Empty<string>();

    public static string GetSetCookieValue(HttpResponseMessage response, string cookieName)
    {
        var prefix = cookieName + "=";
        var header = GetSetCookieHeaders(response).Single(value => value.StartsWith(prefix, StringComparison.Ordinal));
        return header.Substring(prefix.Length).Split(';')[0];
    }

    public static int GetBasketQuantity(IServiceProvider services, string buyerId, int catalogItemId)
    {
        using var scope = services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<CatalogContext>().Baskets
            .Where(basket => basket.BuyerId == buyerId)
            .SelectMany(basket => basket.Items)
            .Where(item => item.CatalogItemId == catalogItemId)
            .Sum(item => item.Quantity);
    }
}
