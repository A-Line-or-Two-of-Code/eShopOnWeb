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

    // The user store keeps the recovery codes in one user-token row under these names.
    private const string RecoveryCodeLoginProvider = "[AspNetUserStore]";
    private const string RecoveryCodeTokenName = "RecoveryCodes";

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
        var trackedBefore = EnrollmentEntries(user).Select(TrackedEntrySnapshot.Take).ToList();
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
                RestoreTracking(user, trackedBefore);
            }
        }

        return recoveryCodes == null
            ? new AuthenticatorEnrollmentResult.SaveFailed()
            : new AuthenticatorEnrollmentResult.Enabled(recoveryCodes.ToArray());
    }

    // The entries enrollment can change: the account row and its recovery-code row. Other rows of the
    // account, and edits the caller staged before enrollment, are left alone.
    private IEnumerable<EntityEntry> EnrollmentEntries(ApplicationUser user) =>
        _context.ChangeTracker.Entries<IdentityUserToken<string>>()
            .Where(entry => entry.Entity.UserId == user.Id
                && entry.Entity.LoginProvider == RecoveryCodeLoginProvider
                && entry.Entity.Name == RecoveryCodeTokenName)
            .Cast<EntityEntry>()
            .Append(_context.Entry(user))
            .Where(entry => entry.State != EntityState.Detached);

    // A failed save leaves the account row and the staged recovery-code row tracked as changed, so the
    // next save through the same context would write them. Put each back as it was before enrollment;
    // a row enrollment began tracking stops being tracked.
    private void RestoreTracking(ApplicationUser user, IReadOnlyList<TrackedEntrySnapshot> trackedBefore)
    {
        foreach (var entry in EnrollmentEntries(user).ToList())
        {
            var snapshot = trackedBefore.FirstOrDefault(candidate => candidate.Entry.Entity == entry.Entity);
            if (snapshot is null)
            {
                entry.State = EntityState.Detached;
            }
            else
            {
                snapshot.Restore();
            }
        }
    }

    // The user store's save rewrites an entry's original values too, so both sets are kept. Clearing a
    // property's modified flag resets it to its original value, which is why the originals go back first.
    private sealed record TrackedEntrySnapshot(
        EntityEntry Entry,
        EntityState State,
        PropertyValues OriginalValues,
        PropertyValues CurrentValues,
        IReadOnlySet<string> ModifiedProperties)
    {
        public static TrackedEntrySnapshot Take(EntityEntry entry) => new(
            entry,
            entry.State,
            entry.OriginalValues.Clone(),
            entry.CurrentValues.Clone(),
            entry.Properties.Where(property => property.IsModified).Select(property => property.Metadata.Name).ToHashSet());

        public void Restore()
        {
            Entry.State = State;
            Entry.OriginalValues.SetValues(OriginalValues);
            Entry.CurrentValues.SetValues(CurrentValues);
            if (State == EntityState.Modified)
            {
                foreach (var property in Entry.Properties)
                {
                    property.IsModified = ModifiedProperties.Contains(property.Metadata.Name);
                }
            }
        }
    }
}
