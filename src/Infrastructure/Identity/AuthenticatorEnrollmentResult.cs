using System.Collections.Generic;

namespace Microsoft.eShopWeb.Infrastructure.Identity;

/// <summary>
/// The outcome of <see cref="IAuthenticatorEnrollment.EnableAsync"/>. Recovery codes exist only on
/// <see cref="Enabled"/>, so a caller cannot show codes that were never saved.
/// </summary>
public abstract record AuthenticatorEnrollmentResult
{
    private AuthenticatorEnrollmentResult()
    {
    }

    /// <summary>Two-factor sign-in is on, and these are the recovery codes the account now holds.</summary>
    public sealed record Enabled(IReadOnlyList<string> RecoveryCodes) : AuthenticatorEnrollmentResult;

    /// <summary>The save failed and the account is unchanged; the user can try again.</summary>
    public sealed record SaveFailed : AuthenticatorEnrollmentResult;
}
