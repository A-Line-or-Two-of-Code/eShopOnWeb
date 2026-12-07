#nullable enable

using System;
using System.Data.Common;
using System.Linq;
using System.Threading;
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

    // When the setup save is about to run with recovery codes staged, another request changes the
    // account's concurrency stamp. The setup save then hits a real concurrency conflict in the database.
    private sealed class ConcurrentAccountEditInterceptor : SaveChangesInterceptor
    {
        private readonly string _userId;

        public ConcurrentAccountEditInterceptor(string userId) => _userId = userId;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var context = eventData.Context;
            if (context != null && StagesRecoveryCodes(context.ChangeTracker))
            {
                DbConnection connection = context.Database.GetDbConnection();
                await using var command = connection.CreateCommand();
                command.CommandText = "UPDATE AspNetUsers SET ConcurrencyStamp = $stamp WHERE Id = $id";
                AddParameter(command, "$stamp", Guid.NewGuid().ToString());
                AddParameter(command, "$id", _userId);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            return result;
        }

        private static void AddParameter(DbCommand command, string name, string value)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
    }
}
