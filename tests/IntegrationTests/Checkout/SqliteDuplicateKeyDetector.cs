#nullable enable

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.Infrastructure.Data;

namespace Microsoft.eShopWeb.IntegrationTests.Checkout;

/// <summary>Recognises a unique-index violation reported by SQLite, for tests on a SQLite file.</summary>
public sealed class SqliteDuplicateKeyDetector : IDuplicateKeyDetector
{
    // SQLITE_CONSTRAINT_UNIQUE: an insert or update broke a unique index.
    private const int UniqueConstraintFailed = 2067;

    public bool IsDuplicateKey(DbUpdateException exception) =>
        exception.InnerException is SqliteException { SqliteExtendedErrorCode: UniqueConstraintFailed };
}
