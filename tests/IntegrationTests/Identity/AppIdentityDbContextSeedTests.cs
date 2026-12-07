using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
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
    private SeedTestIdentityStore OpenStore(string environmentName) =>
        new(environmentName, _databaseName, _databaseRoot);

    private sealed class SeedTestIdentityStore : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly AsyncServiceScope _scope;
        private readonly string _environmentName;

        public SeedTestIdentityStore(string environmentName, string databaseName, InMemoryDatabaseRoot databaseRoot)
        {
            _environmentName = environmentName;
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<AppIdentityDbContext>(options =>
                options.UseInMemoryDatabase(databaseName, databaseRoot));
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
