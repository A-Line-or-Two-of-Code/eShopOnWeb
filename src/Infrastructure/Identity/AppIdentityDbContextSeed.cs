using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Constants;

namespace Microsoft.eShopWeb.Infrastructure.Identity;

public class AppIdentityDbContextSeed
{
    public const string DemoUserName = "demouser@microsoft.com";
    public const string AdminUserName = "admin@microsoft.com";

    public static async Task SeedAsync(AppIdentityDbContext identityDbContext, UserManager<ApplicationUser> userManager, RoleManager<IdentityRole> roleManager)
    {

        if (identityDbContext.Database.IsSqlServer())
        {
            identityDbContext.Database.Migrate();
        }

        await roleManager.CreateAsync(new IdentityRole(BlazorShared.Authorization.Constants.Roles.ADMINISTRATORS));

        var defaultUser = new ApplicationUser { UserName = DemoUserName, Email = DemoUserName };
        await userManager.CreateAsync(defaultUser, AuthorizationConstants.DEFAULT_PASSWORD);
        // The administrator's role is the last thing written, and other hosts read it as
        // "seeding finished", so stop before that if the demo user does not exist.
        _ = await userManager.FindByNameAsync(DemoUserName)
            ?? throw new InvalidOperationException($"The seeded user '{DemoUserName}' could not be created.");

        string adminUserName = AdminUserName;
        var adminUser = new ApplicationUser { UserName = adminUserName, Email = adminUserName };
        await userManager.CreateAsync(adminUser, AuthorizationConstants.DEFAULT_PASSWORD);
        adminUser = await userManager.FindByNameAsync(adminUserName)
            ?? throw new InvalidOperationException($"The seeded user '{adminUserName}' could not be loaded.");
        await userManager.AddToRoleAsync(adminUser, BlazorShared.Authorization.Constants.Roles.ADMINISTRATORS);
    }
}
