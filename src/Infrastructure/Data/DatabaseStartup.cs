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
    /// Seed as <see cref="SeedThenServe"/> does, then check the sample accounts and record that
    /// seeding completed, so hosts in <see cref="WaitForSeedThenServe"/> know they can start.
    /// </summary>
    SeedForWaitingHostsThenServe,

    /// <summary>
    /// Leave migrations and seeding to another host, and serve only once that host has finished,
    /// so two hosts never migrate the same database at the same time.
    /// </summary>
    WaitForSeedThenServe,
}

public static class DatabaseStartup
{
    public const string ModeConfigurationKey = "DatabaseSeeding:Mode";

    /// <summary>
    /// In <see cref="DatabaseSeedingMode.SeedForWaitingHostsThenServe"/>, the seeding host stores an Identity user token under this provider and name on the
    /// sample administrator once it has checked both sample accounts. User tokens are not
    /// added to sign-in claims, and the table already exists, so no migration is needed.
    /// </summary>
    public const string SeedCompletedTokenProvider = "eShopOnWeb.DatabaseStartup";
    public const string SeedCompletedTokenName = "SampleSeedCompleted";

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
                await SeedAsync(services, logger, recordCompletion: false);
                return true;
            case DatabaseSeedingMode.SeedForWaitingHostsThenServe:
                await SeedAsync(services, logger, recordCompletion: true);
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

    private static async Task SeedAsync(IServiceProvider services, ILogger logger, bool recordCompletion)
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
            if (recordCompletion)
            {
                await RecordSeedCompletedAsync(identityContext, userManager, logger);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "An error occurred seeding the DB.");
        }
    }

    // The sample seed ignores a failed user creation, and a restored database can hold
    // sample accounts from an older version that never checked them. So this host checks
    // the outcome itself and records it; a waiting host trusts only that record. The record
    // stays when an operator later removes the demo user, so restarts do not depend on it.
    private static async Task RecordSeedCompletedAsync(AppIdentityDbContext identityContext,
        UserManager<ApplicationUser> userManager,
        ILogger logger)
    {
        if (await HasSeedCompletedRecordAsync(identityContext, CancellationToken.None))
        {
            return;
        }

        var demoUser = await userManager.FindByNameAsync(AppIdentityDbContextSeed.DemoUserName);
        var adminUser = await userManager.FindByNameAsync(AppIdentityDbContextSeed.AdminUserName);
        var adminHasRole = adminUser is not null && await userManager.IsInRoleAsync(adminUser,
            BlazorShared.Authorization.Constants.Roles.ADMINISTRATORS);

        if (demoUser is null || adminUser is null || !adminHasRole)
        {
            logger.LogError(
                "Seeding left the sample accounts incomplete, so hosts with {SettingKey} set to {Mode} will not start.",
                ModeConfigurationKey, DatabaseSeedingMode.WaitForSeedThenServe);
            return;
        }

        // Added straight to the token table: saving it through UserManager would also change the
        // administrator's concurrency stamp and make an edit of that account in progress fail.
        identityContext.UserTokens.Add(new IdentityUserToken<string>
        {
            UserId = adminUser.Id,
            LoginProvider = SeedCompletedTokenProvider,
            Name = SeedCompletedTokenName,
            Value = bool.TrueString,
        });
        await identityContext.SaveChangesAsync();
    }

    private static Task<bool> HasSeedCompletedRecordAsync(AppIdentityDbContext identityContext,
        CancellationToken cancellationToken) =>
        identityContext.UserTokens.AnyAsync(token =>
            token.LoginProvider == SeedCompletedTokenProvider && token.Name == SeedCompletedTokenName,
            cancellationToken);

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
                && await HasSeedCompletedRecordAsync(identityContext, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The seeding host may still be creating the database or its tables;
            // treat that as "not ready yet" and check again after the delay.
            logger.LogDebug(ex, "The database is not ready yet.");
            return false;
        }
    }

    // Migration history exists only for relational providers; the in-memory
    // provider used by tests has no migrations to wait for.
    private static async Task<bool> HasPendingMigrationsAsync(DbContext context, CancellationToken cancellationToken) =>
        context.Database.IsRelational()
        && (await context.Database.GetPendingMigrationsAsync(cancellationToken)).Any();
}
