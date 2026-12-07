#nullable enable

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.eShopWeb.Infrastructure;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.eShopWeb.Web.Controllers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using static Microsoft.eShopWeb.IntegrationTests.Identity.AuthenticatorSetupTestHarness;

namespace Microsoft.eShopWeb.IntegrationTests.Identity;

// Runs the authenticator key reset against the Identity store that UseOnlyInMemoryDatabase registers,
// and reads the account back through a fresh scope, to show what the store really saved.
public sealed class ResetAuthenticatorInMemoryStoreTests : IDisposable
{
    // Each test uses its own account because every in-memory "Identity" context in this process shares one database.
    private readonly string _userId = Guid.NewGuid().ToString();
    private readonly ServiceProvider _services;

    public ResetAuthenticatorInMemoryStoreTests()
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
    public async Task ConflictingResetSaveLeavesFlagKeyAndStampUnchanged()
    {
        var before = await SeedTwoFactorUserAsync();

        IActionResult result;
        ManageController controller;
        await using (var scope = _services.CreateAsyncScope())
        {
            var store = new ConcurrentAccountEditUserStore(GetIdentityContext(scope), () => _services.CreateAsyncScope());
            controller = CreateController(CreateUserManager(store), GetIdentityContext(scope), _userId);
            result = await controller.ResetAuthenticator();
        }

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal(nameof(ManageController.ResetAuthenticator), view.ViewName);
        Assert.False(controller.ModelState.IsValid);

        var saved = await ReadSavedAccountAsync();
        Assert.True(saved.TwoFactorEnabled);
        Assert.Equal(before.Key, saved.Key);
        Assert.Equal(before.Stamp, saved.Stamp);
    }

    [Fact]
    public async Task ConflictingResetSaveDoesNotInsertAKey()
    {
        await using (var seedScope = _services.CreateAsyncScope())
        {
            using var userManager = CreateUserManager(new UserStore<ApplicationUser>(GetIdentityContext(seedScope)));
            var email = $"{_userId}@example.com";
            var user = new ApplicationUser { Id = _userId, UserName = email, Email = email };
            Assert.True((await userManager.CreateAsync(user)).Succeeded);
            Assert.True((await userManager.SetTwoFactorEnabledAsync(user, true)).Succeeded);
        }

        var before = await ReadSavedAccountAsync();
        Assert.Null(before.Key);

        IActionResult result;
        await using (var scope = _services.CreateAsyncScope())
        {
            var store = new ConcurrentAccountEditUserStore(GetIdentityContext(scope), () => _services.CreateAsyncScope());
            result = await CreateController(CreateUserManager(store), GetIdentityContext(scope), _userId).ResetAuthenticator();
        }

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal(nameof(ManageController.ResetAuthenticator), view.ViewName);

        var saved = await ReadSavedAccountAsync();
        Assert.True(saved.TwoFactorEnabled);
        Assert.Null(saved.Key);
        Assert.Equal(before.Stamp, saved.Stamp);
    }

    [Fact]
    public async Task SuccessfulResetSavesFlagOffNewKeyAndNewStamp()
    {
        var before = await SeedTwoFactorUserAsync();

        IActionResult result;
        await using (var scope = _services.CreateAsyncScope())
        {
            var controller = CreateController(CreateUserManager(new UserStore<ApplicationUser>(GetIdentityContext(scope))), GetIdentityContext(scope), _userId);
            result = await controller.ResetAuthenticator();
        }

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(ManageController.EnableAuthenticator), redirect.ActionName);

        var saved = await ReadSavedAccountAsync();
        Assert.False(saved.TwoFactorEnabled);
        Assert.False(string.IsNullOrEmpty(saved.Key));
        Assert.NotEqual(before.Key, saved.Key);
        Assert.NotEqual(before.Stamp, saved.Stamp);
    }

    // Seeds an account with two-factor on and an authenticator key, and returns the saved key and stamp.
    private async Task<(string? Key, string? Stamp)> SeedTwoFactorUserAsync()
    {
        await using (var scope = _services.CreateAsyncScope())
        {
            using var userManager = CreateUserManager(new UserStore<ApplicationUser>(GetIdentityContext(scope)));
            var email = $"{_userId}@example.com";
            var user = new ApplicationUser { Id = _userId, UserName = email, Email = email };
            Assert.True((await userManager.CreateAsync(user)).Succeeded);
            Assert.True((await userManager.ResetAuthenticatorKeyAsync(user)).Succeeded);
            Assert.True((await userManager.SetTwoFactorEnabledAsync(user, true)).Succeeded);
        }

        var saved = await ReadSavedAccountAsync();
        Assert.True(saved.TwoFactorEnabled);
        return (saved.Key, saved.Stamp);
    }

    private async Task<(bool TwoFactorEnabled, string? Key, string? Stamp)> ReadSavedAccountAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(GetIdentityContext(scope)));
        var saved = await readManager.FindByIdAsync(_userId);
        Assert.NotNull(saved);
        return (saved.TwoFactorEnabled, await readManager.GetAuthenticatorKeyAsync(saved), saved.SecurityStamp);
    }

    private static AppIdentityDbContext GetIdentityContext(AsyncServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>();
}
