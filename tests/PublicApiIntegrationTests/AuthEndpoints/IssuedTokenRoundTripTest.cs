using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.eShopWeb;
using Microsoft.eShopWeb.ApplicationCore.Constants;
using Microsoft.eShopWeb.PublicApi.AuthEndpoints;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PublicApiIntegrationTests.AuthEndpoints
{
    /// <summary>
    /// Sends a token issued by the application's own sign-in endpoint back to a protected endpoint,
    /// so token issuance and JWT bearer validation are checked against each other.
    /// </summary>
    [TestClass]
    public class IssuedTokenRoundTripTest
    {
        [TestMethod]
        public async Task AdminTokenIssuedBySignInCreatesCatalogItem()
        {
            var token = await SignInAndGetTokenAsync("admin@microsoft.com");

            var response = await PostNewCatalogItemAsync(token);

            Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
        }

        [TestMethod]
        public async Task NormalUserTokenIssuedBySignInIsForbiddenToCreateCatalogItem()
        {
            var token = await SignInAndGetTokenAsync("demouser@microsoft.com");

            var response = await PostNewCatalogItemAsync(token);

            Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);
        }

        [TestMethod]
        public async Task CreateCatalogItemWithoutTokenIsUnauthorized()
        {
            var response = await PostNewCatalogItemAsync(token: null);

            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        private static async Task<string> SignInAndGetTokenAsync(string username)
        {
            var request = new AuthenticateRequest { Username = username, Password = AuthorizationConstants.DEFAULT_PASSWORD };
            var content = new StringContent(JsonSerializer.Serialize(request), Encoding.UTF8, "application/json");
            var response = await ProgramTest.NewClient.PostAsync("api/authenticate", content);
            response.EnsureSuccessStatusCode();
            var model = (await response.Content.ReadAsStringAsync()).FromJson<AuthenticateResponse>();
            Assert.IsTrue(model?.Result, $"Sign-in failed for {username}.");
            return model!.Token;
        }

        private static async Task<HttpResponseMessage> PostNewCatalogItemAsync(string? token)
        {
            var newItem = new
            {
                CatalogBrandId = 1,
                CatalogTypeId = 2,
                Description = "issued token round trip",
                Name = $"issued token round trip {Guid.NewGuid()}",
                Price = 1.23m
            };
            var content = new StringContent(JsonSerializer.Serialize(newItem), Encoding.UTF8, "application/json");
            var client = ProgramTest.NewClient;
            if (token is not null)
            {
                client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            }
            return await client.PostAsync("api/catalog-items", content);
        }
    }
}
