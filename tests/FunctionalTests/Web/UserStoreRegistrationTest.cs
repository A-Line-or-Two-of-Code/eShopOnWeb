using Microsoft.AspNetCore.Identity;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Microsoft.eShopWeb.FunctionalTests.Web;

// The Web host must save accounts through the store that reports a rejected write as a failed result.
[Collection("Sequential")]
public class UserStoreRegistrationTest : IClassFixture<TestApplication>
{
    private readonly TestApplication _factory;

    public UserStoreRegistrationTest(TestApplication factory)
    {
        _factory = factory;
    }

    [Fact]
    public void WebHostResolvesApplicationUserStore()
    {
        using var scope = _factory.Services.CreateScope();

        var store = scope.ServiceProvider.GetRequiredService<IUserStore<ApplicationUser>>();

        Assert.IsType<ApplicationUserStore>(store);
    }
}
