#nullable enable

using System;
using System.Data.Common;
using System.Linq;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.eShopWeb.Web.Controllers;
using Microsoft.eShopWeb.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace Microsoft.eShopWeb.IntegrationTests.Identity;

// Builds ManageController over a real Identity user store, for the authenticator setup and reset tests.
internal static class AuthenticatorSetupTestHarness
{
    public const string RecoveryCodesTempDataKey = "RecoveryCodesKey";

    public static UserManager<ApplicationUser> CreateUserManager(IUserStore<ApplicationUser> store) =>
        new AcceptingAuthenticatorCodeUserManager(store);

    // One controller models one browser request for the signed-in account. The context must be the one
    // the user manager's store saves through, as it is for one request in the app.
    public static ManageController CreateController(UserManager<ApplicationUser> userManager, AppIdentityDbContext context, string userId)
    {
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
            User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, userId) }, "Test"))
        };

        return new ManageController(
            userManager,
            signInManager.Object,
            Mock.Of<IEmailSender>(),
            Mock.Of<IAppLogger<ManageController>>(),
            UrlEncoder.Default,
            new IdentityAuthenticatorEnrollment(userManager, context))
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, Mock.Of<ITempDataProvider>())
        };
    }

    // True when the pending save writes a user token: the recovery codes during setup, the
    // authenticator key during a reset.
    public static bool StagesUserToken(ChangeTracker changeTracker) =>
        changeTracker.Entries<IdentityUserToken<string>>()
            .Any(entry => entry.State is EntityState.Added or EntityState.Modified);

    // When a save is about to run with a user token staged, another request changes the account's
    // concurrency stamp. The save then hits a real concurrency conflict in the relational database.
    public sealed class ConcurrentAccountEditInterceptor : SaveChangesInterceptor
    {
        private readonly string _userId;

        public ConcurrentAccountEditInterceptor(string userId) => _userId = userId;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            var context = eventData.Context;
            if (context != null && StagesUserToken(context.ChangeTracker))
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

    // Just before a save runs with a user token staged, another request changes the account's
    // concurrency stamp through its own context, so the save works on a stale account.
    public sealed class ConcurrentAccountEditUserStore : UserStore<ApplicationUser>
    {
        private readonly Func<AsyncServiceScope> _createOtherRequestScope;

        public ConcurrentAccountEditUserStore(AppIdentityDbContext context, Func<AsyncServiceScope> createOtherRequestScope)
            : base(context)
        {
            _createOtherRequestScope = createOtherRequestScope;
        }

        public override async Task<IdentityResult> UpdateAsync(ApplicationUser user, CancellationToken cancellationToken = default)
        {
            if (StagesUserToken(Context.ChangeTracker))
            {
                await using var otherRequest = _createOtherRequestScope();
                var otherContext = otherRequest.ServiceProvider.GetRequiredService<AppIdentityDbContext>();
                var account = await otherContext.Users.SingleAsync(candidate => candidate.Id == user.Id, cancellationToken);
                account.ConcurrencyStamp = Guid.NewGuid().ToString();
                await otherContext.SaveChangesAsync(cancellationToken);
            }

            return await base.UpdateAsync(user, cancellationToken);
        }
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
}
