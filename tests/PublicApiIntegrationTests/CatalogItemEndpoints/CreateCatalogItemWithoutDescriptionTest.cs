using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using BlazorShared.Models;
using Microsoft.eShopWeb;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PublicApiIntegrationTests.CatalogItemEndpoints
{
    [TestClass]
    public class CreateCatalogItemWithoutDescriptionTest
    {
        [TestMethod]
        public async Task AcceptsNewItemWhoseJsonOmitsDescription()
        {
            // Catalog.Description is a nullable column, so a create request without it is stored.
            var requestWithoutDescription = new
            {
                CatalogBrandId = 1,
                CatalogTypeId = 2,
                Name = $"item without description {Guid.NewGuid()}",
                Price = 1.23m
            };
            var jsonContent = new StringContent(JsonSerializer.Serialize(requestWithoutDescription), Encoding.UTF8, "application/json");
            var client = ProgramTest.NewClient;
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ApiTokenHelper.GetAdminUserToken());

            var response = await client.PostAsync("api/catalog-items", jsonContent);

            Assert.AreEqual(HttpStatusCode.Created, response.StatusCode);
            var model = (await response.Content.ReadAsStringAsync()).FromJson<CreateCatalogItemResponse>();
            Assert.IsNotNull(model?.CatalogItem);
            Assert.IsNull(model?.CatalogItem.Description);
        }
    }
}
