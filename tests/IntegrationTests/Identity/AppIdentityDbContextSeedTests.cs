#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Identity;

public class AppIdentityDbContextSeedTests
{
    // Every startup path uses this seed, so a rejected demo user must not stop the
    // administrator from being created and given its role.
    [Fact]
    public async Task SeedAsyncStillGivesTheAdministratorItsRoleWhenTheDemoUserCannotBeCreated()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AppIdentityDbContext>(o =>
            o.UseInMemoryDatabase($"AppIdentitySeed-{Guid.NewGuid()}"));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppIdentityDbContext>()
            .AddUserValidator<RejectDemoUserValidator>();
        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        await AppIdentityDbContextSeed.SeedAsync(
            scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>(),
            userManager,
            scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>());

        Assert.Null(await userManager.FindByNameAsync(AppIdentityDbContextSeed.DemoUserName));
        var admin = await userManager.FindByNameAsync(AppIdentityDbContextSeed.AdminUserName);
        Assert.NotNull(admin);
        Assert.True(await userManager.IsInRoleAsync(admin, BlazorShared.Authorization.Constants.Roles.ADMINISTRATORS));
    }

    private sealed class RejectDemoUserValidator : IUserValidator<ApplicationUser>
    {
        public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user) =>
            Task.FromResult(user.UserName == AppIdentityDbContextSeed.DemoUserName
                ? IdentityResult.Failed(new IdentityError { Description = "Demo user rejected by the test." })
                : IdentityResult.Success);
    }
}
