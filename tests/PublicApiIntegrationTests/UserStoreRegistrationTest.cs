using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace PublicApiIntegrationTests
{
    /// <summary>
    /// The PublicApi host must save accounts through the store that reports a rejected write as a failed result.
    /// </summary>
    [TestClass]
    public class UserStoreRegistrationTest
    {
        [TestMethod]
        public void PublicApiHostResolvesApplicationUserStore()
        {
            using var factory = new WebApplicationFactory<Program>();
            using var scope = factory.Services.CreateScope();

            var store = scope.ServiceProvider.GetRequiredService<IUserStore<ApplicationUser>>();

            Assert.IsInstanceOfType(store, typeof(ApplicationUserStore));
        }
    }
}
