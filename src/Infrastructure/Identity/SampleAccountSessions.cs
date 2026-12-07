using System;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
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
    /// <summary>
    /// The claim that carries the user's security stamp in a sign-in cookie, as ASP.NET Core Identity names it by
    /// default. The cookie is encrypted, so the browser cannot read it.
    /// </summary>
    public static readonly string SecurityStampClaimType = new ClaimsIdentityOptions().SecurityStampClaimType;

    /// <summary>
    /// The claim that carries <see cref="TokenStampOf"/> in an API token. Anyone holding a token can read its
    /// claims, and Identity derives email and phone confirmation codes from the raw stamp, so a token carries only
    /// a hash of it.
    /// </summary>
    public const string TokenStampClaimType = "eshop_security_stamp_hash";

    public static string TokenStampOf(string securityStamp) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(securityStamp)));

    public static Task<bool> IsCookieRefusedAsync(
        ClaimsPrincipal principal, string environmentName, UserManager<ApplicationUser> userManager) =>
        IsRefusedAsync(principal, environmentName, userManager,
            principal.FindFirstValue(SecurityStampClaimType), storedStamp => storedStamp);

    public static Task<bool> IsTokenRefusedAsync(
        ClaimsPrincipal principal, string environmentName, UserManager<ApplicationUser> userManager) =>
        IsRefusedAsync(principal, environmentName, userManager,
            principal.FindFirstValue(TokenStampClaimType), TokenStampOf);

    private static async Task<bool> IsRefusedAsync(
        ClaimsPrincipal principal,
        string environmentName,
        UserManager<ApplicationUser> userManager,
        string? presented,
        Func<string, string> expectedFromStoredStamp)
    {
        var userName = principal.Identity?.Name;
        if (userName is null || !SampleAccounts.IsReservedIn(userName, environmentName))
        {
            return false;
        }

        var user = await userManager.FindByNameAsync(userName);
        var storedStamp = user is null ? null : await userManager.GetSecurityStampAsync(user);
        var expected = storedStamp is null ? null : expectedFromStoredStamp(storedStamp);
        return !SampleAccounts.IsCurrentSession(presented, expected);
    }
}
