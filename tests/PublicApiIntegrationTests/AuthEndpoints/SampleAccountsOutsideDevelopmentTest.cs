using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb;
using Microsoft.eShopWeb.ApplicationCore.Constants;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.eShopWeb.PublicApi.AuthEndpoints;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PublicApiIntegrationTests.AuthEndpoints
{
    /// <summary>
    /// A PublicApi host outside Development must not sign in the published sample administrator.
    /// </summary>
    [TestClass]
    public class SampleAccountsOutsideDevelopmentTest
    {
        private const string ConfiguredSigningKey = "sample-accounts-outside-development-key-0123456789";

        private static WebApplicationFactory<Program> _productionPublicApi = null!;

        [ClassInitialize]
        public static void StartProductionPublicApi(TestContext _)
        {
            // Its own identity database, so it cannot disable the sample accounts the Development host signs in with.
            var identityDatabaseName = $"SampleAccountsPublicApiIdentity-{Guid.NewGuid()}";
            _productionPublicApi = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
                .UseEnvironment("Production")
                .UseSetting(JwtSigningKey.ConfigurationKey, ConfiguredSigningKey)
                .ConfigureServices(services => services.AddScoped(sp =>
                    new DbContextOptionsBuilder<AppIdentityDbContext>()
                        .UseInMemoryDatabase(identityDatabaseName)
                        .UseApplicationServiceProvider(sp)
                        .Options)));
        }

        [ClassCleanup]
        public static void StopProductionPublicApi()
        {
            _productionPublicApi.Dispose();
        }

        [TestMethod]
        public async Task SampleAdminWithSamplePasswordIsNotAuthenticated()
        {
            var request = new AuthenticateRequest
            {
                Username = SampleAccounts.AdminUserName,
                Password = AuthorizationConstants.DEFAULT_PASSWORD
            };
            var content = new StringContent(JsonSerializer.Serialize(request), Encoding.UTF8, "application/json");

            var response = await _productionPublicApi.CreateClient().PostAsync("api/authenticate", content);
            response.EnsureSuccessStatusCode();
            var model = (await response.Content.ReadAsStringAsync()).FromJson<AuthenticateResponse>();

            Assert.IsNotNull(model);
            Assert.IsFalse(model.Result);
        }
    }
}
