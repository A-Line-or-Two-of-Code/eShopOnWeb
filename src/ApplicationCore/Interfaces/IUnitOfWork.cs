using System;
using System.Threading;
using System.Threading.Tasks;

namespace Microsoft.eShopWeb.ApplicationCore.Interfaces;

public interface IUnitOfWork
{
    /// <summary>
    /// Runs <paramref name="work"/> so that every save it makes commits together, or none does.
    /// The work starts with nothing tracked, so its reads return current rows.
    /// Throws <see cref="Exceptions.ConcurrencyConflictException"/> when a save finds that a row
    /// it updates or deletes no longer exists. Throws <see cref="Exceptions.TransactionsNotSupportedException"/>, before
    /// the work runs, when the database cannot commit the saves together.
    /// </summary>
    Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken = default);
}
