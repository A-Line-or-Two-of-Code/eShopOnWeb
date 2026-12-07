using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PublicApiIntegrationTests.AuthEndpoints
{
    /// <summary>
    /// Outside Development, PublicApi must refuse a sample account's tokens issued before its security stamp changed,
    /// and keep accepting tokens issued with the current stamp, such as after an operator set a private password.
    /// </summary>
    [TestClass]
    public class SampleAccountTokenOutsideDevelopmentTest
    {
        private const string ConfiguredSigningKey = "sample-account-token-outside-development-key-0123456789";
        private const string OperatorPassword = "Operator-Chosen-Password-1!";

        private static WebApplicationFactory<Program> _productionPublicApi = null!;

        [ClassInitialize]
        public static async Task StartProductionPublicApiWithOperatorAdmin(TestContext _)
        {
            // Its own identity database, so it cannot touch the sample accounts the Development host signs in with.
            var identityDatabaseName = $"SampleAccountTokenPublicApiIdentity-{Guid.NewGuid()}";
            _productionPublicApi = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
                .UseEnvironment("Production")
                .UseSetting(JwtSigningKey.ConfigurationKey, ConfiguredSigningKey)
                .ConfigureServices(services => services.AddScoped(sp =>
                    new DbContextOptionsBuilder<AppIdentityDbContext>()
                        .UseInMemoryDatabase(identityDatabaseName)
                        .UseApplicationServiceProvider(sp)
                        .Options)));

            // The host seeds on start, so the operator's row is stored afterwards and the seed never sees it.
            // It is written to the context directly because the host refuses to create sample user names.
            using var scope = _productionPublicApi.Services.CreateScope();
            var identityContext = scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>();
            var admin = new ApplicationUser
            {
                UserName = SampleAccounts.AdminUserName,
                NormalizedUserName = SampleAccounts.AdminUserName.ToUpperInvariant(),
                Email = SampleAccounts.AdminUserName,
                NormalizedEmail = SampleAccounts.AdminUserName.ToUpperInvariant(),
                SecurityStamp = "s1"
            };
            admin.PasswordHash = new PasswordHasher<ApplicationUser>().HashPassword(admin, OperatorPassword);
            identityContext.Users.Add(admin);
            var administratorsRole = identityContext.Roles.Single(role =>
                role.NormalizedName == BlazorShared.Authorization.Constants.Roles.ADMINISTRATORS.ToUpperInvariant());
            identityContext.UserRoles.Add(new IdentityUserRole<string> { UserId = admin.Id, RoleId = administratorsRole.Id });
            await identityContext.SaveChangesAsync();
        }

        [ClassCleanup]
        public static void StopProductionPublicApi()
        {
            _productionPublicApi.Dispose();
        }

        [TestMethod]
        public async Task SampleAdminTokenWithoutStampIsUnauthorized()
        {
            var response = await PostNewCatalogItemAsync(CreateAdminToken(SampleAccounts.AdminUserName));

            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [TestMethod]
        public async Task SampleAdminTokenIssuedWithCurrentStampCreatesCatalogItem()
        {
            var response = await PostNewCatalogItemAsync(await IssueTokenAsync(SampleAccounts.AdminUserName));

            Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        }

        [TestMethod]
        public async Task SampleAdminTokenIssuedBeforeStampChangeIsUnauthorized()
        {
            var token = await IssueTokenAsync(SampleAccounts.AdminUserName);
            using (var scope = _productionPublicApi.Services.CreateScope())
            {
                var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var admin = await userManager.FindByNameAsync(SampleAccounts.AdminUserName);
                Assert.IsNotNull(admin);
                Assert.IsTrue((await userManager.UpdateSecurityStampAsync(admin)).Succeeded);
            }

            var response = await PostNewCatalogItemAsync(token);

            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        [TestMethod]
        public async Task OtherAdminTokenWithoutStampCreatesCatalogItem()
        {
            var response = await PostNewCatalogItemAsync(CreateAdminToken("operator@example.com"));

            Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        }

        private static async Task<string> IssueTokenAsync(string userName)
        {
            using var scope = _productionPublicApi.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<ITokenClaimsService>().GetTokenAsync(userName);
        }

        private static string CreateAdminToken(string userName)
        {
            var tokenDescriptor = new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(new List<Claim>
                {
                    new Claim(ClaimTypes.Name, userName),
                    new Claim(ClaimTypes.Role, BlazorShared.Authorization.Constants.Roles.ADMINISTRATORS)
                }),
                Expires = DateTime.UtcNow.AddHours(1),
                SigningCredentials = new SigningCredentials(
                    new SymmetricSecurityKey(Encoding.UTF8.GetBytes(ConfiguredSigningKey)),
                    SecurityAlgorithms.HmacSha256Signature)
            };
            var tokenHandler = new JwtSecurityTokenHandler();
            return tokenHandler.WriteToken(tokenHandler.CreateToken(tokenDescriptor));
        }

        private static async Task<HttpResponseMessage> PostNewCatalogItemAsync(string token)
        {
            var newItem = new
            {
                CatalogBrandId = 1,
                CatalogTypeId = 2,
                Description = "sample account token",
                Name = $"sample account token {Guid.NewGuid()}",
                Price = 1.23m
            };
            var content = new StringContent(JsonSerializer.Serialize(newItem), Encoding.UTF8, "application/json");
            var client = _productionPublicApi.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await client.PostAsync("api/catalog-items", content);
        }
    }
}
