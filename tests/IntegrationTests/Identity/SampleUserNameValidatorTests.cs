using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Constants;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Identity;

public class SampleUserNameValidatorTests
{
    [Fact]
    public async Task CreatingTheSampleAdminFailsOutsideDevelopment()
    {
        await using var provider = BuildValidatorTestProvider("Production");
        await using var scope = provider.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var result = await userManager.CreateAsync(
            new ApplicationUser { UserName = SampleAccounts.AdminUserName, Email = SampleAccounts.AdminUserName },
            AuthorizationConstants.DEFAULT_PASSWORD);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, error => error.Code == SampleUserNameValidator.ReservedUserNameErrorCode);
        Assert.Null(await userManager.FindByNameAsync(SampleAccounts.AdminUserName));
    }

    [Fact]
    public async Task CreatingTheSampleAdminSucceedsInDevelopment()
    {
        await using var provider = BuildValidatorTestProvider("Development");
        await using var scope = provider.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        var result = await userManager.CreateAsync(
            new ApplicationUser { UserName = SampleAccounts.AdminUserName, Email = SampleAccounts.AdminUserName },
            AuthorizationConstants.DEFAULT_PASSWORD);

        Assert.True(result.Succeeded, string.Join(", ", result.Errors.Select(error => error.Code)));
    }

    private static ServiceProvider BuildValidatorTestProvider(string environmentName)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AppIdentityDbContext>(options =>
            options.UseInMemoryDatabase($"SampleUserNameValidatorTests-{Guid.NewGuid()}"));
        services.AddIdentityCore<ApplicationUser>()
            .AddEntityFrameworkStores<AppIdentityDbContext>();
        services.AddScoped<IUserValidator<ApplicationUser>>(_ => new SampleUserNameValidator(environmentName));
        return services.BuildServiceProvider();
    }
}
