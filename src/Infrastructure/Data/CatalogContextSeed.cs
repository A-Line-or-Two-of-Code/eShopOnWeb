using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Entities;
using Microsoft.Extensions.Logging;

namespace Microsoft.eShopWeb.Infrastructure.Data;

public class CatalogContextSeed
{
    private const int DefaultMaxRetries = 10;
    private static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromSeconds(5);

    public static Task SeedAsync(CatalogContext catalogContext, ILogger logger) =>
        SeedAsync(catalogContext, logger, DefaultMaxRetries, DefaultRetryDelay);

    /// <summary>
    /// Migrates and seeds the catalog, retrying transient failures such as a database that is still starting.
    /// Throws only when the last of <paramref name="maxRetries"/> + 1 attempts fails.
    /// </summary>
    public static async Task SeedAsync(CatalogContext catalogContext,
        ILogger logger,
        int maxRetries,
        TimeSpan retryDelay)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxRetries);

        for (var attempt = 0; ; attempt++)
        {
            var seededEntities = new List<object>();
            try
            {
                await SeedOnceAsync(catalogContext, seededEntities);
                return;
            }
            catch (Exception ex) when (attempt < maxRetries)
            {
                // A failed save leaves this attempt's rows tracked as Added. Detaching only
                // those keeps the next attempt from saving them twice, and leaves any other
                // changes the caller is tracking in place.
                foreach (var entity in seededEntities)
                {
                    catalogContext.Entry(entity).State = EntityState.Detached;
                }

                logger.LogWarning(ex,
                    "Seeding the catalog failed on attempt {Attempt} of {MaxAttempts}; retrying in {RetryDelay}.",
                    attempt + 1, maxRetries + 1, retryDelay);
                await Task.Delay(retryDelay);
            }
        }
    }

    private static async Task SeedOnceAsync(CatalogContext catalogContext, List<object> seededEntities)
    {
        if (catalogContext.Database.IsSqlServer())
        {
            catalogContext.Database.Migrate();
        }

        if (!await catalogContext.CatalogBrands.AnyAsync())
        {
            await AddAndSaveAsync(catalogContext, GetPreconfiguredCatalogBrands(), seededEntities);
        }

        if (!await catalogContext.CatalogTypes.AnyAsync())
        {
            await AddAndSaveAsync(catalogContext, GetPreconfiguredCatalogTypes(), seededEntities);
        }

        if (!await catalogContext.CatalogItems.AnyAsync())
        {
            await AddAndSaveAsync(catalogContext, GetPreconfiguredItems(), seededEntities);
        }
    }

    private static async Task AddAndSaveAsync<TEntity>(CatalogContext catalogContext,
        IEnumerable<TEntity> entities,
        List<object> seededEntities) where TEntity : class
    {
        var batch = entities.ToList();
        seededEntities.AddRange(batch);
        await catalogContext.Set<TEntity>().AddRangeAsync(batch);
        await catalogContext.SaveChangesAsync();
    }

    static IEnumerable<CatalogBrand> GetPreconfiguredCatalogBrands()
    {
        return new List<CatalogBrand>
            {
                new("Azure"),
                new(".NET"),
                new("Visual Studio"),
                new("SQL Server"),
                new("Other")
            };
    }

    static IEnumerable<CatalogType> GetPreconfiguredCatalogTypes()
    {
        return new List<CatalogType>
            {
                new("Mug"),
                new("T-Shirt"),
                new("Sheet"),
                new("USB Memory Stick")
            };
    }

    static IEnumerable<CatalogItem> GetPreconfiguredItems()
    {
        return new List<CatalogItem>
            {
                new(2,2, ".NET Bot Black Sweatshirt", ".NET Bot Black Sweatshirt", 19.5M,  "http://catalogbaseurltobereplaced/images/products/1.png"),
                new(1,2, ".NET Black & White Mug", ".NET Black & White Mug", 8.50M, "http://catalogbaseurltobereplaced/images/products/2.png"),
                new(2,5, "Prism White T-Shirt", "Prism White T-Shirt", 12,  "http://catalogbaseurltobereplaced/images/products/3.png"),
                new(2,2, ".NET Foundation Sweatshirt", ".NET Foundation Sweatshirt", 12, "http://catalogbaseurltobereplaced/images/products/4.png"),
                new(3,5, "Roslyn Red Sheet", "Roslyn Red Sheet", 8.5M, "http://catalogbaseurltobereplaced/images/products/5.png"),
                new(2,2, ".NET Blue Sweatshirt", ".NET Blue Sweatshirt", 12, "http://catalogbaseurltobereplaced/images/products/6.png"),
                new(2,5, "Roslyn Red T-Shirt", "Roslyn Red T-Shirt",  12, "http://catalogbaseurltobereplaced/images/products/7.png"),
                new(2,5, "Kudu Purple Sweatshirt", "Kudu Purple Sweatshirt", 8.5M, "http://catalogbaseurltobereplaced/images/products/8.png"),
                new(1,5, "Cup<T> White Mug", "Cup<T> White Mug", 12, "http://catalogbaseurltobereplaced/images/products/9.png"),
                new(3,2, ".NET Foundation Sheet", ".NET Foundation Sheet", 12, "http://catalogbaseurltobereplaced/images/products/10.png"),
                new(3,2, "Cup<T> Sheet", "Cup<T> Sheet", 8.5M, "http://catalogbaseurltobereplaced/images/products/11.png"),
                new(2,5, "Prism White TShirt", "Prism White TShirt", 12, "http://catalogbaseurltobereplaced/images/products/12.png")
            };
    }
}
