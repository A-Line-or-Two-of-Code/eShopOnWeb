#nullable enable

using System;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;

namespace Microsoft.eShopWeb.IntegrationTests.Checkout;

/// <summary>
/// Signals when a request is about to begin its database transaction, before the database
/// can make it wait for another request's lock.
/// </summary>
public sealed class SignalOnTransactionStartInterceptor : DbTransactionInterceptor
{
    private readonly TaskCompletionSource _started;

    public SignalOnTransactionStartInterceptor(TaskCompletionSource started)
    {
        _started = started;
    }

    public override ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection,
        TransactionStartingEventData eventData,
        InterceptionResult<DbTransaction> result,
        CancellationToken cancellationToken = default)
    {
        _started.TrySetResult();
        return base.TransactionStartingAsync(connection, eventData, result, cancellationToken);
    }
}

/// <summary>
/// Signals when a request starts its first save, which is where it first writes to the database.
/// </summary>
public sealed class SignalOnFirstSaveInterceptor : SaveChangesInterceptor
{
    private readonly TaskCompletionSource _saving;

    public SignalOnFirstSaveInterceptor(TaskCompletionSource saving)
    {
        _saving = saving;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        _saving.TrySetResult();
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}

/// <summary>
/// Runs a callback after the save that inserts an order, before checkout goes on to delete
/// the basket. Inside a checkout transaction that point is still uncommitted.
/// </summary>
public sealed class HoldAfterOrderInsertInterceptor : SaveChangesInterceptor
{
    private readonly Func<Task> _hold;
    private bool _savingOrder;

    public HoldAfterOrderInsertInterceptor(Func<Task> hold)
    {
        _hold = hold;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        _savingOrder = eventData.Context!.ChangeTracker.Entries<Order>().Any(e => e.State == EntityState.Added);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        if (_savingOrder)
        {
            _savingOrder = false;
            await _hold();
        }
        return result;
    }
}

/// <summary>
/// Throws on the save that deletes a basket, which is the step after the order insert.
/// </summary>
public sealed class FailBasketDeleteInterceptor : SaveChangesInterceptor
{
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context!.ChangeTracker.Entries<Basket>().Any(e => e.State == EntityState.Deleted))
        {
            throw new InjectedCheckoutFailureException();
        }
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }
}

/// <summary>
/// Holds a save that inserts a basket until <paramref name="release"/> completes, after
/// signalling <paramref name="reached"/>. Two requests held this way have both read "no basket"
/// before either inserts one.
/// </summary>
public sealed class HoldBasketInsertInterceptor : SaveChangesInterceptor
{
    private readonly TaskCompletionSource _reached;
    private readonly Task _release;

    public HoldBasketInsertInterceptor(TaskCompletionSource reached, Task release)
    {
        _reached = reached;
        _release = release;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context!.ChangeTracker.Entries<Basket>().Any(e => e.State == EntityState.Added))
        {
            _reached.TrySetResult();
            await _release;
        }
        return result;
    }
}

/// <summary>
/// Fails a save that inserts a basket with a <see cref="DbUpdateException"/> that is not a
/// duplicate-key violation, after running <paramref name="beforeFailing"/>.
/// </summary>
public sealed class FailBasketInsertInterceptor : SaveChangesInterceptor
{
    private readonly Func<Task> _beforeFailing;

    public FailBasketInsertInterceptor(Func<Task> beforeFailing)
    {
        _beforeFailing = beforeFailing;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context!.ChangeTracker.Entries<Basket>().Any(e => e.State == EntityState.Added))
        {
            await _beforeFailing();
            throw new DbUpdateException("Injected basket insert failure that is not a duplicate key.");
        }
        return result;
    }
}

public sealed class InjectedCheckoutFailureException : Exception
{
    public InjectedCheckoutFailureException() : base("Injected failure before the basket delete.")
    {
    }
}

/// <summary>
/// Removes the basket rows just before checkout's own delete runs, as a request that
/// already checked out the same basket would have done. Inside a checkout transaction the
/// removal runs on that transaction, so a rollback undoes it too.
/// </summary>
public sealed class RemoveBasketBeforeDeleteInterceptor : SaveChangesInterceptor
{
    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        var context = eventData.Context!;
        var basketIds = context.ChangeTracker.Entries<Basket>()
            .Where(e => e.State == EntityState.Deleted)
            .Select(e => e.Entity.Id)
            .ToList();
        foreach (var basketId in basketIds)
        {
            await RemoveBasketRowsAsync(context, basketId, cancellationToken);
        }
        return result;
    }

    private static async Task RemoveBasketRowsAsync(DbContext context, int basketId, CancellationToken cancellationToken)
    {
        var transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        if (transaction is not null)
        {
            await ExecuteRemovalAsync((SqliteConnection)transaction.Connection!, (SqliteTransaction)transaction, basketId, cancellationToken);
            return;
        }

        await using var connection = new SqliteConnection(context.Database.GetConnectionString());
        await connection.OpenAsync(cancellationToken);
        await ExecuteRemovalAsync(connection, null, basketId, cancellationToken);
    }

    private static async Task ExecuteRemovalAsync(SqliteConnection connection,
        SqliteTransaction? transaction,
        int basketId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM BasketItems WHERE BasketId = $id; DELETE FROM Baskets WHERE Id = $id;";
        command.Parameters.AddWithValue("$id", basketId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
