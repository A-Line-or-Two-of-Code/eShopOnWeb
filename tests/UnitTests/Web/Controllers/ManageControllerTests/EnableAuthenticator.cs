using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.eShopWeb.Web.Controllers;
using Microsoft.eShopWeb.Web.ViewModels.Manage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using Xunit;

namespace Microsoft.eShopWeb.UnitTests.Web.Controllers.ManageControllerTests;

// Checks only the form response of EnableAuthenticator. What the Identity store saves is checked
// against the Entity Framework store in tests/IntegrationTests/Identity/EnableAuthenticatorEfStoreTests.cs.
public class EnableAuthenticator
{
    private const string UserId = "user-1";
    private const string Email = "user@example.com";
    private const string AuthenticatorKey = "JBSWY3DPEHPK3PXP";
    private const string FormattedAuthenticatorKey = "jbsw y3dp ehpk 3pxp";
    private const string InitialSecurityStamp = "initial-stamp";
    private const string RecoveryCodesKey = "RecoveryCodesKey";

    [Fact]
    public async Task InvalidTokenReturnsFormWithoutCallingEnrollment()
    {
        var enrollment = new EnableAuthenticatorFakeEnrollment(new AuthenticatorEnrollmentResult.Enabled(CreateCodes("unused")));
        var user = CreateUser();
        var userManager = CreateUserManagerMock(user, tokenIsValid: false);
        var controller = CreateController(userManager, enrollment);

        var result = await controller.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        Assert.IsType<ViewResult>(result);
        Assert.True(controller.ModelState.ContainsKey("Code"));
        Assert.Empty(enrollment.Calls);
        Assert.False(controller.TempData.ContainsKey(RecoveryCodesKey));
        Assert.False(user.TwoFactorEnabled);
        Assert.Equal(InitialSecurityStamp, user.SecurityStamp);
        // A wrong code may only read the account: any write through the user manager fails here.
        // The UserManager constructor itself sets Logger, so that call is expected.
        userManager.VerifySet(manager => manager.Logger = It.IsAny<ILogger>());
        userManager.Verify(manager => manager.GetUserAsync(It.IsAny<ClaimsPrincipal>()));
        userManager.Verify(manager => manager.VerifyTwoFactorTokenAsync(user, It.IsAny<string>(), It.IsAny<string>()));
        userManager.Verify(manager => manager.GetAuthenticatorKeyAsync(user));
        userManager.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SaveFailedReturnsFormWithRetryErrorAndReloadedKey()
    {
        var enrollment = new EnableAuthenticatorFakeEnrollment(new AuthenticatorEnrollmentResult.SaveFailed());
        var controller = CreateController(CreateUser(), tokenIsValid: true, enrollment);

        var result = await controller.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        var view = Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        var formErrors = controller.ModelState[string.Empty];
        Assert.NotNull(formErrors);
        Assert.Contains(
            formErrors.Errors,
            error => error.ErrorMessage == "Recovery codes could not be saved. Please try again.");
        Assert.False(controller.TempData.ContainsKey(RecoveryCodesKey));
        var model = Assert.IsType<EnableAuthenticatorViewModel>(view.Model);
        Assert.Equal(FormattedAuthenticatorKey, model.SharedKey);
        Assert.NotNull(model.AuthenticatorUri);
    }

    [Fact]
    public async Task EnrollmentReceivesUserWithTheFlagAndStampItWasLoadedWith()
    {
        var enrollment = new EnableAuthenticatorFakeEnrollment(new AuthenticatorEnrollmentResult.Enabled(CreateCodes("code")));
        var controller = CreateController(CreateUser(), tokenIsValid: true, enrollment);

        await controller.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        var call = Assert.Single(enrollment.Calls);
        Assert.Equal(UserId, call.UserId);
        Assert.False(call.TwoFactorEnabled);
        Assert.Equal(InitialSecurityStamp, call.SecurityStamp);
    }

    [Fact]
    public async Task EnabledRedirectsAndShowsTheReturnedCodes()
    {
        var codes = CreateCodes("code");
        var enrollment = new EnableAuthenticatorFakeEnrollment(new AuthenticatorEnrollmentResult.Enabled(codes));
        var controller = CreateController(CreateUser(), tokenIsValid: true, enrollment);

        var result = await controller.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(ManageController.ShowRecoveryCodes), redirect.ActionName);
        var shownCodes = Assert.IsType<string[]>(controller.TempData[RecoveryCodesKey]);
        Assert.Equal(codes, shownCodes);
    }

    [Fact]
    public async Task RetryAfterSaveFailedShowsTheCodesOfTheSecondCall()
    {
        var failed = CreateController(CreateUser(), tokenIsValid: true,
            new EnableAuthenticatorFakeEnrollment(new AuthenticatorEnrollmentResult.SaveFailed()));
        await failed.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        var retryCodes = CreateCodes("retry-code");
        var retry = CreateController(CreateUser(), tokenIsValid: true,
            new EnableAuthenticatorFakeEnrollment(new AuthenticatorEnrollmentResult.Enabled(retryCodes)));
        var result = await retry.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(ManageController.ShowRecoveryCodes), redirect.ActionName);
        Assert.Equal(retryCodes, Assert.IsType<string[]>(retry.TempData[RecoveryCodesKey]));
    }

    private static string[] CreateCodes(string prefix) =>
        Enumerable.Range(1, 10).Select(index => $"{prefix}-{index}").ToArray();

    private static ApplicationUser CreateUser() => new()
    {
        Id = UserId,
        UserName = Email,
        Email = Email,
        TwoFactorEnabled = false,
        SecurityStamp = InitialSecurityStamp
    };

    // Each call models one browser request: a new controller and context for the signed-in account.
    private static ManageController CreateController(ApplicationUser user, bool tokenIsValid, IAuthenticatorEnrollment enrollment) =>
        CreateController(CreateUserManagerMock(user, tokenIsValid), enrollment);

    private static Mock<UserManager<ApplicationUser>> CreateUserManagerMock(ApplicationUser user, bool tokenIsValid)
    {
        var userManager = new Mock<UserManager<ApplicationUser>>(
            Mock.Of<IUserStore<ApplicationUser>>(),
            Options.Create(new IdentityOptions()),
            new PasswordHasher<ApplicationUser>(),
            Array.Empty<IUserValidator<ApplicationUser>>(),
            Array.Empty<IPasswordValidator<ApplicationUser>>(),
            new UpperInvariantLookupNormalizer(),
            new IdentityErrorDescriber(),
            Mock.Of<IServiceProvider>(),
            Mock.Of<ILogger<UserManager<ApplicationUser>>>());
        userManager.Setup(manager => manager.GetUserAsync(It.IsAny<ClaimsPrincipal>())).ReturnsAsync(user);
        userManager.Setup(manager => manager.VerifyTwoFactorTokenAsync(user, It.IsAny<string>(), It.IsAny<string>()))
            .ReturnsAsync(tokenIsValid);
        userManager.Setup(manager => manager.GetAuthenticatorKeyAsync(user)).ReturnsAsync(AuthenticatorKey);
        return userManager;
    }

    private static ManageController CreateController(Mock<UserManager<ApplicationUser>> userManager, IAuthenticatorEnrollment enrollment)
    {
        var signInManager = new Mock<SignInManager<ApplicationUser>>(
            userManager.Object,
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
            userManager.Object,
            signInManager.Object,
            Mock.Of<IEmailSender>(),
            Mock.Of<IAppLogger<ManageController>>(),
            UrlEncoder.Default,
            enrollment)
        {
            ControllerContext = new ControllerContext { HttpContext = httpContext },
            TempData = new TempDataDictionary(httpContext, Mock.Of<ITempDataProvider>())
        };
    }

    // Returns a fixed result and records the user fields it was given, so a test can tell whether
    // the controller changed the account itself before handing it over.
    private sealed class EnableAuthenticatorFakeEnrollment : IAuthenticatorEnrollment
    {
        private readonly AuthenticatorEnrollmentResult _result;
        private readonly List<EnableAuthenticatorEnrollmentCall> _calls = new();

        public EnableAuthenticatorFakeEnrollment(AuthenticatorEnrollmentResult result) => _result = result;

        public IReadOnlyList<EnableAuthenticatorEnrollmentCall> Calls => _calls;

        public Task<AuthenticatorEnrollmentResult> EnableAsync(ApplicationUser user, CancellationToken cancellationToken = default)
        {
            _calls.Add(new EnableAuthenticatorEnrollmentCall(user.Id, user.TwoFactorEnabled, user.SecurityStamp));
            return Task.FromResult(_result);
        }
    }

    private sealed record EnableAuthenticatorEnrollmentCall(string UserId, bool TwoFactorEnabled, string? SecurityStamp);
}
