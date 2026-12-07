using System.Linq;
using System.Threading.Tasks;
using Microsoft.eShopWeb;
using Microsoft.eShopWeb.PublicApi.CatalogBrandEndpoints;
using Microsoft.eShopWeb.PublicApi.CatalogItemEndpoints;
using Microsoft.eShopWeb.PublicApi.CatalogTypeEndpoints;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PublicApiIntegrationTests.CatalogItemEndpoints
{
    /// <summary>
    /// Pins the field values the list endpoints copy from the seeded catalog into their response DTOs.
    /// </summary>
    [TestClass]
    public class CatalogListValuesTest
    {
        [TestMethod]
        public async Task ItemListReturnsSeededItemValues()
        {
            var response = await ProgramTest.NewClient.GetAsync("api/catalog-items?pageSize=100");
            response.EnsureSuccessStatusCode();
            var model = (await response.Content.ReadAsStringAsync()).FromJson<ListPagedCatalogItemResponse>();

            var item = model!.CatalogItems.Single(i => i.Id == 5);
            Assert.AreEqual("Roslyn Red Sheet", item.Name);
            Assert.AreEqual("Roslyn Red Sheet", item.Description);
            Assert.AreEqual(8.5m, item.Price);
            Assert.AreEqual("/images/products/5.png", item.PictureUri);
            Assert.AreEqual(3, item.CatalogTypeId);
            Assert.AreEqual(5, item.CatalogBrandId);
        }

        [TestMethod]
        public async Task BrandListReturnsSeededBrandIdsAndNames()
        {
            var response = await ProgramTest.NewClient.GetAsync("api/catalog-brands");
            response.EnsureSuccessStatusCode();
            var model = (await response.Content.ReadAsStringAsync()).FromJson<ListCatalogBrandsResponse>();

            CollectionAssert.AreEqual(
                new[] { "1:Azure", "2:.NET", "3:Visual Studio", "4:SQL Server", "5:Other" },
                model!.CatalogBrands.Select(b => $"{b.Id}:{b.Name}").ToArray());
        }

        [TestMethod]
        public async Task TypeListReturnsSeededTypeIdsAndNames()
        {
            var response = await ProgramTest.NewClient.GetAsync("api/catalog-types");
            response.EnsureSuccessStatusCode();
            var model = (await response.Content.ReadAsStringAsync()).FromJson<ListCatalogTypesResponse>();

            CollectionAssert.AreEqual(
                new[] { "4:USB Memory Stick", "3:Sheet", "2:T-Shirt", "1:Mug" },
                model!.CatalogTypes.Select(t => $"{t.Id}:{t.Name}").ToArray());
        }
    }
}
