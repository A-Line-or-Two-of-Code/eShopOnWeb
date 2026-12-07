using Microsoft.EntityFrameworkCore;

namespace Microsoft.eShopWeb.Infrastructure.Data;

/// <summary>
/// Tells whether a failed save was rejected by a unique index. Each database provider reports
/// this with its own error codes, so each provider needs its own implementation.
/// </summary>
public interface IDuplicateKeyDetector
{
    bool IsDuplicateKey(DbUpdateException exception);
}
