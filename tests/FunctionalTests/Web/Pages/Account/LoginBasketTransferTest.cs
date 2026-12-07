using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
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
    private const string DemoUserEmail = "demouser@microsoft.com";
    private const string DemoUserPassword = "Pass@word1";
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

        var addItemResponse = await PostAnonymousBasketItemForTransferTestAsync(client, TransferredCatalogItemId);
        Assert.Equal(HttpStatusCode.Redirect, addItemResponse.StatusCode);
        var anonymousBuyerId = GetSetCookieValue(addItemResponse, Constants.BASKET_COOKIENAME);
        Assert.False(string.IsNullOrEmpty(anonymousBuyerId));
        var quantityBeforeSignIn = GetBasketQuantity(DemoUserEmail, TransferredCatalogItemId);

        var loginResponse = await PostLoginForTransferTestAsync(client);

        Assert.Equal(HttpStatusCode.Redirect, loginResponse.StatusCode);
        Assert.Equal("/", loginResponse.Headers.Location?.OriginalString);
        Assert.True(DeletesCookie(loginResponse, Constants.BASKET_COOKIENAME));
        Assert.Equal(quantityBeforeSignIn + 1, GetBasketQuantity(DemoUserEmail, TransferredCatalogItemId));
        Assert.False(BasketExists(anonymousBuyerId));
    }

    private static async Task<HttpResponseMessage> PostAnonymousBasketItemForTransferTestAsync(HttpClient client, int catalogItemId)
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

    private static async Task<HttpResponseMessage> PostLoginForTransferTestAsync(HttpClient client)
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

    private static IEnumerable<string> GetSetCookieHeaders(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values) ? values : Enumerable.Empty<string>();

    private static string GetSetCookieValue(HttpResponseMessage response, string cookieName)
    {
        var prefix = cookieName + "=";
        var header = GetSetCookieHeaders(response).Single(value => value.StartsWith(prefix, StringComparison.Ordinal));
        return header.Substring(prefix.Length).Split(';')[0];
    }

    /// <summary>A deleted cookie is sent back empty with an expiry date in the past.</summary>
    private static bool DeletesCookie(HttpResponseMessage response, string cookieName) =>
        GetSetCookieHeaders(response).Any(value =>
            value.StartsWith(cookieName + "=;", StringComparison.Ordinal)
            && value.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase));

    private int GetBasketQuantity(string buyerId, int catalogItemId)
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<CatalogContext>().Baskets
            .Where(basket => basket.BuyerId == buyerId)
            .SelectMany(basket => basket.Items)
            .Where(item => item.CatalogItemId == catalogItemId)
            .Sum(item => item.Quantity);
    }

    private bool BasketExists(string buyerId)
    {
        using var scope = _factory.Services.CreateScope();
        return scope.ServiceProvider.GetRequiredService<CatalogContext>().Baskets
            .Any(basket => basket.BuyerId == buyerId);
    }
}
