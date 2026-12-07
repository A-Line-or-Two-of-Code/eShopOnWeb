using System;

namespace Microsoft.eShopWeb.Infrastructure.Identity;

/// <summary>
/// Decides where the secrets published in this repository (the sample JWT key and the sample accounts' password)
/// may be used. Anyone can read them, so they are allowed only in the one environment meant for local runs.
/// </summary>
public static class SampleSecrets
{
    public const string Environment = "Development";

    // An exact, case-sensitive match: names such as "Docker" describe hosts that may be reachable by others.
    public static bool AreAllowedIn(string environmentName) =>
        string.Equals(environmentName, Environment, StringComparison.Ordinal);
}
