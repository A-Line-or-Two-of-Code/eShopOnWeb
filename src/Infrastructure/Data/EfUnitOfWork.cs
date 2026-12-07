using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Exceptions;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;

namespace Microsoft.eShopWeb.Infrastructure.Data;

public class EfUnitOfWork : IUnitOfWork
{
    private readonly CatalogContext _context;
    private readonly IAppLogger<EfUnitOfWork> _logger;

    public EfUnitOfWork(CatalogContext context, IAppLogger<EfUnitOfWork> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken = default)
    {
        // The in-memory provider, used when UseOnlyInMemoryDatabase is set, cannot run a
        // transaction. Each save in the work would commit on its own, so a failure partway
        // could keep an order beside a basket that can be ordered again. Refuse before any write.
        if (!_context.Database.IsRelational())
        {
            _logger.LogWarning("Refused a transactional write: the catalog database provider does not support transactions.");
            throw new TransactionsNotSupportedException(
                "This operation needs a catalog database that supports transactions. The in-memory database (UseOnlyInMemoryDatabase) does not.");
        }

        // Entities this request loaded earlier can hold values another request has since
        // changed, and EF keeps those values when a later query returns the same rows.
        // Clearing them makes the work read the rows as they stand now.
        _context.ChangeTracker.Clear();

        // No execution strategy wraps this: the work is not safe to replay, and EF refuses a
        // user transaction if a retrying strategy is ever configured.
        await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
        var result = await RunTranslatingConflictsAsync(work, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    private static async Task<T> RunTranslatingConflictsAsync<T>(Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        try
        {
            return await work(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new ConcurrencyConflictException(exception);
        }
    }
}
