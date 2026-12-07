using System;
using System.Linq;
using System.Security.Cryptography;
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

        await EnsureAdministratorsRoleAsync(identityDbContext, roleManager);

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
            await ProvisionAdministratorAsync(identityDbContext, userManager, administrator);
        }
    }

    // Web and PublicApi seed the same database at startup, so the other host may create the role first. The
    // database then refuses the second insert, either as a failed result or as an exception from its unique index.
    private static async Task EnsureAdministratorsRoleAsync(
        AppIdentityDbContext identityDbContext, RoleManager<IdentityRole> roleManager)
    {
        if (await roleManager.RoleExistsAsync(AdministratorsRole))
        {
            return;
        }

        var role = new IdentityRole(AdministratorsRole);
        IdentityResult result;
        try
        {
            result = await roleManager.CreateAsync(role);
        }
        catch (DbUpdateException)
        {
            // Stop tracking the refused insert, so later saves do not try it again.
            identityDbContext.Entry(role).State = EntityState.Detached;
            if (await roleManager.RoleExistsAsync(AdministratorsRole))
            {
                return;
            }
            throw;
        }

        if (!result.Succeeded && !await roleManager.RoleExistsAsync(AdministratorsRole))
        {
            EnsureSucceeded(result, $"create the '{AdministratorsRole}' role");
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
    // Both changes go to the database in one save. Two saves could leave the role removed with the old stamp, and
    // a restart would then see no role to remove and never change the stamp.
    private static async Task RevokeSampleAdministratorAsync(
        AppIdentityDbContext identityDbContext, UserManager<ApplicationUser> userManager)
    {
        var admin = await userManager.FindByNameAsync(SampleAccounts.AdminUserName);
        if (admin is null)
        {
            return;
        }

        // Membership is read once. The other host may revoke it at any moment, and a missing row means it is done.
        var normalizedRole = userManager.NormalizeName(AdministratorsRole);
        var membership = await (
            from userRole in identityDbContext.UserRoles
            join role in identityDbContext.Roles on userRole.RoleId equals role.Id
            where userRole.UserId == admin.Id && role.NormalizedName == normalizedRole
            select userRole).SingleOrDefaultAsync();
        if (membership is null)
        {
            return;
        }

        identityDbContext.UserRoles.Remove(membership);
        admin.SecurityStamp = NewSecurityStamp();
        admin.ConcurrencyStamp = Guid.NewGuid().ToString();

        try
        {
            await identityDbContext.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            // Web and PublicApi seed the same database at startup, so the other host may have done this first.
            // Only a stored row that is still an administrator is a failure.
            identityDbContext.ChangeTracker.Clear();
            var stored = await userManager.FindByNameAsync(SampleAccounts.AdminUserName);
            if (stored is not null && await userManager.IsInRoleAsync(stored, AdministratorsRole))
            {
                throw;
            }
        }
    }

    // The same shape as the stamps ASP.NET Core Identity generates: random, and readable only as a value to compare.
    private static string NewSecurityStamp() => Convert.ToHexString(RandomNumberGenerator.GetBytes(20));

    private static async Task ProvisionAdministratorAsync(
        AppIdentityDbContext identityDbContext,
        UserManager<ApplicationUser> userManager,
        AdministratorProvisioning administrator)
    {
        var user = await userManager.FindByNameAsync(administrator.Email);
        if (user is null)
        {
            await CreateAdministratorAsync(identityDbContext, userManager, administrator);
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

    // The role membership is tracked on the context that the user store saves through, so the save inside
    // CreateAsync stores the user and its membership together. With two saves, a start that stopped between them
    // would leave an account that is not an administrator, and every later start would refuse to promote it.
    private static async Task CreateAdministratorAsync(
        AppIdentityDbContext identityDbContext,
        UserManager<ApplicationUser> userManager,
        AdministratorProvisioning administrator)
    {
        var normalizedRole = userManager.NormalizeName(AdministratorsRole);
        var role = await identityDbContext.Roles.SingleAsync(stored => stored.NormalizedName == normalizedRole);
        var user = new ApplicationUser { UserName = administrator.Email, Email = administrator.Email };
        var membership = identityDbContext.UserRoles.Add(new IdentityUserRole<string> { UserId = user.Id, RoleId = role.Id });

        IdentityResult result;
        try
        {
            result = await userManager.CreateAsync(user, administrator.Password);
        }
        catch
        {
            membership.State = EntityState.Detached;
            throw;
        }

        if (!result.Succeeded)
        {
            // A refused user is never saved, so its membership must not be saved by a later write either.
            membership.State = EntityState.Detached;
            EnsureSucceeded(result, $"create the administrator configured in '{AdministratorProvisioning.EmailKey}'");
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
