using System;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.eShopWeb.Infrastructure.Data;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.eShopWeb.Web.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Microsoft.eShopWeb.FunctionalTests.Web;

public class TestApplication : WebApplicationFactory<IBasketViewModelService>
{
    private readonly string _environment = "Development";

    // Checkout needs a database that supports transactions, which the in-memory provider does
    // not, so the catalog lives in a temporary SQLite file. Pooling is off so that no pooled
    // connection keeps the file open when it is deleted.
    private readonly string _catalogDatabasePath = Path.Combine(Path.GetTempPath(), $"functional-catalog-{Guid.NewGuid():N}.db");

    protected override IHost CreateHost(IHostBuilder builder)
    {
        builder.UseEnvironment(_environment);

        // Add mock/test services to the builder here
        builder.ConfigureServices(services =>
        {
            ConfigureCatalogDatabase(services);
            services.AddScoped(sp =>
            {
                // Replace SQLite with in-memory database for tests
                return new DbContextOptionsBuilder<AppIdentityDbContext>()
                .UseInMemoryDatabase("Identity")
                .UseApplicationServiceProvider(sp)
                .Options;
            });
        });

        return base.CreateHost(builder);
    }

    /// <summary>
    /// Registers the catalog database. These registrations run after the app's own and after
    /// ConfigureTestServices, so a fixture that needs another catalog database overrides this.
    /// </summary>
    protected virtual void ConfigureCatalogDatabase(IServiceCollection services)
    {
        using (var catalogContext = new CatalogContext(CreateCatalogOptions(new DbContextOptionsBuilder<CatalogContext>())))
        {
            catalogContext.Database.EnsureCreated();
        }

        services.AddScoped(sp => CreateCatalogOptions(
            new DbContextOptionsBuilder<CatalogContext>().UseApplicationServiceProvider(sp)));
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        File.Delete(_catalogDatabasePath);
    }

    private DbContextOptions<CatalogContext> CreateCatalogOptions(DbContextOptionsBuilder<CatalogContext> builder) =>
        builder
            .UseSqlite($"Data Source={_catalogDatabasePath};Pooling=False")
            .ReplaceService<IModelCustomizer, SqliteCatalogModelCustomizer>()
            .Options;

    /// <summary>
    /// The production model keeps SQL Server hi-lo sequences for catalog keys. SQLite has no
    /// sequences, so this drops them and lets SQLite generate those keys itself.
    /// </summary>
    private sealed class SqliteCatalogModelCustomizer : RelationalModelCustomizer
    {
        public SqliteCatalogModelCustomizer(ModelCustomizerDependencies dependencies) : base(dependencies)
        {
        }

        public override void Customize(ModelBuilder modelBuilder, DbContext context)
        {
            base.Customize(modelBuilder, context);
            foreach (var sequence in modelBuilder.Model.GetSequences().ToList())
            {
                modelBuilder.Model.RemoveSequence(sequence.Name, sequence.Schema);
            }
        }
    }
}
