using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.eShopWeb.Infrastructure.Identity;

/// <summary>
/// Turns on two-factor sign-in with an authenticator app for an account whose authenticator code
/// the caller has already verified.
/// </summary>
public interface IAuthenticatorEnrollment
{
    /// <summary>
    /// Saves the two-factor flag, a new security stamp and new recovery codes for <paramref name="user"/>
    /// in one save. When that save fails, none of them is stored and nothing staged is left on
    /// <paramref name="user"/> or pending in the Identity store, so a later save cannot store it.
    /// </summary>
    Task<AuthenticatorEnrollmentResult> EnableAsync(ApplicationUser user, CancellationToken cancellationToken = default);
}
