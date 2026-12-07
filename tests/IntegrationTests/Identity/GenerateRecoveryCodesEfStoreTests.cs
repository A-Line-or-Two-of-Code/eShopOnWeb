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

// Runs recovery-code generation against the Entity Framework Identity store on a relational
// database, and reads the stored codes back through a fresh context, to show what was really saved.
public sealed class GenerateRecoveryCodesEfStoreTests : IDisposable
{
    private const string UserId = "recovery-codes-ef-store-user";
    private const string Email = "recovery-codes-ef-store-user@example.com";
    private const string FailureMessage = "Recovery codes could not be saved. Please try again.";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public GenerateRecoveryCodesEfStoreTests()
    {
        _connection.Open();
        using var context = CreateContext();
        context.Database.EnsureCreated();
    }

    public void Dispose() => _connection.Dispose();

    [Fact]
    public async Task RejectedCodeWriteReturnsWarningViewAndKeepsOriginalCodes()
    {
        var codesBefore = await SeedTwoFactorUserWithCodesAsync();
        await RejectRecoveryCodeWritesInDatabaseAsync();

        var result = await GenerateWithInterceptorAsync();

        AssertFailureView(result);
        Assert.Equal(codesBefore, await ReadStoredRecoveryCodesAsync());
    }

    [Fact]
    public async Task ConflictingCodeSaveReturnsWarningViewAndKeepsOriginalCodes()
    {
        var codesBefore = await SeedTwoFactorUserWithCodesAsync();

        var result = await GenerateWithInterceptorAsync(new ConcurrentAccountEditInterceptor(UserId));

        AssertFailureView(result);
        Assert.Equal(codesBefore, await ReadStoredRecoveryCodesAsync());
    }

    [Fact]
    public async Task SuccessfulCodeSaveShowsTheCodesThatWereStored()
    {
        var codesBefore = await SeedTwoFactorUserWithCodesAsync();

        var result = await GenerateWithInterceptorAsync();

        var view = Assert.IsType<ViewResult>(result.Action);
        Assert.Equal(nameof(ManageController.ShowRecoveryCodes), view.ViewName);
        var model = Assert.IsType<ShowRecoveryCodesViewModel>(view.Model);
        var codes = Assert.IsType<string[]>(model.RecoveryCodes);
        Assert.Equal(10, codes.Length);
        var codesAfter = await ReadStoredRecoveryCodesAsync();
        Assert.NotEqual(codesBefore, codesAfter);
        Assert.Equal(string.Join(";", codes), codesAfter);
    }

    private static void AssertFailureView((ManageController Controller, IActionResult Action) result)
    {
        var view = Assert.IsType<ViewResult>(result.Action);
        Assert.Equal(nameof(ManageController.GenerateRecoveryCodes), view.ViewName);
        Assert.Null(view.Model);
        Assert.False(result.Controller.ModelState.IsValid);
        var entry = result.Controller.ModelState[string.Empty];
        Assert.NotNull(entry);
        Assert.Equal(FailureMessage, Assert.Single(entry.Errors).ErrorMessage);
    }

    // One recovery-code request over a context with the given interceptors.
    private async Task<(ManageController Controller, IActionResult Action)> GenerateWithInterceptorAsync(params IInterceptor[] interceptors)
    {
        using var context = CreateContext(interceptors);
        var controller = CreateController(CreateUserManager(new UserStore<ApplicationUser>(context)), UserId);
        var action = await controller.GenerateRecoveryCodes();
        return (controller, action);
    }

    // Identity keeps the codes as one user token value, separated by semicolons.
    private async Task<string?> ReadStoredRecoveryCodesAsync()
    {
        using var readContext = CreateContext();
        return await readContext.UserTokens
            .Where(token => token.UserId == UserId && token.Name == "RecoveryCodes")
            .Select(token => token.Value)
            .SingleOrDefaultAsync();
    }

    private AppIdentityDbContext CreateContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<AppIdentityDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(interceptors)
            .Options);

    // Seeds an account with two-factor on and a set of recovery codes, and returns the stored codes.
    private async Task<string?> SeedTwoFactorUserWithCodesAsync()
    {
        using (var context = CreateContext())
        using (var userManager = CreateUserManager(new UserStore<ApplicationUser>(context)))
        {
            var user = new ApplicationUser { Id = UserId, UserName = Email, Email = Email };
            Assert.True((await userManager.CreateAsync(user)).Succeeded);
            Assert.True((await userManager.SetTwoFactorEnabledAsync(user, true)).Succeeded);
            Assert.NotNull(await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 10));
        }

        var stored = await ReadStoredRecoveryCodesAsync();
        Assert.False(string.IsNullOrEmpty(stored));
        return stored;
    }

    // Makes SQLite itself abort any write to a user token, a non-concurrency error that the Identity
    // store does not turn into a failed result.
    private async Task RejectRecoveryCodeWritesInDatabaseAsync()
    {
        using var context = CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER RejectRecoveryCodeTokenInsert BEFORE INSERT ON AspNetUserTokens BEGIN SELECT RAISE(ABORT, 'write rejected'); END;");
        await context.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER RejectRecoveryCodeTokenUpdate BEFORE UPDATE ON AspNetUserTokens BEGIN SELECT RAISE(ABORT, 'write rejected'); END;");
    }
}
