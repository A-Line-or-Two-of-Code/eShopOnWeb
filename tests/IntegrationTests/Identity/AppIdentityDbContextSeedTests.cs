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
    // A host in wait mode treats the administrator's role as proof that seeding finished,
    // so a failed demo user creation must stop the seed before that role is written.
    [Fact]
    public async Task SeedAsyncStopsBeforeTheAdministratorRoleWhenTheDemoUserCannotBeCreated()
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

        await Assert.ThrowsAsync<InvalidOperationException>(() => AppIdentityDbContextSeed.SeedAsync(
            scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>(),
            userManager,
            scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>()));

        var admin = await userManager.FindByNameAsync(AppIdentityDbContextSeed.AdminUserName);
        Assert.Null(admin);
    }

    private sealed class RejectDemoUserValidator : IUserValidator<ApplicationUser>
    {
        public Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user) =>
            Task.FromResult(user.UserName == AppIdentityDbContextSeed.DemoUserName
                ? IdentityResult.Failed(new IdentityError { Description = "Demo user rejected by the test." })
                : IdentityResult.Success);
    }
}
