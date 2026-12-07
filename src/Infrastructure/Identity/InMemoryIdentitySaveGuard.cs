using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Microsoft.eShopWeb.Infrastructure.Identity;

/// <summary>
/// Makes Identity saves on the in-memory provider all-or-nothing when an account was changed
/// concurrently.
/// </summary>
/// <remarks>
/// The in-memory provider has no transactions and applies a save's changes one by one, so a stale
/// account update can fail after other rows of the same save, such as recovery codes, were already
/// written. This interceptor lets one Identity save run at a time and rejects the whole save before
/// anything is written when an account it updates no longer has the concurrency stamp it was loaded
/// with. Identity's user store turns that rejection into a failed result, as it does for a database
/// conflict. Share one instance across every context of the in-memory Identity database.
/// </remarks>
public sealed class InMemoryIdentitySaveGuard : SaveChangesInterceptor
{
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private DbContext? _lockHolder;

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        _saveLock.Wait();
        BeginSave(eventData.Context);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await _saveLock.WaitAsync(cancellationToken);
        BeginSave(eventData.Context);
        return result;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        EndSave(eventData.Context);
        return result;
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        EndSave(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData) => EndSave(eventData.Context);

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        EndSave(eventData.Context);
        return Task.CompletedTask;
    }

    public override void SaveChangesCanceled(DbContextEventData eventData) => EndSave(eventData.Context);

    public override Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
    {
        EndSave(eventData.Context);
        return Task.CompletedTask;
    }

    private void BeginSave(DbContext? context)
    {
        _lockHolder = context;
        try
        {
            RejectStaleAccountUpdates(context);
        }
        catch
        {
            EndSave(context);
            throw;
        }
    }

    // Releases the lock only for the save that holds it, so a failure that EF Core reports after
    // BeginSave already released the lock cannot release it a second time.
    private void EndSave(DbContext? context)
    {
        if (context != null && ReferenceEquals(_lockHolder, context))
        {
            _lockHolder = null;
            _saveLock.Release();
        }
    }

    private static void RejectStaleAccountUpdates(DbContext? context)
    {
        if (context == null)
        {
            return;
        }

        var changedAccounts = context.ChangeTracker.Entries<ApplicationUser>()
            .Where(entry => entry.State is EntityState.Modified or EntityState.Deleted);

        foreach (var account in changedAccounts)
        {
            var loadedStamp = account.OriginalValues.GetValue<string?>(nameof(ApplicationUser.ConcurrencyStamp));
            // The in-memory provider answers queries without I/O, so a synchronous read is enough here.
            var storedStamp = context.Set<ApplicationUser>()
                .AsNoTracking()
                .Where(user => user.Id == account.Entity.Id)
                .Select(user => user.ConcurrencyStamp)
                .SingleOrDefault();

            if (storedStamp != loadedStamp)
            {
                throw new DbUpdateConcurrencyException(
                    $"The account with ID '{account.Entity.Id}' was changed after it was loaded.");
            }
        }
    }
}
