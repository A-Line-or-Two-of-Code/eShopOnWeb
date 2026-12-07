using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.eShopWeb.ApplicationCore.Entities;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.ApplicationCore.Services;
using Microsoft.eShopWeb.Infrastructure.Data;
using Moq;

namespace Microsoft.eShopWeb.IntegrationTests.Checkout;

/// <summary>
/// A SQLite database in a temporary file. Unlike the in-memory provider, SQLite enforces
/// transactions and foreign keys, and several connections can open the same file, so each
/// simulated request can get its own context and connection.
/// </summary>
public sealed class SqliteCheckoutDatabase : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"checkout-{Guid.NewGuid():N}.db");

    public SqliteCheckoutDatabase()
    {
        using var context = CreateContext();
        context.Database.EnsureCreated();
    }

    public CatalogContext CreateContext(params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<CatalogContext>()
            .UseSqlite($"Data Source={_path}")
            .AddInterceptors(interceptors)
            .Options;
        return new SqliteCatalogContext(options);
    }

    /// <summary>
    /// The production model keeps SQL Server hi-lo sequences for catalog keys. SQLite has no
    /// sequences, so this context drops them and lets SQLite generate those keys itself.
    /// </summary>
    private sealed class SqliteCatalogContext : CatalogContext
    {
        public SqliteCatalogContext(DbContextOptions<CatalogContext> options) : base(options)
        {
        }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            foreach (var sequence in builder.Model.GetSequences().ToList())
            {
                builder.Model.RemoveSequence(sequence.Name, sequence.Schema);
            }
        }
    }

    public ICheckoutService CreateCheckoutService(CatalogContext context) => CreateCheckoutServiceOn(context);

    /// <summary>Builds checkout the way the app wires it, on any catalog context.</summary>
    public static ICheckoutService CreateCheckoutServiceOn(CatalogContext context)
    {
        var basketRepository = new EfRepository<Basket>(context);
        var orderService = new OrderService(basketRepository,
            new EfRepository<CatalogItem>(context),
            new EfRepository<Order>(context),
            new UriComposer(new CatalogSettings()));
        var basketService = new BasketService(basketRepository,
            new EfBuyerBasketStore(context, new SqliteDuplicateKeyDetector()),
            new Mock<IAppLogger<BasketService>>().Object);
        var unitOfWork = new EfUnitOfWork(context, new Mock<IAppLogger<EfUnitOfWork>>().Object);
        return new CheckoutService(unitOfWork, basketRepository, orderService, basketService);
    }

    /// <summary>Adds a catalog item and returns its id.</summary>
    public int SeedCatalogItem(string name, decimal price)
    {
        using var context = CreateContext();
        var brand = new CatalogBrand("Test brand");
        var type = new CatalogType("Test type");
        context.CatalogBrands.Add(brand);
        context.CatalogTypes.Add(type);
        context.SaveChanges();

        var item = new CatalogItem(type.Id, brand.Id, name, name, price, "http://catalogbaseurltobereplaced/images/products/1.png");
        context.CatalogItems.Add(item);
        context.SaveChanges();
        return item.Id;
    }

    /// <summary>Adds a basket with one line per catalog item and returns it with its generated ids.</summary>
    public async Task<Basket> SeedBasketAsync(string buyerId, params (int CatalogItemId, decimal UnitPrice, int Quantity)[] lines)
    {
        await using var context = CreateContext();
        var basket = new Basket(buyerId);
        foreach (var line in lines)
        {
            basket.AddItem(line.CatalogItemId, line.UnitPrice, line.Quantity);
        }
        context.Baskets.Add(basket);
        await context.SaveChangesAsync();
        return basket;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
    }
}
