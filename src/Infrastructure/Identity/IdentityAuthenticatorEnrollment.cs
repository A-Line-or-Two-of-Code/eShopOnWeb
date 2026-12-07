using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Microsoft.eShopWeb.Infrastructure.Identity;

/// <summary>
/// Enables authenticator sign-in through ASP.NET Core Identity and its Entity Framework store.
/// </summary>
/// <remarks>
/// The flag and a new security stamp are only staged on the user. Recovery-code generation makes the
/// single save, so the flag, the stamp and the codes are stored together or not at all. A failure can
/// then never leave two-factor on without codes, replace live codes, or enable two-factor while other
/// sessions keep their old stamp. The context must be the one the user manager's store saves through.
/// </remarks>
public sealed class IdentityAuthenticatorEnrollment : IAuthenticatorEnrollment
{
    // Matches the 20 random bytes Identity uses for its own security stamps.
    private const int SecurityStampByteLength = 20;
    private const int RecoveryCodeCount = 10;

    private readonly UserManager<ApplicationUser> _userManager;
    private readonly AppIdentityDbContext _context;

    public IdentityAuthenticatorEnrollment(UserManager<ApplicationUser> userManager, AppIdentityDbContext context)
    {
        _userManager = userManager;
        _context = context;
    }

    public async Task<AuthenticatorEnrollmentResult> EnableAsync(ApplicationUser user, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var wasTwoFactorEnabled = user.TwoFactorEnabled;
        var previousSecurityStamp = user.SecurityStamp;
        // The user store replaces the concurrency stamp before it saves, so it is restored too.
        var previousConcurrencyStamp = user.ConcurrencyStamp;
        // The stamp is an opaque value that Identity only compares for equality.
        user.TwoFactorEnabled = true;
        user.SecurityStamp = Convert.ToHexString(RandomNumberGenerator.GetBytes(SecurityStampByteLength));

        IEnumerable<string>? recoveryCodes = null;
        try
        {
            recoveryCodes = await _userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, RecoveryCodeCount);
        }
        finally
        {
            // Runs on a failed result and on an exception alike, so no later save in this request can
            // store the staged flag, stamp, concurrency stamp or codes.
            if (recoveryCodes == null)
            {
                user.TwoFactorEnabled = wasTwoFactorEnabled;
                user.SecurityStamp = previousSecurityStamp;
                user.ConcurrencyStamp = previousConcurrencyStamp;
                DiscardPendingChanges(user);
            }
        }

        return recoveryCodes == null
            ? new AuthenticatorEnrollmentResult.SaveFailed()
            : new AuthenticatorEnrollmentResult.Enabled(recoveryCodes.ToArray());
    }

    // A failed save leaves the account row and the staged recovery-code token tracked as changed, so
    // the next save through the same context would write them. Put every pending change back.
    private void DiscardPendingChanges(ApplicationUser user)
    {
        var pendingEntries = _context.ChangeTracker.Entries<IdentityUserToken<string>>()
            .Where(entry => entry.Entity.UserId == user.Id)
            .Cast<EntityEntry>()
            .Append(_context.Entry(user))
            .Where(entry => entry.State is EntityState.Added or EntityState.Modified)
            .ToList();

        foreach (var entry in pendingEntries)
        {
            if (entry.State == EntityState.Added)
            {
                entry.State = EntityState.Detached;
            }
            else
            {
                entry.CurrentValues.SetValues(entry.OriginalValues);
                entry.State = EntityState.Unchanged;
            }
        }
    }
}
