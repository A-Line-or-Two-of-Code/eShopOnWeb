using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.eShopWeb.ApplicationCore.Entities;
using Microsoft.eShopWeb.Infrastructure.Data;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Data;

public class CatalogContextSeedTests
{
    private const int SeededBrandCount = 5;
    private const int SeededTypeCount = 4;
    private const int SeededItemCount = 12;

    [Fact]
    public async Task SeedAsyncRecoversFromATransientSaveFailureWithoutDuplicatingRows()
    {
        var failFirstSave = new CatalogSeedFailingSaveInterceptor(failuresBeforeSuccess: 1);
        var options = NewCatalogSeedOptions(failFirstSave);

        await using (var context = new CatalogContext(options))
        {
            await CatalogContextSeed.SeedAsync(context, NullLogger.Instance, maxRetries: 3, retryDelay: TimeSpan.Zero);
        }

        Assert.Equal(1, failFirstSave.FailuresThrown);
        await AssertSeededCountsAsync(options);
    }

    [Fact]
    public async Task SeedAsyncThrowsAfterTheLastAttemptFails()
    {
        const int maxRetries = 2;
        var alwaysFail = new CatalogSeedFailingSaveInterceptor(failuresBeforeSuccess: int.MaxValue);
        await using var context = new CatalogContext(NewCatalogSeedOptions(alwaysFail));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CatalogContextSeed.SeedAsync(context, NullLogger.Instance, maxRetries, TimeSpan.Zero));

        Assert.Equal(maxRetries + 1, alwaysFail.FailuresThrown);
    }

    [Fact]
    public async Task SeedAsyncAddsOnlyTheTablesThatAreStillEmpty()
    {
        var options = NewCatalogSeedOptions();
        await using (var context = new CatalogContext(options))
        {
            context.CatalogBrands.AddRange(new CatalogBrand("Azure"), new CatalogBrand(".NET"),
                new CatalogBrand("Visual Studio"), new CatalogBrand("SQL Server"), new CatalogBrand("Other"));
            await context.SaveChangesAsync();
        }

        await using (var context = new CatalogContext(options))
        {
            await CatalogContextSeed.SeedAsync(context, NullLogger.Instance, maxRetries: 0, retryDelay: TimeSpan.Zero);
        }

        await AssertSeededCountsAsync(options);
    }

    [Fact]
    public async Task SeedAsyncRunTwiceKeepsOneCopyOfTheSeedRows()
    {
        var options = NewCatalogSeedOptions();

        for (var run = 0; run < 2; run++)
        {
            await using var context = new CatalogContext(options);
            await CatalogContextSeed.SeedAsync(context, NullLogger.Instance);
        }

        await AssertSeededCountsAsync(options);
    }

    [Fact]
    public async Task SeedAsyncKeepsTheCallersPendingChanges()
    {
        var options = NewCatalogSeedOptions();
        await using (var setup = new CatalogContext(options))
        {
            await CatalogContextSeed.SeedAsync(setup, NullLogger.Instance);
        }

        await using var context = new CatalogContext(options);
        context.CatalogBrands.Add(new CatalogBrand("Pending brand"));
        await CatalogContextSeed.SeedAsync(context, NullLogger.Instance);
        await context.SaveChangesAsync();

        Assert.Equal(SeededBrandCount + 1, await context.CatalogBrands.CountAsync());
    }

    private static DbContextOptions<CatalogContext> NewCatalogSeedOptions(params IInterceptor[] interceptors) =>
        new DbContextOptionsBuilder<CatalogContext>()
            .UseInMemoryDatabase($"CatalogContextSeed-{Guid.NewGuid()}")
            .AddInterceptors(interceptors)
            .Options;

    private static async Task AssertSeededCountsAsync(DbContextOptions<CatalogContext> options)
    {
        await using var context = new CatalogContext(options);
        Assert.Equal(SeededBrandCount, await context.CatalogBrands.CountAsync());
        Assert.Equal(SeededTypeCount, await context.CatalogTypes.CountAsync());
        Assert.Equal(SeededItemCount, await context.CatalogItems.CountAsync());
    }

    /// <summary>Fails the first saves before anything is written, as a connection drop would.</summary>
    private sealed class CatalogSeedFailingSaveInterceptor(int failuresBeforeSuccess) : SaveChangesInterceptor
    {
        public int FailuresThrown { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (FailuresThrown < failuresBeforeSuccess)
            {
                FailuresThrown++;
                throw new InvalidOperationException("Simulated transient failure while saving the catalog seed.");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
