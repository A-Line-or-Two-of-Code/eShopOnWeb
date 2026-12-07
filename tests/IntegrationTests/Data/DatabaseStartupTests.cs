#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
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
