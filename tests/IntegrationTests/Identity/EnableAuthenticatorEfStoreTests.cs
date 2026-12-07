#nullable enable

using System;
using System.Data.Common;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.eShopWeb.Web.Controllers;
using Microsoft.eShopWeb.Web.Services;
using Microsoft.eShopWeb.Web.ViewModels.Manage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Identity;

// Runs authenticator setup against the Entity Framework Identity store on a relational database,
// and reads the account back through a fresh context, to show what the store really saved.
public sealed class EnableAuthenticatorEfStoreTests : IDisposable
{
    private const string UserId = "ef-store-user";
    private const string Email = "ef-store-user@example.com";
    private const string RecoveryCodesTempDataKey = "RecoveryCodesKey";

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
        var controller = CreateController(context);
        var result = await controller.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(ManageController.ShowRecoveryCodes), redirect.ActionName);
        var shownCodes = Assert.IsType<string[]>(controller.TempData[RecoveryCodesTempDataKey]);
        Assert.Equal(10, shownCodes.Length);

        using var readContext = CreateContext();
        using var readManager = CreateUserManager(readContext);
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
        var controller = CreateController(context);
        var result = await controller.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        Assert.False(controller.TempData.ContainsKey(RecoveryCodesTempDataKey));

        using var readContext = CreateContext();
        using var readManager = CreateUserManager(readContext);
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
        using var userManager = CreateUserManager(context);
        var user = new ApplicationUser { Id = UserId, UserName = Email, Email = Email };
        Assert.True((await userManager.CreateAsync(user)).Succeeded);
        Assert.True((await userManager.ResetAuthenticatorKeyAsync(user)).Succeeded);
    }

    private async Task<string?> ReadSecurityStampAsync()
    {
        using var context = CreateContext();
        return await context.Users.Where(user => user.Id == UserId).Select(user => user.SecurityStamp).SingleAsync();
    }

    private static UserManager<ApplicationUser> CreateUserManager(AppIdentityDbContext context) =>
        new AcceptingAuthenticatorCodeUserManager(new UserStore<ApplicationUser>(context));

    private static ManageController CreateController(AppIdentityDbContext context)
    {
        var userManager = CreateUserManager(context);
        var signInManager = new Mock<SignInManager<ApplicationUser>>(
            userManager,
            Mock.Of<IHttpContextAccessor>(),
            Mock.Of<IUserClaimsPrincipalFactory<ApplicationUser>>(),
            Options.Create(new IdentityOptions()),
            Mock.Of<ILogger<SignInManager<ApplicationUser>>>(),
            Mock.Of<IAuthenticationSchemeProvider>(),
            Mock.Of<IUserConfirmation<ApplicationUser>>());

        var httpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, UserId) }, "Test"))
        };

        return new ManageController(
            userManager,
            signInManager.Object,
            Mock.Of<IEmailSender>(),
            Mock.Of<IAppLogger<ManageController>>(),
            UrlEncoder.Default)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, Mock.Of<ITempDataProvider>())
        };
    }

    // Replaces only the time-based code check; every write goes through the real Identity logic and store.
    private sealed class AcceptingAuthenticatorCodeUserManager : UserManager<ApplicationUser>
    {
        public AcceptingAuthenticatorCodeUserManager(IUserStore<ApplicationUser> store)
            : base(
                store,
                Microsoft.Extensions.Options.Options.Create(new IdentityOptions()),
                new PasswordHasher<ApplicationUser>(),
                Array.Empty<IUserValidator<ApplicationUser>>(),
                Array.Empty<IPasswordValidator<ApplicationUser>>(),
                new UpperInvariantLookupNormalizer(),
                new IdentityErrorDescriber(),
                Mock.Of<IServiceProvider>(),
                Mock.Of<ILogger<UserManager<ApplicationUser>>>())
        {
        }

        public override Task<bool> VerifyTwoFactorTokenAsync(ApplicationUser user, string tokenProvider, string token)
            => Task.FromResult(true);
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

        private static bool StagesRecoveryCodes(ChangeTracker changeTracker) =>
            changeTracker.Entries<IdentityUserToken<string>>()
                .Any(entry => entry.State is EntityState.Added or EntityState.Modified);

        private static void AddParameter(DbCommand command, string name, string value)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }
    }
}
