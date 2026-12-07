using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.eShopWeb;
using Microsoft.eShopWeb.ApplicationCore.Constants;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.eShopWeb.PublicApi.AuthEndpoints;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PublicApiIntegrationTests.AuthEndpoints
{
    /// <summary>
    /// A database that a Development host seeded, as earlier versions did everywhere, is then opened by a host outside
    /// Development. Both hosts use one signing key, so only the account changes the upgrade makes can end the token.
    /// </summary>
    [TestClass]
    public class SampleAdministratorUpgradeTest
    {
        private const string SharedSigningKey = "sample-administrator-upgrade-test-key-0123456789";

        [TestMethod]
        public async Task UpgradedHostRefusesThePublishedPasswordAndTheEarlierSampleAdminToken()
        {
            var identityDatabaseName = $"SampleAdministratorUpgradeIdentity-{Guid.NewGuid()}";
            var identityDatabaseRoot = new InMemoryDatabaseRoot();

            string earlierToken;
            using (var earlierHost = CreatePublicApi("Development", identityDatabaseName, identityDatabaseRoot))
            {
                using var scope = earlierHost.Services.CreateScope();
                earlierToken = await scope.ServiceProvider.GetRequiredService<ITokenClaimsService>()
                    .GetTokenAsync(SampleAccounts.AdminUserName);
                Assert.AreEqual(HttpStatusCode.Created, (await PostNewCatalogItemAsync(earlierHost, earlierToken)).StatusCode);
            }

            using var upgradedHost = CreatePublicApi("Production", identityDatabaseName, identityDatabaseRoot);

            Assert.IsFalse(await AuthenticatesAsync(upgradedHost, SampleAccounts.AdminUserName, AuthorizationConstants.DEFAULT_PASSWORD));
            Assert.AreEqual(HttpStatusCode.Unauthorized, (await PostNewCatalogItemAsync(upgradedHost, earlierToken)).StatusCode);
        }

        private static WebApplicationFactory<Program> CreatePublicApi(
            string environmentName, string identityDatabaseName, InMemoryDatabaseRoot identityDatabaseRoot) =>
            new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
                .UseEnvironment(environmentName)
                .UseSetting(JwtSigningKey.ConfigurationKey, SharedSigningKey)
                .ConfigureServices(services => services.AddScoped(sp =>
                    new DbContextOptionsBuilder<AppIdentityDbContext>()
                        .UseInMemoryDatabase(identityDatabaseName, identityDatabaseRoot)
                        .UseApplicationServiceProvider(sp)
                        .Options)));

        private static async Task<bool> AuthenticatesAsync(WebApplicationFactory<Program> host, string userName, string password)
        {
            var request = new AuthenticateRequest { Username = userName, Password = password };
            var content = new StringContent(JsonSerializer.Serialize(request), Encoding.UTF8, "application/json");
            var response = await host.CreateClient().PostAsync("api/authenticate", content);
            response.EnsureSuccessStatusCode();
            var model = (await response.Content.ReadAsStringAsync()).FromJson<AuthenticateResponse>();
            Assert.IsNotNull(model);
            return model.Result;
        }

        private static async Task<HttpResponseMessage> PostNewCatalogItemAsync(WebApplicationFactory<Program> host, string token)
        {
            var newItem = new
            {
                CatalogBrandId = 1,
                CatalogTypeId = 2,
                Description = "sample administrator upgrade",
                Name = $"sample administrator upgrade {Guid.NewGuid()}",
                Price = 1.23m
            };
            var content = new StringContent(JsonSerializer.Serialize(newItem), Encoding.UTF8, "application/json");
            var client = host.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await client.PostAsync("api/catalog-items", content);
        }
    }
}
