using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.eShopWeb.ApplicationCore.Constants;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Identity;

public class AppIdentityDbContextSeedTests
{
    private const string Development = "Development";
    private const string Production = "Production";
    private const string AdministratorsRole = BlazorShared.Authorization.Constants.Roles.ADMINISTRATORS;
    private const string OperatorEmail = "operator@example.com";
    private const string OperatorPassword = "Operator-Chosen-Password-1!";

    private readonly string _databaseName = $"AppIdentityDbContextSeedTests-{Guid.NewGuid()}";
    private readonly InMemoryDatabaseRoot _databaseRoot = new();

    [Fact]
    public async Task ProductionSeedDisablesSampleCredentialsStoredByDevelopmentSeed()
    {
        await using (var development = OpenStore(Development))
        {
            await development.SeedAsync(administrator: null);
        }

        var stampsBefore = await ReadSampleStampsAsync();

        await using (var production = OpenStore(Production))
        {
            await production.SeedAsync(administrator: null);
        }

        await using var store = OpenStore(Production);
        for (var i = 0; i < SampleAccounts.UserNames.Count; i++)
        {
            var user = await store.UserManager.FindByNameAsync(SampleAccounts.UserNames[i]);
            Assert.NotNull(user);
            Assert.False(await store.UserManager.CheckPasswordAsync(user, AuthorizationConstants.DEFAULT_PASSWORD));
            Assert.NotEqual(stampsBefore[i], await store.UserManager.GetSecurityStampAsync(user));
        }
    }

    [Fact]
    public async Task ProductionSeedKeepsAChangedSamplePasswordButRevokesItsAdministratorRole()
    {
        await using (var development = OpenStore(Development))
        {
            await development.SeedAsync(administrator: null);
            var admin = await development.UserManager.FindByNameAsync(SampleAccounts.AdminUserName);
            Assert.NotNull(admin);
            Assert.True((await development.UserManager.ChangePasswordAsync(
                admin, AuthorizationConstants.DEFAULT_PASSWORD, OperatorPassword)).Succeeded);
        }

        string stampBefore;
        await using (var store = OpenStore(Production))
        {
            var admin = await store.UserManager.FindByNameAsync(SampleAccounts.AdminUserName);
            stampBefore = await store.UserManager.GetSecurityStampAsync(admin!);
            await store.SeedAsync(administrator: null);
        }

        await using var after = OpenStore(Production);
        var reloaded = await after.UserManager.FindByNameAsync(SampleAccounts.AdminUserName);
        Assert.NotNull(reloaded);
        Assert.True(await after.UserManager.CheckPasswordAsync(reloaded, OperatorPassword));
        Assert.False(await after.UserManager.IsInRoleAsync(reloaded, AdministratorsRole));
        Assert.NotEqual(stampBefore, await after.UserManager.GetSecurityStampAsync(reloaded));
    }

    [Fact]
    public async Task ChangingASampleAccountBackToThePublishedPasswordFailsOutsideDevelopment()
    {
        await using (var development = OpenStore(Development))
        {
            await development.SeedAsync(administrator: null);
            var admin = await development.UserManager.FindByNameAsync(SampleAccounts.AdminUserName);
            Assert.True((await development.UserManager.ChangePasswordAsync(
                admin!, AuthorizationConstants.DEFAULT_PASSWORD, OperatorPassword)).Succeeded);
        }

        await using var production = OpenStore(Production);
        var stored = await production.UserManager.FindByNameAsync(SampleAccounts.AdminUserName);
        var result = await production.UserManager.ChangePasswordAsync(
            stored!, OperatorPassword, AuthorizationConstants.DEFAULT_PASSWORD);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, error => error.Code == SampleAccountPasswordValidator.PublishedPasswordErrorCode);
        Assert.False(await production.UserManager.CheckPasswordAsync(stored!, AuthorizationConstants.DEFAULT_PASSWORD));
    }

    [Fact]
    public async Task ProvisioningThrowsForAnExistingUserWhosePasswordDiffers()
    {
        await using var store = OpenStore(Production);
        var shopper = new ApplicationUser { UserName = OperatorEmail, Email = OperatorEmail };
        Assert.True((await store.UserManager.CreateAsync(shopper, "Shopper-Own-Password-1!")).Succeeded);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.SeedAsync(AdministratorProvisioning.Resolve(OperatorEmail, OperatorPassword)));

        Assert.DoesNotContain(OperatorPassword, exception.Message);
        Assert.False(await store.UserManager.IsInRoleAsync(shopper, AdministratorsRole));
    }

    [Fact]
    public async Task ProvisioningRefusesToPromoteAnExistingUserEvenWhenItsPasswordMatches()
    {
        await using var store = OpenStore(Production);
        var user = new ApplicationUser { UserName = OperatorEmail, Email = OperatorEmail };
        Assert.True((await store.UserManager.CreateAsync(user, OperatorPassword)).Succeeded);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.SeedAsync(AdministratorProvisioning.Resolve(OperatorEmail, OperatorPassword)));

        Assert.False(await store.UserManager.IsInRoleAsync(user, AdministratorsRole));
    }

    [Fact]
    public async Task ProductionSeedOnAnEmptyStoreCreatesNoSampleUser()
    {
        await using var store = OpenStore(Production);

        await store.SeedAsync(administrator: null);

        foreach (var userName in SampleAccounts.UserNames)
        {
            Assert.Null(await store.UserManager.FindByNameAsync(userName));
        }
    }

    [Fact]
    public async Task DevelopmentSeedCreatesBothSampleUsersAndMakesAdminAnAdministrator()
    {
        await using var store = OpenStore(Development);

        await store.SeedAsync(administrator: null);

        foreach (var userName in SampleAccounts.UserNames)
        {
            var user = await store.UserManager.FindByNameAsync(userName);
            Assert.NotNull(user);
            Assert.True(await store.UserManager.CheckPasswordAsync(user, AuthorizationConstants.DEFAULT_PASSWORD));
        }
        var admin = await store.UserManager.FindByNameAsync(SampleAccounts.AdminUserName);
        Assert.True(await store.UserManager.IsInRoleAsync(admin!, AdministratorsRole));
    }

    [Fact]
    public async Task DevelopmentSeedCanRunTwice()
    {
        await using (var first = OpenStore(Development))
        {
            await first.SeedAsync(administrator: null);
        }

        await using var second = OpenStore(Development);
        await second.SeedAsync(administrator: null);

        Assert.Single(await second.UserManager.GetUsersInRoleAsync(AdministratorsRole));
    }

    [Fact]
    public async Task ProvisioningCreatesTheAdministratorInTheRole()
    {
        await using var store = OpenStore(Production);

        await store.SeedAsync(AdministratorProvisioning.Resolve(OperatorEmail, OperatorPassword));

        var user = await store.UserManager.FindByNameAsync(OperatorEmail);
        Assert.NotNull(user);
        Assert.True(await store.UserManager.CheckPasswordAsync(user, OperatorPassword));
        Assert.True(await store.UserManager.IsInRoleAsync(user, AdministratorsRole));
    }

    [Fact]
    public async Task ProvisioningRerunKeepsAPasswordTheOperatorChanged()
    {
        const string changedPassword = "Operator-Changed-Password-2!";
        var administrator = AdministratorProvisioning.Resolve(OperatorEmail, OperatorPassword);
        await using (var first = OpenStore(Production))
        {
            await first.SeedAsync(administrator);
            var user = await first.UserManager.FindByNameAsync(OperatorEmail);
            Assert.True((await first.UserManager.ChangePasswordAsync(user!, OperatorPassword, changedPassword)).Succeeded);
        }

        await using var second = OpenStore(Production);
        await second.SeedAsync(administrator);

        var reloaded = await second.UserManager.FindByNameAsync(OperatorEmail);
        Assert.True(await second.UserManager.CheckPasswordAsync(reloaded!, changedPassword));
    }

    [Fact]
    public async Task ProvisioningAPasswordIdentityRejectsThrowsWithoutThePassword()
    {
        const string weakPassword = "short";
        await using var store = OpenStore(Production);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => store.SeedAsync(AdministratorProvisioning.Resolve(OperatorEmail, weakPassword)));

        Assert.DoesNotContain(weakPassword, exception.Message);
        Assert.Null(await store.UserManager.FindByNameAsync(OperatorEmail));
    }

    [Fact]
    public async Task SeedSucceedsWhenTheOtherHostStoresTheAdministratorsRoleFirst()
    {
        var otherHostWinsTheInsert = new SeedTestFailingSaveInterceptor(
            AddsAdministratorsRole, CreateAdministratorsRoleFromAnotherContextAsync);
        await using (var store = OpenStore(Production, otherHostWinsTheInsert))
        {
            await store.SeedAsync(AdministratorProvisioning.Resolve(OperatorEmail, OperatorPassword));
        }

        await using var after = OpenStore(Production);
        var user = await after.UserManager.FindByNameAsync(OperatorEmail);
        Assert.True(await after.UserManager.IsInRoleAsync(user!, AdministratorsRole));
    }

    [Fact]
    public async Task SeedThrowsWhenTheAdministratorsRoleInsertFailsAndNoOtherHostStoredIt()
    {
        await using var store = OpenStore(Production, new SeedTestFailingSaveInterceptor(AddsAdministratorsRole));

        await Assert.ThrowsAsync<DbUpdateException>(() => store.SeedAsync(administrator: null));
    }

    [Fact]
    public async Task AFailedRevocationOfTheSampleAdministratorChangesNothingAndARestartCompletesIt()
    {
        await using (var development = OpenStore(Development))
        {
            await development.SeedAsync(administrator: null);
            var admin = await development.UserManager.FindByNameAsync(SampleAccounts.AdminUserName);
            Assert.True((await development.UserManager.ChangePasswordAsync(
                admin!, AuthorizationConstants.DEFAULT_PASSWORD, OperatorPassword)).Succeeded);
        }

        string stampBefore;
        await using (var failing = OpenStore(Production, new SeedTestFailingSaveInterceptor(ChangesASecurityStamp)))
        {
            var admin = await failing.UserManager.FindByNameAsync(SampleAccounts.AdminUserName);
            stampBefore = await failing.UserManager.GetSecurityStampAsync(admin!);
            await Assert.ThrowsAsync<DbUpdateException>(() => failing.SeedAsync(administrator: null));
        }

        await using (var afterFailure = OpenStore(Production))
        {
            var admin = await afterFailure.UserManager.FindByNameAsync(SampleAccounts.AdminUserName);
            Assert.True(await afterFailure.UserManager.IsInRoleAsync(admin!, AdministratorsRole));
            Assert.Equal(stampBefore, await afterFailure.UserManager.GetSecurityStampAsync(admin!));
            await afterFailure.SeedAsync(administrator: null);
        }

        await using var afterRestart = OpenStore(Production);
        var revoked = await afterRestart.UserManager.FindByNameAsync(SampleAccounts.AdminUserName);
        Assert.False(await afterRestart.UserManager.IsInRoleAsync(revoked!, AdministratorsRole));
        Assert.NotEqual(stampBefore, await afterRestart.UserManager.GetSecurityStampAsync(revoked!));
    }

    [Fact]
    public async Task AFailedRoleAssignmentLeavesNoAdministratorAndARestartProvisionsIt()
    {
        var administrator = AdministratorProvisioning.Resolve(OperatorEmail, OperatorPassword);
        await using (var failing = OpenStore(Production, new SeedTestFailingSaveInterceptor(AddsARoleMembership)))
        {
            await Assert.ThrowsAsync<DbUpdateException>(() => failing.SeedAsync(administrator));
        }

        await using (var afterFailure = OpenStore(Production))
        {
            Assert.Null(await afterFailure.UserManager.FindByNameAsync(OperatorEmail));
            await afterFailure.SeedAsync(administrator);
        }

        await using var afterRestart = OpenStore(Production);
        var user = await afterRestart.UserManager.FindByNameAsync(OperatorEmail);
        Assert.NotNull(user);
        Assert.True(await afterRestart.UserManager.CheckPasswordAsync(user, OperatorPassword));
        Assert.True(await afterRestart.UserManager.IsInRoleAsync(user, AdministratorsRole));
    }

    private async Task<string[]> ReadSampleStampsAsync()
    {
        await using var store = OpenStore(Production);
        var stamps = new string[SampleAccounts.UserNames.Count];
        for (var i = 0; i < stamps.Length; i++)
        {
            var user = await store.UserManager.FindByNameAsync(SampleAccounts.UserNames[i]);
            stamps[i] = await store.UserManager.GetSecurityStampAsync(user!);
        }
        return stamps;
    }

    // Every store opened by one test shares the same in-memory database, so a test can seed under one environment
    // and check the result under another.
    private SeedTestIdentityStore OpenStore(string environmentName, IInterceptor? interceptor = null) =>
        new(environmentName, _databaseName, _databaseRoot, interceptor);

    // Stores a role row the way the other host would, through a context of its own on the same database.
    private async Task CreateAdministratorsRoleFromAnotherContextAsync()
    {
        var options = new DbContextOptionsBuilder<AppIdentityDbContext>()
            .UseInMemoryDatabase(_databaseName, _databaseRoot)
            .Options;
        await using var otherHost = new AppIdentityDbContext(options);
        otherHost.Roles.Add(new IdentityRole(AdministratorsRole) { NormalizedName = AdministratorsRole.ToUpperInvariant() });
        await otherHost.SaveChangesAsync();
    }

    private static bool AddsAdministratorsRole(DbContext context) =>
        context.ChangeTracker.Entries<IdentityRole>().Any(entry => entry.State == EntityState.Added);

    private static bool AddsARoleMembership(DbContext context) =>
        context.ChangeTracker.Entries<IdentityUserRole<string>>().Any(entry => entry.State == EntityState.Added);

    private static bool ChangesASecurityStamp(DbContext context) =>
        context.ChangeTracker.Entries<ApplicationUser>().Any(entry =>
            entry.State == EntityState.Modified
            && entry.Property(user => user.SecurityStamp).OriginalValue != entry.Property(user => user.SecurityStamp).CurrentValue);

    /// <summary>Makes a save fail the way a database refusal does, when the save matches a condition.</summary>
    private sealed class SeedTestFailingSaveInterceptor : SaveChangesInterceptor
    {
        private readonly Func<DbContext, bool> _shouldFail;
        private readonly Func<Task> _beforeFailing;

        public SeedTestFailingSaveInterceptor(Func<DbContext, bool> shouldFail, Func<Task>? beforeFailing = null)
        {
            _shouldFail = shouldFail;
            _beforeFailing = beforeFailing ?? (() => Task.CompletedTask);
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context is not null && _shouldFail(eventData.Context))
            {
                await _beforeFailing();
                throw new DbUpdateException("The test refused this save.");
            }
            return result;
        }
    }

    private sealed class SeedTestIdentityStore : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly AsyncServiceScope _scope;
        private readonly string _environmentName;

        public SeedTestIdentityStore(
            string environmentName, string databaseName, InMemoryDatabaseRoot databaseRoot, IInterceptor? interceptor)
        {
            _environmentName = environmentName;
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<AppIdentityDbContext>(options =>
            {
                options.UseInMemoryDatabase(databaseName, databaseRoot);
                if (interceptor is not null)
                {
                    options.AddInterceptors(interceptor);
                }
            });
            services.AddIdentityCore<ApplicationUser>()
                .AddRoles<IdentityRole>()
                .AddEntityFrameworkStores<AppIdentityDbContext>();
            services.AddScoped<IUserValidator<ApplicationUser>>(_ => new SampleUserNameValidator(environmentName));
            services.AddScoped<IPasswordValidator<ApplicationUser>>(
                _ => new SampleAccountPasswordValidator(environmentName));
            _provider = services.BuildServiceProvider();
            _scope = _provider.CreateAsyncScope();
        }

        public UserManager<ApplicationUser> UserManager =>
            _scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();

        public Task SeedAsync(AdministratorProvisioning? administrator) =>
            AppIdentityDbContextSeed.SeedAsync(
                _scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>(),
                UserManager,
                _scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>(),
                _environmentName,
                administrator);

        public async ValueTask DisposeAsync()
        {
            await _scope.DisposeAsync();
            await _provider.DisposeAsync();
        }
    }
}
