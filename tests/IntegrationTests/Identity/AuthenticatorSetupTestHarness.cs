#nullable enable

using System;
using System.Linq;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.eShopWeb.Web.Controllers;
using Microsoft.eShopWeb.Web.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace Microsoft.eShopWeb.IntegrationTests.Identity;

// Builds ManageController over a real Identity user store, for the authenticator setup tests.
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

    // True when the pending save writes a user token; during setup that is the recovery-code save.
    public static bool StagesRecoveryCodes(ChangeTracker changeTracker) =>
        changeTracker.Entries<IdentityUserToken<string>>()
            .Any(entry => entry.State is EntityState.Added or EntityState.Modified);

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
