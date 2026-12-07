#nullable enable

using System;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.eShopWeb.Web.Controllers;
using Xunit;
using static Microsoft.eShopWeb.IntegrationTests.Identity.AuthenticatorSetupTestHarness;

namespace Microsoft.eShopWeb.IntegrationTests.Identity;

// Runs the authenticator key reset against the Entity Framework Identity store on a relational
// database, and reads the account back through a fresh context, to show what the store really saved.
public sealed class ResetAuthenticatorEfStoreTests : IDisposable
{
    private const string UserId = "reset-ef-store-user";
    private const string Email = "reset-ef-store-user@example.com";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public ResetAuthenticatorEfStoreTests()
    {
        _connection.Open();
        using var context = CreateContext();
        context.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task ConflictingResetSaveLeavesFlagKeyAndStampUnchanged()
    {
        var before = await SeedTwoFactorUserAsync();

        var result = await ResetWithInterceptorAsync(new ConcurrentAccountEditInterceptor(UserId));

        var view = Assert.IsType<ViewResult>(result.Action);
        Assert.Equal(nameof(ManageController.ResetAuthenticator), view.ViewName);
        Assert.False(result.Controller.ModelState.IsValid);
        await AssertSavedAccountAsync(twoFactorEnabled: true, before.Key, before.Stamp);
    }

    [Fact]
    public async Task RejectedResetWriteLeavesFlagKeyAndStampUnchanged()
    {
        var before = await SeedTwoFactorUserAsync();

        await RejectUserTokenWritesInDatabaseAsync();

        var result = await ResetWithInterceptorAsync();

        var view = Assert.IsType<ViewResult>(result.Action);
        Assert.Equal(nameof(ManageController.ResetAuthenticator), view.ViewName);
        Assert.False(result.Controller.ModelState.IsValid);
        await AssertSavedAccountAsync(twoFactorEnabled: true, before.Key, before.Stamp);
    }

    [Fact]
    public async Task SuccessfulResetSavesFlagOffNewKeyAndNewStamp()
    {
        var before = await SeedTwoFactorUserAsync();

        var result = await ResetWithInterceptorAsync();

        var redirect = Assert.IsType<RedirectToActionResult>(result.Action);
        Assert.Equal(nameof(ManageController.EnableAuthenticator), redirect.ActionName);

        using var readContext = CreateContext();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(readContext));
        var saved = await readManager.FindByIdAsync(UserId);
        Assert.NotNull(saved);
        Assert.False(saved.TwoFactorEnabled);
        var savedKey = await readManager.GetAuthenticatorKeyAsync(saved);
        Assert.False(string.IsNullOrEmpty(savedKey));
        Assert.NotEqual(before.Key, savedKey);
        Assert.NotEqual(before.Stamp, saved.SecurityStamp);
    }

    // One reset request over a context with the given interceptors.
    private async Task<(ManageController Controller, IActionResult Action)> ResetWithInterceptorAsync(params IInterceptor[] interceptors)
    {
        using var context = CreateContext(interceptors);
        var controller = CreateController(CreateUserManager(new UserStore<ApplicationUser>(context)), context, UserId);
        var action = await controller.ResetAuthenticator();
        return (controller, action);
    }

    private async Task AssertSavedAccountAsync(bool twoFactorEnabled, string? key, string? stamp)
    {
        using var readContext = CreateContext();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(readContext));
        var saved = await readManager.FindByIdAsync(UserId);
        Assert.NotNull(saved);
        Assert.Equal(twoFactorEnabled, saved.TwoFactorEnabled);
        Assert.Equal(key, await readManager.GetAuthenticatorKeyAsync(saved));
        Assert.Equal(stamp, saved.SecurityStamp);
    }

    private AppIdentityDbContext CreateContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<AppIdentityDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(interceptors)
            .Options);

    // Seeds an account with two-factor on and an authenticator key, and returns the saved key and stamp.
    private async Task<(string? Key, string? Stamp)> SeedTwoFactorUserAsync()
    {
        using (var context = CreateContext())
        using (var userManager = CreateUserManager(new UserStore<ApplicationUser>(context)))
        {
            var user = new ApplicationUser { Id = UserId, UserName = Email, Email = Email };
            Assert.True((await userManager.CreateAsync(user)).Succeeded);
            Assert.True((await userManager.ResetAuthenticatorKeyAsync(user)).Succeeded);
            Assert.True((await userManager.SetTwoFactorEnabledAsync(user, true)).Succeeded);
        }

        using var readContext = CreateContext();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(readContext));
        var saved = await readManager.FindByIdAsync(UserId);
        Assert.NotNull(saved);
        return (await readManager.GetAuthenticatorKeyAsync(saved), saved.SecurityStamp);
    }

    // Makes SQLite itself abort any write to a user token, a non-concurrency error that the Identity
    // store does not turn into a failed result, as a read-only database would. The account row is
    // written in the same save, so this shows the database rolls the whole save back.
    private async Task RejectUserTokenWritesInDatabaseAsync()
    {
        using var context = CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER RejectResetTokenInsert BEFORE INSERT ON AspNetUserTokens BEGIN SELECT RAISE(ABORT, 'write rejected'); END;");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER RejectResetTokenUpdate BEFORE UPDATE ON AspNetUserTokens BEGIN SELECT RAISE(ABORT, 'write rejected'); END;");
    }
}
