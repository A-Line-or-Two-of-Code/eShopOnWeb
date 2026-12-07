using System;
using System.Collections.Generic;
using System.Linq;

namespace Microsoft.eShopWeb.Infrastructure.Identity;

/// <summary>
/// The demo accounts whose user names and password are published in this repository.
/// </summary>
public static class SampleAccounts
{
    public const string DemoUserName = "demouser@microsoft.com";
    public const string AdminUserName = "admin@microsoft.com";

    public static IReadOnlyList<string> UserNames { get; } = new[] { DemoUserName, AdminUserName };

    /// <summary>
    /// True when <paramref name="userName"/> is a sample user name and the environment does not allow sample
    /// secrets. Identity normalizes user names, so the match ignores case.
    /// </summary>
    public static bool IsReservedIn(string? userName, string environmentName) =>
        userName is not null
        && !SampleSecrets.AreAllowedIn(environmentName)
        && UserNames.Any(name => string.Equals(name, userName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// True when a session or token carries the user's current security stamp. Disabling a sample account changes
    /// its stamp, so anything issued before that no longer matches.
    /// </summary>
    public static bool IsCurrentSession(string? presentedStamp, string? storedStamp) =>
        presentedStamp is not null
        && storedStamp is not null
        && string.Equals(presentedStamp, storedStamp, StringComparison.Ordinal);
}
