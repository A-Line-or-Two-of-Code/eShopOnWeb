using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Constants;
using Microsoft.eShopWeb.Infrastructure.Data;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.eShopWeb.Web.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Microsoft.eShopWeb.FunctionalTests.Web;

/// <summary>
/// A Web host outside Development must not seed, create or advertise the published sample accounts.
/// </summary>
[Collection("Sequential")]
public class SampleAccountsOutsideDevelopmentTest : IClassFixture<SampleAccountsOutsideDevelopmentTest.ProductionWebApplication>
{
    private readonly ProductionWebApplication _application;
    private readonly HttpClient _client;

    public SampleAccountsOutsideDevelopmentTest(ProductionWebApplication application)
    {
        _application = application;
        _client = application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    [Fact]
    public async Task RegisteringTheSampleAdminWithTheSamplePasswordCreatesNoUserAndCannotSignIn()
    {
        var client = CreateClient();
        var withSamplePassword = await RegisterAsync(client, SampleAccounts.AdminUserName, AuthorizationConstants.DEFAULT_PASSWORD);
        var withOtherPassword = await RegisterAsync(client, SampleAccounts.AdminUserName, "Someone-Else-Password-1!");

        Assert.Equal(HttpStatusCode.OK, withSamplePassword.StatusCode);
        Assert.Contains("cannot use the password published in the source code", await withSamplePassword.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, withOtherPassword.StatusCode);
        Assert.Contains("is reserved for the published sample account", await withOtherPassword.Content.ReadAsStringAsync());
        using (var scope = _application.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.Null(await userManager.FindByNameAsync(SampleAccounts.AdminUserName));
        }

        var loginResponse = await LogInAsync(client, SampleAccounts.AdminUserName, AuthorizationConstants.DEFAULT_PASSWORD);

        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        Assert.Contains("Invalid login attempt.", await loginResponse.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task AnOrdinaryAccountRegistersAndSignsInThroughTheSameForms()
    {
        const string password = "Ordinary-Shopper-Password-1!";
        var email = $"shopper-{Guid.NewGuid()}@example.com";

        var registerResponse = await RegisterAsync(CreateClient(), email, password);
        var loginResponse = await LogInAsync(CreateClient(), email, password);

        Assert.Equal(HttpStatusCode.Redirect, registerResponse.StatusCode);
        Assert.Equal(new Uri("/", UriKind.Relative), registerResponse.Headers.Location);
        Assert.Equal(HttpStatusCode.Redirect, loginResponse.StatusCode);
        Assert.Equal(new Uri("/", UriKind.Relative), loginResponse.Headers.Location);
    }

    [Fact]
    public async Task NoSampleAdminAcceptsTheSamplePassword()
    {
        using var scope = _application.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var admin = await userManager.FindByNameAsync(SampleAccounts.AdminUserName);

        Assert.True(admin is null || !await userManager.CheckPasswordAsync(admin, AuthorizationConstants.DEFAULT_PASSWORD));
    }

    [Fact]
    public async Task LoginPageDoesNotShowTheSamplePassword()
    {
        var response = await _client.GetAsync("/identity/account/login");
        response.EnsureSuccessStatusCode();

        Assert.DoesNotContain(AuthorizationConstants.DEFAULT_PASSWORD, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task LoginPageShowsTheSamplePasswordInDevelopment()
    {
        using var development = new TestApplication();
        var response = await development.CreateClient().GetAsync("/identity/account/login");
        response.EnsureSuccessStatusCode();

        Assert.Contains(AuthorizationConstants.DEFAULT_PASSWORD, await response.Content.ReadAsStringAsync());
    }

    private HttpClient CreateClient() =>
        _application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    // The field names are the ones the Razor forms bind: the page models read them into their Input property.
    private static Task<HttpResponseMessage> RegisterAsync(HttpClient client, string email, string password) =>
        PostFormAsync(client, "/identity/account/register", new Dictionary<string, string>
        {
            ["Input.Email"] = email,
            ["Input.Password"] = password,
            ["Input.ConfirmPassword"] = password
        });

    private static Task<HttpResponseMessage> LogInAsync(HttpClient client, string email, string password) =>
        PostFormAsync(client, "/identity/account/login", new Dictionary<string, string>
        {
            ["Input.Email"] = email,
            ["Input.Password"] = password
        });

    private static async Task<HttpResponseMessage> PostFormAsync(
        HttpClient client, string path, Dictionary<string, string> fields)
    {
        var page = await client.GetAsync(path);
        page.EnsureSuccessStatusCode();
        var form = new Dictionary<string, string>(fields)
        {
            [WebPageHelpers.TokenTag] = WebPageHelpers.GetRequestVerificationToken(await page.Content.ReadAsStringAsync())
        };

        var response = await client.PostAsync(path, new FormUrlEncodedContent(form));
        Assert.NotEqual(HttpStatusCode.BadRequest, response.StatusCode);
        return response;
    }

    /// <summary>
    /// A Web host in Production with its own in-memory databases, so it cannot disable the sample accounts
    /// that the Development test hosts sign in with.
    /// </summary>
    public sealed class ProductionWebApplication : WebApplicationFactory<IBasketViewModelService>
    {
        private const string ConfiguredSigningKey = "sample-accounts-outside-development-key-0123456789";

        private readonly string _databaseSuffix = Guid.NewGuid().ToString();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting(JwtSigningKey.ConfigurationKey, ConfiguredSigningKey);
            builder.ConfigureServices(services =>
            {
                services.AddScoped(sp => new DbContextOptionsBuilder<CatalogContext>()
                    .UseInMemoryDatabase($"SampleAccountsCatalog-{_databaseSuffix}")
                    .UseApplicationServiceProvider(sp)
                    .Options);
                services.AddScoped(sp => new DbContextOptionsBuilder<AppIdentityDbContext>()
                    .UseInMemoryDatabase($"SampleAccountsIdentity-{_databaseSuffix}")
                    .UseApplicationServiceProvider(sp)
                    .Options);
            });
        }
    }
}
