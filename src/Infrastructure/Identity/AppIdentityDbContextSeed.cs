using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Constants;

namespace Microsoft.eShopWeb.Infrastructure.Identity;

public class AppIdentityDbContextSeed
{
    private const string AdministratorsRole = BlazorShared.Authorization.Constants.Roles.ADMINISTRATORS;

    /// <summary>
    /// Migrates the identity database, then creates the sample accounts in Development, or removes their published
    /// password everywhere else, then provisions the privately configured administrator when there is one.
    /// Throws when any Identity operation fails.
    /// </summary>
    public static async Task SeedAsync(
        AppIdentityDbContext identityDbContext,
        UserManager<ApplicationUser> userManager,
        RoleManager<IdentityRole> roleManager,
        string environmentName,
        AdministratorProvisioning? administrator)
    {
        // Deployments need the schema even though they get no sample accounts, so this runs in every environment.
        if (identityDbContext.Database.IsSqlServer())
        {
            identityDbContext.Database.Migrate();
        }

        await EnsureAdministratorsRoleAsync(roleManager);

        if (SampleSecrets.AreAllowedIn(environmentName))
        {
            await CreateSampleAccountsAsync(userManager);
        }
        else
        {
            await DisableSampleCredentialsAsync(identityDbContext, userManager);
        }

        if (administrator is not null)
        {
            await ProvisionAdministratorAsync(userManager, administrator);
        }
    }

    private static async Task EnsureAdministratorsRoleAsync(RoleManager<IdentityRole> roleManager)
    {
        if (!await roleManager.RoleExistsAsync(AdministratorsRole))
        {
            var result = await roleManager.CreateAsync(new IdentityRole(AdministratorsRole));
            // Web and PublicApi seed the same database at startup, so the other host may have created it first.
            if (!result.Succeeded && !await roleManager.RoleExistsAsync(AdministratorsRole))
            {
                EnsureSucceeded(result, $"create the '{AdministratorsRole}' role");
            }
        }
    }

    private static async Task CreateSampleAccountsAsync(UserManager<ApplicationUser> userManager)
    {
        foreach (var userName in SampleAccounts.UserNames)
        {
            if (await userManager.FindByNameAsync(userName) is null)
            {
                var user = new ApplicationUser { UserName = userName, Email = userName };
                EnsureSucceeded(await userManager.CreateAsync(user, AuthorizationConstants.DEFAULT_PASSWORD),
                    $"create the sample user '{userName}'");
            }
        }

        var adminUser = await userManager.FindByNameAsync(SampleAccounts.AdminUserName)
            ?? throw new InvalidOperationException($"The seeded user '{SampleAccounts.AdminUserName}' could not be loaded.");
        await EnsureInAdministratorsRoleAsync(userManager, adminUser);
    }

    // Removing the password stops password sign-in and changes the security stamp, which ends sessions and
    // tokens issued with the published password. A password that was already changed does not match, so it stays.
    private static async Task DisableSampleCredentialsAsync(
        AppIdentityDbContext identityDbContext, UserManager<ApplicationUser> userManager)
    {
        await RevokeSampleAdministratorAsync(identityDbContext, userManager);

        foreach (var userName in SampleAccounts.UserNames)
        {
            var user = await userManager.FindByNameAsync(userName);
            if (user is not null && await userManager.CheckPasswordAsync(user, AuthorizationConstants.DEFAULT_PASSWORD))
            {
                var result = await userManager.RemovePasswordAsync(user);
                if (result.Succeeded)
                {
                    continue;
                }

                // Web and PublicApi seed the same database at startup, so the other host may have removed the
                // password first. Reload the stored row: only a password that still works is a failure.
                await identityDbContext.Entry(user).ReloadAsync();
                if (await userManager.CheckPasswordAsync(user, AuthorizationConstants.DEFAULT_PASSWORD))
                {
                    EnsureSucceeded(result, $"remove the published password from '{userName}'");
                }
            }
        }
    }

    // Anyone could sign in with the published password on an earlier deployment and change it, so a changed
    // password does not prove the operator holds the sample administrator. Outside Development it stops being an
    // administrator, and its security stamp changes so its existing sessions and tokens end.
    private static async Task RevokeSampleAdministratorAsync(
        AppIdentityDbContext identityDbContext, UserManager<ApplicationUser> userManager)
    {
        var admin = await userManager.FindByNameAsync(SampleAccounts.AdminUserName);
        if (admin is null || !await userManager.IsInRoleAsync(admin, AdministratorsRole))
        {
            return;
        }

        var stampBefore = await userManager.GetSecurityStampAsync(admin);
        var result = await userManager.RemoveFromRoleAsync(admin, AdministratorsRole);
        if (result.Succeeded)
        {
            result = await userManager.UpdateSecurityStampAsync(admin);
        }

        if (!result.Succeeded)
        {
            // Web and PublicApi seed the same database at startup, so the other host may have done this first.
            // Only a stored row that is still an administrator with its old stamp is a failure.
            await identityDbContext.Entry(admin).ReloadAsync();
            if (await userManager.IsInRoleAsync(admin, AdministratorsRole)
                || await userManager.GetSecurityStampAsync(admin) == stampBefore)
            {
                EnsureSucceeded(result, $"revoke the administrator role of '{SampleAccounts.AdminUserName}'");
            }
        }
    }

    private static async Task ProvisionAdministratorAsync(
        UserManager<ApplicationUser> userManager, AdministratorProvisioning administrator)
    {
        var user = await userManager.FindByNameAsync(administrator.Email);
        if (user is null)
        {
            user = new ApplicationUser { UserName = administrator.Email, Email = administrator.Email };
            EnsureSucceeded(await userManager.CreateAsync(user, administrator.Password),
                $"create the administrator configured in '{AdministratorProvisioning.EmailKey}'");
            await EnsureInAdministratorsRoleAsync(userManager, user);
            return;
        }

        // An existing administrator keeps the password it has now, so a restart never undoes an operator's change.
        // An existing account that is not an administrator is never promoted: anyone can register one, and sessions
        // opened on it before the promotion would gain administrator access.
        if (!await userManager.IsInRoleAsync(user, AdministratorsRole))
        {
            throw new InvalidOperationException(
                $"The user named in '{AdministratorProvisioning.EmailKey}' already exists and is not an " +
                "administrator, so it was not made one. Configure an email that no account uses.");
        }
    }

    private static async Task EnsureInAdministratorsRoleAsync(UserManager<ApplicationUser> userManager, ApplicationUser user)
    {
        if (!await userManager.IsInRoleAsync(user, AdministratorsRole))
        {
            EnsureSucceeded(await userManager.AddToRoleAsync(user, AdministratorsRole),
                $"add a user to the '{AdministratorsRole}' role");
        }
    }

    private static void EnsureSucceeded(IdentityResult result, string action)
    {
        if (!result.Succeeded)
        {
            var codes = string.Join(", ", result.Errors.Select(error => error.Code));
            throw new InvalidOperationException($"Could not {action}: {codes}.");
        }
    }
}
