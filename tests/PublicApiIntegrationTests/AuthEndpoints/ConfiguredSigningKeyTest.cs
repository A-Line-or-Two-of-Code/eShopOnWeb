using System;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.IdentityModel.Tokens;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PublicApiIntegrationTests.AuthEndpoints
{
    /// <summary>
    /// PublicApi must validate tokens with the configured key that Web signs with, and stop trusting the sample key.
    /// Web's side of the same key is checked in FunctionalTests.
    /// </summary>
    [TestClass]
    public class ConfiguredSigningKeyTest
    {
        private const string ConfiguredSigningKey = "web-issued-token-test-key-0123456789abcdef";

        private static WebApplicationFactory<Program> _publicApiWithConfiguredKey;

        [ClassInitialize]
        public static void StartPublicApiWithConfiguredKey(TestContext _)
        {
            _publicApiWithConfiguredKey = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
                builder.UseSetting(JwtSigningKey.ConfigurationKey, ConfiguredSigningKey));
        }

        [ClassCleanup]
        public static void StopPublicApiWithConfiguredKey()
        {
            _publicApiWithConfiguredKey.Dispose();
        }

        [TestMethod]
        public async Task AdminTokenSignedWithConfiguredKeyCreatesCatalogItem()
        {
            var token = CreateAdminToken(Encoding.UTF8.GetBytes(ConfiguredSigningKey));

            var response = await PostNewCatalogItemAsync(token);

            Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        }

        [TestMethod]
        public async Task AdminTokenSignedWithSampleKeyIsUnauthorizedWhenAKeyIsConfigured()
        {
            var response = await PostNewCatalogItemAsync(ApiTokenHelper.GetAdminUserToken());

            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        private static string CreateAdminToken(byte[] key)
        {
            var tokenDescriptor = new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(new[]
                {
                    new Claim(ClaimTypes.Name, "admin@microsoft.com"),
                    new Claim(ClaimTypes.Role, BlazorShared.Authorization.Constants.Roles.ADMINISTRATORS)
                }),
                Expires = DateTime.UtcNow.AddHours(1),
                SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256Signature)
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
                Description = "configured signing key",
                Name = $"configured signing key {Guid.NewGuid()}",
                Price = 1.23m
            };
            var content = new StringContent(JsonSerializer.Serialize(newItem), Encoding.UTF8, "application/json");
            var client = _publicApiWithConfiguredKey.CreateClient();
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return await client.PostAsync("api/catalog-items", content);
        }
    }
}
