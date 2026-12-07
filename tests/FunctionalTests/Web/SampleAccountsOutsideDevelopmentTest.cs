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
        await PostFormAsync("/identity/account/register", new Dictionary<string, string>
        {
            ["Email"] = SampleAccounts.AdminUserName,
            ["Password"] = AuthorizationConstants.DEFAULT_PASSWORD,
            ["ConfirmPassword"] = AuthorizationConstants.DEFAULT_PASSWORD
        });

        using (var scope = _application.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.Null(await userManager.FindByNameAsync(SampleAccounts.AdminUserName));
        }

        var loginResponse = await PostFormAsync("/identity/account/login", new Dictionary<string, string>
        {
            ["Email"] = SampleAccounts.AdminUserName,
            ["Password"] = AuthorizationConstants.DEFAULT_PASSWORD
        });

        Assert.NotEqual(new Uri("/", UriKind.Relative), loginResponse.Headers.Location);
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

    private async Task<HttpResponseMessage> PostFormAsync(string path, Dictionary<string, string> fields)
    {
        var page = await _client.GetAsync(path);
        page.EnsureSuccessStatusCode();
        var form = new Dictionary<string, string>(fields)
        {
            [WebPageHelpers.TokenTag] = WebPageHelpers.GetRequestVerificationToken(await page.Content.ReadAsStringAsync())
        };

        var response = await _client.PostAsync(path, new FormUrlEncodedContent(form));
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
