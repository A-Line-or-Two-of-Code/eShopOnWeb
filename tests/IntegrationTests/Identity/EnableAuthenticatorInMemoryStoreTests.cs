#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.Infrastructure;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.eShopWeb.Web.ViewModels.Manage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Microsoft.eShopWeb.IntegrationTests.Identity.AuthenticatorSetupTestHarness;

namespace Microsoft.eShopWeb.IntegrationTests.Identity;

// Runs authenticator setup against the Identity store that UseOnlyInMemoryDatabase registers, while
// another request changes the account just before the setup save, and reads the account back fresh.
public sealed class EnableAuthenticatorInMemoryStoreTests : IDisposable
{
    // Each test uses its own account because every in-memory "Identity" context in this process shares one database.
    private readonly string _userId = Guid.NewGuid().ToString();
    private readonly ServiceProvider _services;

    public EnableAuthenticatorInMemoryStoreTests()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["UseOnlyInMemoryDatabase"] = "true" })
            .Build();
        var services = new ServiceCollection();
        Dependencies.ConfigureServices(configuration, services);
        _services = services.BuildServiceProvider();
    }

    public void Dispose() => _services.Dispose();

    [Fact]
    public async Task FailedAuthenticatorSaveDoesNotInsertRecoveryCodes()
    {
        await SeedUserAsync(twoFactorEnabled: false);

        var controller = await RunSetupWithConcurrentAccountEditAsync();

        await using var scope = _services.CreateAsyncScope();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(ResolveContext(scope)));
        var saved = await readManager.FindByIdAsync(_userId);
        Assert.NotNull(saved);
        Assert.False(saved.TwoFactorEnabled);
        Assert.Equal(0, await readManager.CountRecoveryCodesAsync(saved));
        Assert.False(controller.TempData.ContainsKey(RecoveryCodesTempDataKey));
    }

    [Fact]
    public async Task FailedAuthenticatorSaveKeepsExistingRecoveryCodes()
    {
        var existingCodes = await SeedUserAsync(twoFactorEnabled: true);

        var controller = await RunSetupWithConcurrentAccountEditAsync();

        await using var scope = _services.CreateAsyncScope();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(ResolveContext(scope)));
        var saved = await readManager.FindByIdAsync(_userId);
        Assert.NotNull(saved);
        Assert.True(saved.TwoFactorEnabled);
        Assert.Equal(existingCodes.Count, await readManager.CountRecoveryCodesAsync(saved));
        Assert.True((await readManager.RedeemTwoFactorRecoveryCodeAsync(saved, existingCodes[0])).Succeeded);
        Assert.False(controller.TempData.ContainsKey(RecoveryCodesTempDataKey));
    }

    private async Task<Web.Controllers.ManageController> RunSetupWithConcurrentAccountEditAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        var context = ResolveContext(scope);
        var store = new ConcurrentAccountEditUserStore(context, () => _services.CreateAsyncScope());
        var controller = CreateController(CreateUserManager(store), context, _userId);

        var result = await controller.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        return controller;
    }

    // Returns the recovery codes the account holds after seeding; none when two-factor is off.
    private async Task<IReadOnlyList<string>> SeedUserAsync(bool twoFactorEnabled)
    {
        await using var scope = _services.CreateAsyncScope();
        using var userManager = CreateUserManager(new UserStore<ApplicationUser>(ResolveContext(scope)));
        var email = $"{_userId}@example.com";
        var user = new ApplicationUser { Id = _userId, UserName = email, Email = email };
        Assert.True((await userManager.CreateAsync(user)).Succeeded);
        Assert.True((await userManager.ResetAuthenticatorKeyAsync(user)).Succeeded);
        if (!twoFactorEnabled)
        {
            return Array.Empty<string>();
        }

        Assert.True((await userManager.SetTwoFactorEnabledAsync(user, true)).Succeeded);
        var codes = await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
        Assert.NotNull(codes);
        return new List<string>(codes);
    }

    private static AppIdentityDbContext ResolveContext(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>();

    // Just before the setup save runs with recovery codes staged, another request changes the
    // account's concurrency stamp through its own context, so the setup save works on a stale account.
    private sealed class ConcurrentAccountEditUserStore : UserStore<ApplicationUser>
    {
        private readonly Func<AsyncServiceScope> _createOtherRequestScope;

        public ConcurrentAccountEditUserStore(AppIdentityDbContext context, Func<AsyncServiceScope> createOtherRequestScope)
            : base(context)
        {
            _createOtherRequestScope = createOtherRequestScope;
        }

        public override async Task<IdentityResult> UpdateAsync(ApplicationUser user, CancellationToken cancellationToken = default)
        {
            if (StagesRecoveryCodes(Context.ChangeTracker))
            {
                await using var otherRequest = _createOtherRequestScope();
                var otherContext = ResolveContext(otherRequest);
                var account = await otherContext.Users.SingleAsync(candidate => candidate.Id == user.Id, cancellationToken);
                account.ConcurrencyStamp = Guid.NewGuid().ToString();
                await otherContext.SaveChangesAsync(cancellationToken);
            }

            return await base.UpdateAsync(user, cancellationToken);
        }
    }
}
