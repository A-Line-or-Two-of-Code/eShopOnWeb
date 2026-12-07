using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;

namespace Microsoft.eShopWeb.Infrastructure.Identity;

/// <summary>
/// Decides whether a sign-in cookie or API token for a sample account is still valid. Outside Development, startup
/// removes the published password from the sample accounts, which changes their security stamp. A session or token
/// issued before that change still carries the old stamp, or none, and is refused.
/// </summary>
public static class SampleAccountSessions
{
    /// <summary>The claim that carries the user's security stamp, as ASP.NET Core Identity names it by default.</summary>
    public static readonly string SecurityStampClaimType = new ClaimsIdentityOptions().SecurityStampClaimType;

    public static async Task<bool> IsRefusedAsync(
        ClaimsPrincipal principal, string environmentName, UserManager<ApplicationUser> userManager)
    {
        var userName = principal.Identity?.Name;
        if (userName is null || !SampleAccounts.IsReservedIn(userName, environmentName))
        {
            return false;
        }

        var user = await userManager.FindByNameAsync(userName);
        var storedStamp = user is null ? null : await userManager.GetSecurityStampAsync(user);
        return !SampleAccounts.IsCurrentSession(principal.FindFirstValue(SecurityStampClaimType), storedStamp);
    }
}
