#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.eShopWeb.ApplicationCore.Entities;
using Microsoft.eShopWeb.Infrastructure.Data;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Data;

public class DatabaseStartupTests
{
    private const string SeedingFailureMessage = "An error occurred seeding the DB.";

    [Fact]
    public async Task WaitModeAgainstAnEmptyCatalogGivesUpWithoutSeedingOrLoggingASeedingFailure()
    {
        await using var services = NewDatabaseStartupServices();
        var logger = new DatabaseStartupRecordingLogger();

        var shouldServe = await DatabaseStartup.RunAsync(services, DatabaseSeedingMode.WaitForSeedThenServe,
            logger, maxWaitAttempts: 3, waitDelay: TimeSpan.Zero, CancellationToken.None);

        Assert.False(shouldServe);
        Assert.Equal(0, await CountCatalogItemsAsync(services));
        Assert.Equal(0, await CountIdentityUsersAndRolesAsync(services));
        Assert.DoesNotContain(SeedingFailureMessage, logger.Messages);
    }

    [Fact]
    public async Task WaitModeAgainstASeededCatalogServesWithoutWritingRows()
    {
        await using var services = NewDatabaseStartupServices();
        await DatabaseStartup.RunAsync(services, DatabaseSeedingMode.SeedThenServe,
            new DatabaseStartupRecordingLogger(), CancellationToken.None);
        var itemsBefore = await CountCatalogItemsAsync(services);

        var shouldServe = await DatabaseStartup.RunAsync(services, DatabaseSeedingMode.WaitForSeedThenServe,
            new DatabaseStartupRecordingLogger(), maxWaitAttempts: 1, waitDelay: TimeSpan.Zero, CancellationToken.None);

        Assert.True(shouldServe);
        Assert.Equal(itemsBefore, await CountCatalogItemsAsync(services));
    }

    [Fact]
    public async Task SeedModeSeedsTheCatalogAndServes()
    {
        await using var services = NewDatabaseStartupServices();
        var logger = new DatabaseStartupRecordingLogger();

        var shouldServe = await DatabaseStartup.RunAsync(services, DatabaseSeedingMode.SeedThenServe,
            logger, CancellationToken.None);

        Assert.True(shouldServe);
        Assert.Equal(12, await CountCatalogItemsAsync(services));
        Assert.DoesNotContain(SeedingFailureMessage, logger.Messages);
    }

    [Fact]
    public async Task WaitUntilAsyncReturnsTrueOnTheThirdProbe()
    {
        var probes = 0;

        var ready = await DatabaseStartup.WaitUntilAsync(
            _ => Task.FromResult(++probes == 3), maxAttempts: 5, TimeSpan.Zero, CancellationToken.None);

        Assert.True(ready);
        Assert.Equal(3, probes);
    }

    [Fact]
    public void ModeFromAnEmptyConfigurationIsSeedThenServe()
    {
        Assert.Equal(DatabaseSeedingMode.SeedThenServe, DatabaseStartup.ModeFrom(DatabaseStartupConfiguration(null)));
    }

    [Fact]
    public void ModeFromParsesWaitForSeedThenServe()
    {
        Assert.Equal(DatabaseSeedingMode.WaitForSeedThenServe,
            DatabaseStartup.ModeFrom(DatabaseStartupConfiguration("WaitForSeedThenServe")));
    }

    [Fact]
    public void ModeFromAnUnknownValueThrowsNamingTheKey()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            DatabaseStartup.ModeFrom(DatabaseStartupConfiguration("Bogus")));

        Assert.Contains(DatabaseStartup.ModeConfigurationKey, error.Message);
    }

    // The in-memory provider has no migrations, so these cases use SQLite to drive the
    // pending-migrations checks and the "table not created yet" path of the readiness probe.
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public async Task WaitModeOnARelationalDatabaseServesOnlyOnceBothAreMigratedAndTheCatalogHasItems(
        bool catalogMigrated, bool identityMigrated, bool catalogHasItems)
    {
        await using var databases = await DatabaseStartupSqliteDatabases.CreateAsync();
        if (catalogMigrated)
        {
            await databases.MarkAllMigrationsAppliedAsync<CatalogContext>();
        }
        if (identityMigrated)
        {
            await databases.MarkAllMigrationsAppliedAsync<AppIdentityDbContext>();
        }
        if (catalogHasItems)
        {
            await databases.AddCatalogRowAsync();
        }
        await databases.AddSampleAccountsAsync();

        var shouldServe = await DatabaseStartup.RunAsync(databases.Services, DatabaseSeedingMode.WaitForSeedThenServe,
            new DatabaseStartupRecordingLogger(), maxWaitAttempts: 2, waitDelay: TimeSpan.Zero, CancellationToken.None);

        Assert.False(shouldServe);
    }

    [Fact]
    public async Task WaitModeOnARelationalDatabaseServesWhenBothAreMigratedAndTheCatalogHasItems()
    {
        await using var databases = await DatabaseStartupSqliteDatabases.CreateAsync();
        await databases.MarkAllMigrationsAppliedAsync<CatalogContext>();
        await databases.MarkAllMigrationsAppliedAsync<AppIdentityDbContext>();
        await databases.AddCatalogRowAsync();
        await databases.AddSampleAccountsAsync();

        var shouldServe = await DatabaseStartup.RunAsync(databases.Services, DatabaseSeedingMode.WaitForSeedThenServe,
            new DatabaseStartupRecordingLogger(), maxWaitAttempts: 1, waitDelay: TimeSpan.Zero, CancellationToken.None);

        Assert.True(shouldServe);
    }

    // The seeding host ignores a failed demo user creation and still assigns the
    // administrator role, so that role alone must not count as seeded.
    [Fact]
    public async Task WaitModeOnARelationalDatabaseWaitsUntilTheDemoUserExists()
    {
        await using var databases = await DatabaseStartupSqliteDatabases.CreateAsync();
        await databases.MarkAllMigrationsAppliedAsync<CatalogContext>();
        await databases.MarkAllMigrationsAppliedAsync<AppIdentityDbContext>();
        await databases.AddCatalogRowAsync();
        await databases.AddAdminInAdministratorsRoleAsync();

        var shouldServe = await DatabaseStartup.RunAsync(databases.Services, DatabaseSeedingMode.WaitForSeedThenServe,
            new DatabaseStartupRecordingLogger(), maxWaitAttempts: 2, waitDelay: TimeSpan.Zero, CancellationToken.None);

        Assert.False(shouldServe);
    }

    // Identity migrations are applied before the seeding host creates the sample users,
    // so migrated tables alone must not count as seeded.
    [Fact]
    public async Task WaitModeOnARelationalDatabaseWaitsUntilTheAdministratorIsInItsRole()
    {
        await using var databases = await DatabaseStartupSqliteDatabases.CreateAsync();
        await databases.MarkAllMigrationsAppliedAsync<CatalogContext>();
        await databases.MarkAllMigrationsAppliedAsync<AppIdentityDbContext>();
        await databases.AddCatalogRowAsync();
        await databases.CreateIdentityTablesAsync();

        var shouldServe = await DatabaseStartup.RunAsync(databases.Services, DatabaseSeedingMode.WaitForSeedThenServe,
            new DatabaseStartupRecordingLogger(), maxWaitAttempts: 2, waitDelay: TimeSpan.Zero, CancellationToken.None);

        Assert.False(shouldServe);
    }

    private static IConfiguration DatabaseStartupConfiguration(string? mode)
    {
        var values = new Dictionary<string, string?>();
        if (mode is not null)
        {
            values[DatabaseStartup.ModeConfigurationKey] = mode;
        }

        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private static ServiceProvider NewDatabaseStartupServices()
    {
        var suffix = Guid.NewGuid();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<CatalogContext>(o => o.UseInMemoryDatabase($"DatabaseStartupCatalog-{suffix}"));
        services.AddDbContext<AppIdentityDbContext>(o => o.UseInMemoryDatabase($"DatabaseStartupIdentity-{suffix}"));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<IdentityRole>()
            .AddEntityFrameworkStores<AppIdentityDbContext>();
        return services.BuildServiceProvider();
    }

    private static async Task<int> CountCatalogItemsAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<CatalogContext>();
        return await context.Set<CatalogItem>().CountAsync();
    }

    /// <summary>
    /// Two empty SQLite databases, one per context, kept open for the test. Migration history is
    /// written with the provider's own history scripts, so no SQL Server migration has to run here.
    /// </summary>
    private sealed class DatabaseStartupSqliteDatabases : IAsyncDisposable
    {
        private readonly SqliteConnection _catalogConnection;
        private readonly SqliteConnection _identityConnection;

        private DatabaseStartupSqliteDatabases(SqliteConnection catalogConnection, SqliteConnection identityConnection)
        {
            _catalogConnection = catalogConnection;
            _identityConnection = identityConnection;

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<CatalogContext>(o => o.UseSqlite(catalogConnection));
            services.AddDbContext<AppIdentityDbContext>(o => o.UseSqlite(identityConnection));
            Services = services.BuildServiceProvider();
        }

        public ServiceProvider Services { get; }

        public static async Task<DatabaseStartupSqliteDatabases> CreateAsync()
        {
            var catalogConnection = new SqliteConnection("DataSource=:memory:");
            var identityConnection = new SqliteConnection("DataSource=:memory:");
            await catalogConnection.OpenAsync();
            await identityConnection.OpenAsync();
            return new DatabaseStartupSqliteDatabases(catalogConnection, identityConnection);
        }

        public async Task MarkAllMigrationsAppliedAsync<TContext>() where TContext : DbContext
        {
            using var scope = Services.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<TContext>().Database;
            var history = database.GetService<IHistoryRepository>();
            await database.ExecuteSqlRawAsync(history.GetCreateScript());
            foreach (var migrationId in database.GetMigrations())
            {
                await database.ExecuteSqlRawAsync(history.GetInsertScript(new HistoryRow(migrationId, "test")));
            }
        }

        // The readiness probe only asks whether the catalog table holds a row,
        // so a one-column table is enough to stand in for the seeded catalog.
        public async Task AddCatalogRowAsync()
        {
            using var scope = Services.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<CatalogContext>().Database;
            await database.ExecuteSqlRawAsync("CREATE TABLE \"Catalog\" (\"Id\" INTEGER NOT NULL)");
            await database.ExecuteSqlRawAsync("INSERT INTO \"Catalog\" (\"Id\") VALUES (1)");
        }

        // Only the columns the readiness probe joins on, standing in for the Identity schema.
        public async Task CreateIdentityTablesAsync()
        {
            using var scope = Services.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>().Database;
            await database.ExecuteSqlRawAsync(
                "CREATE TABLE \"AspNetUsers\" (\"Id\" TEXT NOT NULL PRIMARY KEY, \"NormalizedUserName\" TEXT NULL)");
            await database.ExecuteSqlRawAsync(
                "CREATE TABLE \"AspNetRoles\" (\"Id\" TEXT NOT NULL PRIMARY KEY, \"NormalizedName\" TEXT NULL)");
            await database.ExecuteSqlRawAsync(
                "CREATE TABLE \"AspNetUserRoles\" (\"UserId\" TEXT NOT NULL, \"RoleId\" TEXT NOT NULL)");
        }

        public async Task AddAdminInAdministratorsRoleAsync()
        {
            await CreateIdentityTablesAsync();
            using var scope = Services.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>().Database;
            await database.ExecuteSqlRawAsync(
                "INSERT INTO \"AspNetUsers\" (\"Id\", \"NormalizedUserName\") VALUES ('u1', {0})",
                AppIdentityDbContextSeed.AdminUserName.ToUpperInvariant());
            await database.ExecuteSqlRawAsync(
                "INSERT INTO \"AspNetRoles\" (\"Id\", \"NormalizedName\") VALUES ('r1', {0})",
                BlazorShared.Authorization.Constants.Roles.ADMINISTRATORS.ToUpperInvariant());
            await database.ExecuteSqlRawAsync(
                "INSERT INTO \"AspNetUserRoles\" (\"UserId\", \"RoleId\") VALUES ('u1', 'r1')");
        }

        public async Task AddSampleAccountsAsync()
        {
            await AddAdminInAdministratorsRoleAsync();
            using var scope = Services.CreateScope();
            var database = scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>().Database;
            await database.ExecuteSqlRawAsync(
                "INSERT INTO \"AspNetUsers\" (\"Id\", \"NormalizedUserName\") VALUES ('u2', {0})",
                AppIdentityDbContextSeed.DemoUserName.ToUpperInvariant());
        }

        public async ValueTask DisposeAsync()
        {
            await Services.DisposeAsync();
            await _catalogConnection.DisposeAsync();
            await _identityConnection.DisposeAsync();
        }
    }

    private static async Task<int> CountIdentityUsersAndRolesAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>();
        return await context.Users.CountAsync() + await context.Roles.CountAsync();
    }

    private sealed class DatabaseStartupRecordingLogger : ILogger
    {
        public List<string> Messages { get; } = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}
