#nullable enable

using System;
using System.Collections.Generic;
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
        var controller = CreateController(CreateUserManager(new UserStore<ApplicationUser>(context)), context, UserId);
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
        var controller = CreateController(CreateUserManager(new UserStore<ApplicationUser>(context)), context, UserId);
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
    public async Task EnrollmentSuccessSavesFlagNewStampAndReturnedCodes()
    {
        var oldCodes = await SeedUserAsync(withRecoveryCodes: true);
        var stampBefore = await ReadSecurityStampAsync();
        var saveCounter = new EnrollmentSaveCountingInterceptor();

        var result = await EnableThroughEnrollmentAsync(saveCounter);

        Assert.Equal(1, saveCounter.SaveCount);
        var enabled = Assert.IsType<AuthenticatorEnrollmentResult.Enabled>(result);
        Assert.Equal(10, enabled.RecoveryCodes.Count);
        using var readContext = CreateContext();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(readContext));
        var saved = await FindSeededUserAsync(readManager);
        Assert.True(saved.TwoFactorEnabled);
        Assert.NotEqual(stampBefore, saved.SecurityStamp);
        Assert.Matches("^[0-9A-F]{40}$", saved.SecurityStamp);
        Assert.Equal(10, await readManager.CountRecoveryCodesAsync(saved));
        foreach (var oldCode in oldCodes)
        {
            Assert.False((await readManager.RedeemTwoFactorRecoveryCodeAsync(saved, oldCode)).Succeeded);
        }
        await AssertEveryCodeRedeemsAsync(readManager, saved, enabled.RecoveryCodes);
    }

    [Fact]
    public async Task EnrollmentGivesEachSuccessfulSetupANewStamp()
    {
        await SeedUserAsync();

        Assert.IsType<AuthenticatorEnrollmentResult.Enabled>(await EnableThroughEnrollmentAsync());
        var firstStamp = await ReadSecurityStampAsync();
        Assert.IsType<AuthenticatorEnrollmentResult.Enabled>(await EnableThroughEnrollmentAsync());

        Assert.NotEqual(firstStamp, await ReadSecurityStampAsync());
    }

    [Fact]
    public async Task EnrollmentErrorLeavesNothingForALaterSaveToStore()
    {
        await SeedUserAsync();
        var stampBefore = await ReadSecurityStampAsync();
        var concurrencyStampBefore = await ReadConcurrencyStampAsync();

        using var context = CreateContext(new ThrowOnceOnRecoveryCodeSaveInterceptor());
        using var userManager = CreateUserManager(new UserStore<ApplicationUser>(context));
        var user = await FindSeededUserAsync(userManager);
        var enrollment = new IdentityAuthenticatorEnrollment(userManager, context);

        await Assert.ThrowsAsync<InvalidOperationException>(() => enrollment.EnableAsync(user));

        Assert.False(user.TwoFactorEnabled);
        Assert.Equal(stampBefore, user.SecurityStamp);
        Assert.Equal(concurrencyStampBefore, user.ConcurrencyStamp);
        // Any later save through the same context in this request must store nothing staged.
        Assert.Equal(0, await context.SaveChangesAsync());

        using var readContext = CreateContext();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(readContext));
        var saved = await FindSeededUserAsync(readManager);
        Assert.False(saved.TwoFactorEnabled);
        Assert.Equal(stampBefore, saved.SecurityStamp);
        Assert.Equal(concurrencyStampBefore, saved.ConcurrencyStamp);
        Assert.Equal(0, await readManager.CountRecoveryCodesAsync(saved));
    }

    [Fact]
    public async Task EnrollmentErrorWithExistingCodesLeavesTheLiveCodesForALaterSave()
    {
        var existingCodes = await SeedUserAsync(twoFactorEnabled: true, withRecoveryCodes: true);

        using var context = CreateContext(new ThrowOnceOnRecoveryCodeSaveInterceptor());
        using var userManager = CreateUserManager(new UserStore<ApplicationUser>(context));
        var user = await FindSeededUserAsync(userManager);
        var enrollment = new IdentityAuthenticatorEnrollment(userManager, context);

        await Assert.ThrowsAsync<InvalidOperationException>(() => enrollment.EnableAsync(user));

        Assert.False(StagesRecoveryCodes(context.ChangeTracker));
        Assert.Equal(0, await context.SaveChangesAsync());

        using var readContext = CreateContext();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(readContext));
        var saved = await FindSeededUserAsync(readManager);
        Assert.True(saved.TwoFactorEnabled);
        await AssertEveryCodeRedeemsAsync(readManager, saved, existingCodes);
    }

    [Fact]
    public async Task EnrollmentErrorKeepsEditsStagedBeforeEnrollment()
    {
        await SeedUserAsync();
        var stampBefore = await ReadSecurityStampAsync();

        using var context = CreateContext(new ThrowOnceOnRecoveryCodeSaveInterceptor());
        using var userManager = CreateUserManager(new UserStore<ApplicationUser>(context));
        var user = await FindSeededUserAsync(userManager);
        user.PhoneNumber = "+12025550123";
        var otherToken = new IdentityUserToken<string> { UserId = UserId, LoginProvider = "Test", Name = "PendingTestToken", Value = "pending" };
        context.Add(otherToken);
        var enrollment = new IdentityAuthenticatorEnrollment(userManager, context);

        await Assert.ThrowsAsync<InvalidOperationException>(() => enrollment.EnableAsync(user));

        Assert.Equal("+12025550123", user.PhoneNumber);
        Assert.False(user.TwoFactorEnabled);
        Assert.Equal(stampBefore, user.SecurityStamp);
        Assert.Equal(EntityState.Added, context.Entry(otherToken).State);
        Assert.DoesNotContain(
            context.ChangeTracker.Entries<IdentityUserToken<string>>(),
            entry => entry.Entity.Name == "RecoveryCodes" && entry.State is EntityState.Added or EntityState.Modified);
        Assert.Equal(2, await context.SaveChangesAsync());

        using var readContext = CreateContext();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(readContext));
        var saved = await FindSeededUserAsync(readManager);
        Assert.Equal("+12025550123", saved.PhoneNumber);
        Assert.Equal("pending", await readManager.GetAuthenticationTokenAsync(saved, "Test", "PendingTestToken"));
        Assert.False(saved.TwoFactorEnabled);
        Assert.Equal(stampBefore, saved.SecurityStamp);
        Assert.Equal(0, await readManager.CountRecoveryCodesAsync(saved));
    }

    [Fact]
    public async Task EnrollmentConflictRestoresUserAndLeavesNoTokenChangesPending()
    {
        await SeedUserAsync();
        var stampBefore = await ReadSecurityStampAsync();

        using var context = CreateContext(new ConcurrentAccountEditInterceptor(UserId));
        using var userManager = CreateUserManager(new UserStore<ApplicationUser>(context));
        var user = await FindSeededUserAsync(userManager);

        var result = await new IdentityAuthenticatorEnrollment(userManager, context).EnableAsync(user);

        Assert.IsType<AuthenticatorEnrollmentResult.SaveFailed>(result);
        Assert.False(user.TwoFactorEnabled);
        Assert.Equal(stampBefore, user.SecurityStamp);
        Assert.False(StagesRecoveryCodes(context.ChangeTracker));
        Assert.Equal(EntityState.Unchanged, context.Entry(user).State);
    }

    [Fact]
    public async Task EnrollmentConflictWithTwoFactorOffAndNoCodesChangesNothing()
    {
        await SeedUserAsync();
        var stampBefore = await ReadSecurityStampAsync();

        var result = await EnableThroughEnrollmentAsync(new ConcurrentAccountEditInterceptor(UserId));

        Assert.IsType<AuthenticatorEnrollmentResult.SaveFailed>(result);
        using var readContext = CreateContext();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(readContext));
        var saved = await FindSeededUserAsync(readManager);
        Assert.False(saved.TwoFactorEnabled);
        Assert.Equal(stampBefore, saved.SecurityStamp);
        Assert.Equal(0, await readManager.CountRecoveryCodesAsync(saved));
    }

    [Fact]
    public async Task EnrollmentConflictWithTwoFactorOffKeepsExistingCodesAndKey()
    {
        var existingCodes = await SeedUserAsync(twoFactorEnabled: false, withRecoveryCodes: true);
        var keyBefore = await ReadAuthenticatorKeyAsync();

        var result = await EnableThroughEnrollmentAsync(new ConcurrentAccountEditInterceptor(UserId));

        Assert.IsType<AuthenticatorEnrollmentResult.SaveFailed>(result);
        using var readContext = CreateContext();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(readContext));
        var saved = await FindSeededUserAsync(readManager);
        Assert.False(saved.TwoFactorEnabled);
        Assert.Equal(keyBefore, await ReadAuthenticatorKeyAsync());
        await AssertEveryCodeRedeemsAsync(readManager, saved, existingCodes);
    }

    [Fact]
    public async Task EnrollmentConflictWithTwoFactorOnKeepsLiveCodes()
    {
        var existingCodes = await SeedUserAsync(twoFactorEnabled: true, withRecoveryCodes: true);

        var result = await EnableThroughEnrollmentAsync(new ConcurrentAccountEditInterceptor(UserId));

        Assert.IsType<AuthenticatorEnrollmentResult.SaveFailed>(result);
        using var readContext = CreateContext();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(readContext));
        var saved = await FindSeededUserAsync(readManager);
        Assert.True(saved.TwoFactorEnabled);
        await AssertEveryCodeRedeemsAsync(readManager, saved, existingCodes);
    }

    [Fact]
    public async Task EnrollmentRetryAfterConflictSavesTheCodesItReturns()
    {
        var oldCodes = await SeedUserAsync(withRecoveryCodes: true);
        var keyBefore = await ReadAuthenticatorKeyAsync();
        Assert.IsType<AuthenticatorEnrollmentResult.SaveFailed>(
            await EnableThroughEnrollmentAsync(new ConcurrentAccountEditInterceptor(UserId)));

        var result = await EnableThroughEnrollmentAsync();

        var enabled = Assert.IsType<AuthenticatorEnrollmentResult.Enabled>(result);
        Assert.Equal(10, enabled.RecoveryCodes.Count);
        using var readContext = CreateContext();
        using var readManager = CreateUserManager(new UserStore<ApplicationUser>(readContext));
        var saved = await FindSeededUserAsync(readManager);
        Assert.True(saved.TwoFactorEnabled);
        Assert.Equal(keyBefore, await ReadAuthenticatorKeyAsync());
        foreach (var oldCode in oldCodes)
        {
            Assert.False((await readManager.RedeemTwoFactorRecoveryCodeAsync(saved, oldCode)).Succeeded);
        }
        await AssertEveryCodeRedeemsAsync(readManager, saved, enabled.RecoveryCodes);
    }

    private AppIdentityDbContext CreateContext(params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<AppIdentityDbContext>()
            .UseSqlite(_connection)
            .AddInterceptors(interceptors)
            .Options);

    // Returns the recovery codes the account holds after seeding; none unless withRecoveryCodes is set.
    private async Task<IReadOnlyList<string>> SeedUserAsync(bool twoFactorEnabled = false, bool withRecoveryCodes = false)
    {
        using var context = CreateContext();
        using var userManager = CreateUserManager(new UserStore<ApplicationUser>(context));
        var user = new ApplicationUser { Id = UserId, UserName = Email, Email = Email };
        Assert.True((await userManager.CreateAsync(user)).Succeeded);
        Assert.True((await userManager.ResetAuthenticatorKeyAsync(user)).Succeeded);
        if (twoFactorEnabled)
        {
            Assert.True((await userManager.SetTwoFactorEnabledAsync(user, true)).Succeeded);
        }

        if (!withRecoveryCodes)
        {
            return Array.Empty<string>();
        }

        var codes = await userManager.GenerateNewTwoFactorRecoveryCodesAsync(user, 10);
        Assert.NotNull(codes);
        return codes.ToList();
    }

    // Runs one setup request through the enrollment service over its own context.
    private async Task<AuthenticatorEnrollmentResult> EnableThroughEnrollmentAsync(params IInterceptor[] interceptors)
    {
        using var context = CreateContext(interceptors);
        using var userManager = CreateUserManager(new UserStore<ApplicationUser>(context));
        var user = await FindSeededUserAsync(userManager);
        return await new IdentityAuthenticatorEnrollment(userManager, context).EnableAsync(user);
    }

    private static async Task<ApplicationUser> FindSeededUserAsync(UserManager<ApplicationUser> userManager)
    {
        var user = await userManager.FindByIdAsync(UserId);
        Assert.NotNull(user);
        return user;
    }

    // The account holds exactly these codes: the count matches and each one redeems once.
    private static async Task AssertEveryCodeRedeemsAsync(
        UserManager<ApplicationUser> userManager, ApplicationUser user, IReadOnlyList<string> expectedCodes)
    {
        Assert.Equal(expectedCodes.Count, await userManager.CountRecoveryCodesAsync(user));
        foreach (var code in expectedCodes)
        {
            Assert.True((await userManager.RedeemTwoFactorRecoveryCodeAsync(user, code)).Succeeded);
        }
    }

    private async Task<string?> ReadAuthenticatorKeyAsync()
    {
        using var context = CreateContext();
        using var userManager = CreateUserManager(new UserStore<ApplicationUser>(context));
        return await userManager.GetAuthenticatorKeyAsync(await FindSeededUserAsync(userManager));
    }

    private async Task<string?> ReadSecurityStampAsync()
    {
        using var context = CreateContext();
        return await context.Users.Where(user => user.Id == UserId).Select(user => user.SecurityStamp).SingleAsync();
    }

    private async Task<string?> ReadConcurrencyStampAsync()
    {
        using var context = CreateContext();
        return await context.Users.Where(user => user.Id == UserId).Select(user => user.ConcurrencyStamp).SingleAsync();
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

    // Counts the saves a context makes, so a test can show enrollment saves exactly once.
    private sealed class EnrollmentSaveCountingInterceptor : SaveChangesInterceptor
    {
        public int SaveCount { get; private set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            SaveCount++;
            return ValueTask.FromResult(result);
        }
    }

    // Fails the first save that carries recovery codes with an error the user store does not handle,
    // and lets every later save through, so a test can see what a later save in the same context writes.
    private sealed class ThrowOnceOnRecoveryCodeSaveInterceptor : SaveChangesInterceptor
    {
        private bool _hasThrown;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var context = eventData.Context;
            if (!_hasThrown && context != null && StagesRecoveryCodes(context.ChangeTracker))
            {
                _hasThrown = true;
                throw new InvalidOperationException("Simulated save error.");
            }

            return ValueTask.FromResult(result);
        }
    }
}
