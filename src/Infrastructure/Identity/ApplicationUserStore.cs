using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Microsoft.eShopWeb.Infrastructure.Identity;

/// <summary>
/// The Identity user store for <see cref="ApplicationUser"/>. The base store turns only concurrency conflicts
/// into a failed result and lets every other rejected write throw. This store also turns those other rejected
/// account updates into a failed result, so callers handle every failed save the same way.
/// </summary>
/// <remarks>
/// Not sealed: tests derive from it to simulate a concurrent edit while still running this update path.
/// </remarks>
public class ApplicationUserStore : UserStore<ApplicationUser, IdentityRole, AppIdentityDbContext>
{
    public const string WriteRejectedErrorCode = "WriteRejected";

    // Pages show error descriptions to users, so the description is fixed and never carries database text.
    public const string WriteRejectedErrorDescription = "The change could not be saved. Please try again.";

    public ApplicationUserStore(AppIdentityDbContext context, IdentityErrorDescriber? describer = null)
        : base(context, describer)
    {
    }

    public override async Task<IdentityResult> UpdateAsync(ApplicationUser user, CancellationToken cancellationToken = default)
    {
        try
        {
            return await base.UpdateAsync(user, cancellationToken);
        }
        // The base store already returns ConcurrencyFailure for concurrency conflicts; the filter keeps that
        // result even if the base store ever stops catching them.
        catch (DbUpdateException exception) when (exception is not DbUpdateConcurrencyException)
        {
            return IdentityResult.Failed(new IdentityError
            {
                Code = WriteRejectedErrorCode,
                Description = WriteRejectedErrorDescription
            });
        }
    }
}
