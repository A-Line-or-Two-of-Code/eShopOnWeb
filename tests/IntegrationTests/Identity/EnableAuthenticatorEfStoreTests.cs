#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.eShopWeb.Web.Controllers;
using Microsoft.eShopWeb.Web.ViewModels.Manage;
using Xunit;
using static Microsoft.eShopWeb.IntegrationTests.Identity.AuthenticatorSetupTestHarness;

namespace Microsoft.eShopWeb.IntegrationTests.Identity;

// Runs authenticator setup against the Entity Framework Identity store on a relational database,
// and reads the account back through a fresh context, to show what the store really saved.
public sealed class EnableAuthenticatorEfStoreTests : IDisposable
{
    private const string UserId = "ef-store-user";
    private const string Email = "ef-store-user@example.com";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public EnableAuthenticatorEfStoreTests()
    {
        _connection.Open();
        using var context = CreateContext();
        context.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task SuccessfulSetupSavesFlagAndTheCodesShownToTheUser()
    {
        await SeedUserAsync();
        var stampBefore = await ReadSecurityStampAsync();

        using var context = CreateContext();
        var controller = CreateController(CreateUserManager(new UserStore<ApplicationUser>(context)), UserId);
        var result = await controller.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(ManageController.ShowRecoveryCodes), redirect.ActionName);
        var shownCodes = Assert.IsType<string[]>(controller.TempData[RecoveryCodesTempDataKey]);
        Assert.Equal(10, shownCodes.Length);

        using var readContext = CreateContext();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(readContext));
        var saved = await readManager.FindByIdAsync(UserId);
        Assert.NotNull(saved);
        Assert.True(saved.TwoFactorEnabled);
        Assert.NotEqual(stampBefore, saved.SecurityStamp);
        Assert.Equal(10, await readManager.CountRecoveryCodesAsync(saved));
        Assert.True((await readManager.RedeemTwoFactorRecoveryCodeAsync(saved, shownCodes[0])).Succeeded);
    }

    [Fact]
    public async Task ConflictingSaveLeavesFlagStampAndCodesUnchanged()
    {
        await SeedUserAsync();
        var stampBefore = await ReadSecurityStampAsync();

        using var context = CreateContext(new ConcurrentAccountEditInterceptor(UserId));
        var controller = CreateController(CreateUserManager(new UserStore<ApplicationUser>(context)), UserId);
        var result = await controller.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        Assert.False(controller.TempData.ContainsKey(RecoveryCodesTempDataKey));

        using var readContext = CreateContext();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(readContext));
        var saved = await readManager.FindByIdAsync(UserId);
        Assert.NotNull(saved);
        Assert.False(saved.TwoFactorEnabled);
        Assert.Equal(stampBefore, saved.SecurityStamp);
        Assert.Equal(0, await readManager.CountRecoveryCodesAsync(saved));
    }

    [Fact]
    public async Task RejectedNewKeyWriteShowsErrorAndNoUnsavedKey()
    {
        await SeedUserWithoutKeyAsync();
        await RejectNewKeyWritesInDatabaseAsync();

        using var context = CreateContext();
        var controller = CreateController(CreateUserManager(new UserStore<ApplicationUser>(context)), UserId);
        var result = await controller.EnableAuthenticator();

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<EnableAuthenticatorViewModel>(view.Model);
        Assert.True(string.IsNullOrEmpty(model.SharedKey));
        Assert.True(string.IsNullOrEmpty(model.AuthenticatorUri));
        Assert.False(controller.ModelState.IsValid);
        Assert.True(controller.ModelState.ContainsKey(string.Empty));

        using var readContext = CreateContext();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(readContext));
        var saved = await readManager.FindByIdAsync(UserId);
        Assert.NotNull(saved);
        Assert.True(string.IsNullOrEmpty(await readManager.GetAuthenticatorKeyAsync(saved)));
    }

    [Fact]
    public async Task ConflictingNewKeySaveShowsErrorAndNoUnsavedKey()
    {
        await SeedUserWithoutKeyAsync();

        using var context = CreateContext(new ConcurrentAccountEditInterceptor(UserId));
        var controller = CreateController(CreateUserManager(new UserStore<ApplicationUser>(context)), UserId);
        var result = await controller.EnableAuthenticator();

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<EnableAuthenticatorViewModel>(view.Model);
        Assert.True(string.IsNullOrEmpty(model.SharedKey));
        Assert.True(string.IsNullOrEmpty(model.AuthenticatorUri));
        Assert.False(controller.ModelState.IsValid);
        Assert.True(controller.ModelState.ContainsKey(string.Empty));

        using var readContext = CreateContext();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(readContext));
        var saved = await readManager.FindByIdAsync(UserId);
        Assert.NotNull(saved);
        Assert.True(string.IsNullOrEmpty(await readManager.GetAuthenticatorKeyAsync(saved)));
    }

    private async Task SeedUserWithoutKeyAsync()
    {
        using var context = CreateContext();
        using var userManager = CreateUserManager(new UserStore<ApplicationUser>(context));
        var user = new ApplicationUser { Id = UserId, UserName = Email, Email = Email };
        Assert.True((await userManager.CreateAsync(user)).Succeeded);
    }

    // Makes SQLite itself abort any write to a user token, a non-concurrency error that the Identity
    // store throws as DbUpdateException rather than returning a failed result.
    private async Task RejectNewKeyWritesInDatabaseAsync()
    {
        using var context = CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER RejectNewKeyTokenInsert BEFORE INSERT ON AspNetUserTokens BEGIN SELECT RAISE(ABORT, 'write rejected'); END;");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER RejectNewKeyTokenUpdate BEFORE UPDATE ON AspNetUserTokens BEGIN SELECT RAISE(ABORT, 'write rejected'); END;");
    }

    private AppIdentityDbContext CreateContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<AppIdentityDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(interceptors)
            .Options);

    private async Task SeedUserAsync()
    {
        using var context = CreateContext();
        using var userManager = CreateUserManager(new UserStore<ApplicationUser>(context));
        var user = new ApplicationUser { Id = UserId, UserName = Email, Email = Email };
        Assert.True((await userManager.CreateAsync(user)).Succeeded);
        Assert.True((await userManager.ResetAuthenticatorKeyAsync(user)).Succeeded);
    }

    private async Task<string?> ReadSecurityStampAsync()
    {
        using var context = CreateContext();
        return await context.Users.Where(user => user.Id == UserId).Select(user => user.SecurityStamp).SingleAsync();
    }
}
