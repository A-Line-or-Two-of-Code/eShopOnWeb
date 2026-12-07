using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.Infrastructure.Data;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Data;

// Database.Migrate() throws on SQL Server when the model and the migrations snapshot differ,
// and the in-memory test hosts never call it, so these tests compare them directly.
// UseSqlServer() without a connection string never opens a connection.
public class PendingModelChangesTests
{
    [Fact]
    public void CatalogContextModelMatchesMigrationsSnapshot()
    {
        var options = new DbContextOptionsBuilder<CatalogContext>()
            .UseSqlServer()
            .Options;
        using var catalogContext = new CatalogContext(options);

        Assert.False(catalogContext.Database.HasPendingModelChanges());
    }

    [Fact]
    public void AppIdentityDbContextModelMatchesMigrationsSnapshot()
    {
        var options = new DbContextOptionsBuilder<AppIdentityDbContext>()
            .UseSqlServer()
            .Options;
        using var identityContext = new AppIdentityDbContext(options);

        Assert.False(identityContext.Database.HasPendingModelChanges());
    }
}
