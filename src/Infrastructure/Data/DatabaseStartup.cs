using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Microsoft.eShopWeb.Infrastructure.Data;

/// <summary>What a host does with the catalog and identity databases before it starts serving.</summary>
public enum DatabaseSeedingMode
{
    /// <summary>Apply migrations and seed both databases, then serve even if seeding failed.</summary>
    SeedThenServe,

    /// <summary>
    /// Leave migrations and seeding to another host, and serve only once that host has finished,
    /// so two hosts never migrate the same database at the same time.
    /// </summary>
    WaitForSeedThenServe,
}

public static class DatabaseStartup
{
    public const string ModeConfigurationKey = "DatabaseSeeding:Mode";

    private const int DefaultMaxWaitAttempts = 60;
    private static readonly TimeSpan DefaultWaitDelay = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Reads <see cref="ModeConfigurationKey"/>; a missing value means <see cref="DatabaseSeedingMode.SeedThenServe"/>.
    /// An unknown value throws, so a typo cannot silently make two hosts migrate at once.
    /// </summary>
    public static DatabaseSeedingMode ModeFrom(IConfiguration configuration)
    {
        var value = configuration[ModeConfigurationKey];
        if (string.IsNullOrWhiteSpace(value))
        {
            return DatabaseSeedingMode.SeedThenServe;
        }

        foreach (var mode in Enum.GetValues<DatabaseSeedingMode>())
        {
            if (string.Equals(mode.ToString(), value.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return mode;
            }
        }

        throw new InvalidOperationException(
            $"The '{ModeConfigurationKey}' setting has the unknown value '{value}'. " +
            $"Use one of: {string.Join(", ", Enum.GetNames<DatabaseSeedingMode>())}.");
    }

    public static Task<bool> RunAsync(IServiceProvider services,
        DatabaseSeedingMode mode,
        ILogger logger,
        CancellationToken cancellationToken) =>
        RunAsync(services, mode, logger, DefaultMaxWaitAttempts, DefaultWaitDelay, cancellationToken);

    /// <summary>
    /// Prepares the databases for the given mode and returns whether the host should go on to serve.
    /// It returns false only when <see cref="DatabaseSeedingMode.WaitForSeedThenServe"/> gives up waiting.
    /// </summary>
    public static async Task<bool> RunAsync(IServiceProvider services,
        DatabaseSeedingMode mode,
        ILogger logger,
        int maxWaitAttempts,
        TimeSpan waitDelay,
        CancellationToken cancellationToken)
    {
        switch (mode)
        {
            case DatabaseSeedingMode.SeedThenServe:
                await SeedAsync(services, logger);
                return true;
            case DatabaseSeedingMode.WaitForSeedThenServe:
                return await WaitForSeedAsync(services, logger, maxWaitAttempts, waitDelay, cancellationToken);
            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown database seeding mode.");
        }
    }

    /// <summary>Calls <paramref name="isReady"/> up to <paramref name="maxAttempts"/> times, waiting between calls.</summary>
    public static async Task<bool> WaitUntilAsync(Func<CancellationToken, Task<bool>> isReady,
        int maxAttempts,
        TimeSpan delay,
        CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxAttempts);

        for (var attempt = 1; ; attempt++)
        {
            if (await isReady(cancellationToken))
            {
                return true;
            }

            if (attempt == maxAttempts)
            {
                return false;
            }

            await Task.Delay(delay, cancellationToken);
        }
    }

    private static async Task SeedAsync(IServiceProvider services, ILogger logger)
    {
        logger.LogInformation("Seeding Database...");

        using var scope = services.CreateScope();
        var scopedProvider = scope.ServiceProvider;
        try
        {
            var catalogContext = scopedProvider.GetRequiredService<CatalogContext>();
            await CatalogContextSeed.SeedAsync(catalogContext, logger);

            var userManager = scopedProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var roleManager = scopedProvider.GetRequiredService<RoleManager<IdentityRole>>();
            var identityContext = scopedProvider.GetRequiredService<AppIdentityDbContext>();
            await AppIdentityDbContextSeed.SeedAsync(identityContext, userManager, roleManager);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "An error occurred seeding the DB.");
        }
    }

    private static async Task<bool> WaitForSeedAsync(IServiceProvider services,
        ILogger logger,
        int maxWaitAttempts,
        TimeSpan waitDelay,
        CancellationToken cancellationToken)
    {
        logger.LogInformation("Waiting for another host to migrate and seed the database...");

        var ready = await WaitUntilAsync(
            token => IsSeededAsync(services, logger, token), maxWaitAttempts, waitDelay, cancellationToken);

        if (!ready)
        {
            logger.LogError(
                "The database was not migrated and seeded after {Attempts} checks {WaitDelay} apart. " +
                "With {SettingKey} set to {Mode}, another host must apply the migrations and seed the catalog.",
                maxWaitAttempts, waitDelay, ModeConfigurationKey, DatabaseSeedingMode.WaitForSeedThenServe);
        }

        return ready;
    }

    private static async Task<bool> IsSeededAsync(IServiceProvider services, ILogger logger, CancellationToken cancellationToken)
    {
        using var scope = services.CreateScope();
        var catalogContext = scope.ServiceProvider.GetRequiredService<CatalogContext>();
        var identityContext = scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>();
        try
        {
            return !await HasPendingMigrationsAsync(catalogContext, cancellationToken)
                && !await HasPendingMigrationsAsync(identityContext, cancellationToken)
                && await catalogContext.CatalogItems.AnyAsync(cancellationToken)
                && await SampleAccountsExistAsync(identityContext, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The seeding host may still be creating the database or its tables;
            // treat that as "not ready yet" and check again after the delay.
            logger.LogDebug(ex, "The database is not ready yet.");
            return false;
        }
    }

    // The seeding host ignores a failed user creation, so check every account the
    // sign-in page advertises: the demo user, and the administrator in its role.
    private static async Task<bool> SampleAccountsExistAsync(AppIdentityDbContext identityContext,
        CancellationToken cancellationToken)
    {
        var demoUserName = AppIdentityDbContextSeed.DemoUserName.ToUpperInvariant();
        var adminUserName = AppIdentityDbContextSeed.AdminUserName.ToUpperInvariant();
        var administratorsRole = BlazorShared.Authorization.Constants.Roles.ADMINISTRATORS.ToUpperInvariant();

        return await identityContext.Users.AnyAsync(user => user.NormalizedUserName == demoUserName, cancellationToken)
            && await (from userRole in identityContext.UserRoles
                      join user in identityContext.Users on userRole.UserId equals user.Id
                      join role in identityContext.Roles on userRole.RoleId equals role.Id
                      where user.NormalizedUserName == adminUserName && role.NormalizedName == administratorsRole
                      select userRole)
                .AnyAsync(cancellationToken);
    }

    // Migration history exists only for relational providers; the in-memory
    // provider used by tests has no migrations to wait for.
    private static async Task<bool> HasPendingMigrationsAsync(DbContext context, CancellationToken cancellationToken) =>
        context.Database.IsRelational()
        && (await context.Database.GetPendingMigrationsAsync(cancellationToken)).Any();
}
