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

public class EnableAuthenticator
{
    private const string UserId = "user-1";
    private const string Email = "user@example.com";
    private const string AuthenticatorKey = "JBSWY3DPEHPK3PXP";
    private const string RecoveryCodesKey = "RecoveryCodesKey";
    private static readonly IReadOnlyList<string> OldRecoveryCodes = new[] { "old-code-1", "old-code-2" };

    [Fact]
    public async Task FailedSaveKeepsTwoFactorOffAndOldCodes()
    {
        var store = new RecordingUserStore(UserId, Email, AuthenticatorKey, twoFactorEnabled: false, OldRecoveryCodes) { FailSave = true };
        var controller = CreateController(store, tokenIsValid: true);

        var result = await controller.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        Assert.False(store.PersistedTwoFactorEnabled);
        Assert.Equal(OldRecoveryCodes, store.PersistedRecoveryCodes);
        Assert.Equal(AuthenticatorKey, store.PersistedAuthenticatorKey);
        Assert.False(controller.TempData.ContainsKey(RecoveryCodesKey));
    }

    [Fact]
    public async Task RetryAfterFailedSaveEnablesTwoFactorWithShownCodes()
    {
        var store = new RecordingUserStore(UserId, Email, AuthenticatorKey, twoFactorEnabled: false, OldRecoveryCodes) { FailSave = true };
        await CreateController(store, tokenIsValid: true).EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        store.FailSave = false;
        var retryController = CreateController(store, tokenIsValid: true);
        var result = await retryController.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(ManageController.ShowRecoveryCodes), redirect.ActionName);
        Assert.True(store.PersistedTwoFactorEnabled);
        var shownCodes = Assert.IsType<string[]>(retryController.TempData[RecoveryCodesKey]);
        Assert.Equal(shownCodes, store.PersistedRecoveryCodes);
        Assert.Equal(AuthenticatorKey, store.PersistedAuthenticatorKey);
    }

    [Fact]
    public async Task FailedSaveKeepsTwoFactorOnAndLiveCodes()
    {
        var store = new RecordingUserStore(UserId, Email, AuthenticatorKey, twoFactorEnabled: true, OldRecoveryCodes) { FailSave = true };
        var controller = CreateController(store, tokenIsValid: true);

        var result = await controller.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        Assert.IsType<ViewResult>(result);
        Assert.False(controller.ModelState.IsValid);
        Assert.True(store.PersistedTwoFactorEnabled);
        Assert.Equal(OldRecoveryCodes, store.PersistedRecoveryCodes);
        Assert.False(controller.TempData.ContainsKey(RecoveryCodesKey));
    }

    [Fact]
    public async Task SuccessfulSaveEnablesTwoFactorAndShowsTenCodes()
    {
        var store = new RecordingUserStore(UserId, Email, AuthenticatorKey, twoFactorEnabled: false, OldRecoveryCodes);
        var stampBefore = store.PersistedSecurityStamp;
        var controller = CreateController(store, tokenIsValid: true);

        var result = await controller.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(ManageController.ShowRecoveryCodes), redirect.ActionName);
        Assert.True(store.PersistedTwoFactorEnabled);
        var shownCodes = Assert.IsType<string[]>(controller.TempData[RecoveryCodesKey]);
        Assert.Equal(10, shownCodes.Length);
        Assert.Equal(shownCodes, store.PersistedRecoveryCodes);
        Assert.NotEqual(stampBefore, store.PersistedSecurityStamp);
    }

    [Fact]
    public async Task InvalidTokenLeavesAccountUnchanged()
    {
        var store = new RecordingUserStore(UserId, Email, AuthenticatorKey, twoFactorEnabled: false, OldRecoveryCodes);
        var stampBefore = store.PersistedSecurityStamp;
        var controller = CreateController(store, tokenIsValid: false);

        var result = await controller.EnableAuthenticator(new EnableAuthenticatorViewModel { Code = "123456" });

        Assert.IsType<ViewResult>(result);
        Assert.False(store.PersistedTwoFactorEnabled);
        Assert.Equal(OldRecoveryCodes, store.PersistedRecoveryCodes);
        Assert.Equal(stampBefore, store.PersistedSecurityStamp);
        Assert.False(controller.TempData.ContainsKey(RecoveryCodesKey));
    }

    // Each call models one browser request: a new controller and context over the same saved account.
    private static ManageController CreateController(RecordingUserStore store, bool tokenIsValid)
    {
        var userManager = new TokenCheckOverrideUserManager(store, tokenIsValid);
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

    // Uses the real Identity logic for every write and replaces only the time-based code check.
    private sealed class TokenCheckOverrideUserManager : UserManager<ApplicationUser>
    {
        private readonly bool _tokenIsValid;

        public TokenCheckOverrideUserManager(IUserStore<ApplicationUser> store, bool tokenIsValid)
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
            _tokenIsValid = tokenIsValid;
        }

        public override Task<bool> VerifyTwoFactorTokenAsync(ApplicationUser user, string tokenProvider, string token)
            => Task.FromResult(_tokenIsValid);
    }

    // Stages changes like the Entity Framework store and commits them only when UpdateAsync succeeds,
    // so the Persisted* members show what a database would hold after the request.
    private sealed class RecordingUserStore :
        IUserStore<ApplicationUser>,
        IUserTwoFactorStore<ApplicationUser>,
        IUserAuthenticatorKeyStore<ApplicationUser>,
        IUserTwoFactorRecoveryCodeStore<ApplicationUser>,
        IUserSecurityStampStore<ApplicationUser>
    {
        private readonly string _userId;
        private readonly string _email;
        private string? _stagedAuthenticatorKey;
        private IReadOnlyList<string>? _stagedRecoveryCodes;

        public RecordingUserStore(string userId, string email, string authenticatorKey, bool twoFactorEnabled, IReadOnlyList<string> recoveryCodes)
        {
            _userId = userId;
            _email = email;
            PersistedAuthenticatorKey = authenticatorKey;
            PersistedTwoFactorEnabled = twoFactorEnabled;
            PersistedRecoveryCodes = recoveryCodes;
            PersistedSecurityStamp = "initial-stamp";
        }

        public bool PersistedTwoFactorEnabled { get; private set; }
        public IReadOnlyList<string> PersistedRecoveryCodes { get; private set; }
        public string PersistedAuthenticatorKey { get; private set; }
        public string? PersistedSecurityStamp { get; private set; }
        public bool FailSave { get; set; }

        public Task<IdentityResult> UpdateAsync(ApplicationUser user, CancellationToken cancellationToken)
        {
            // Only the save that carries recovery codes fails, so a separate earlier save of the
            // flag would succeed and show up in the persisted state the tests assert on.
            if (FailSave && _stagedRecoveryCodes != null)
            {
                _stagedAuthenticatorKey = null;
                _stagedRecoveryCodes = null;
                return Task.FromResult(IdentityResult.Failed(new IdentityError { Description = "save failed" }));
            }

            PersistedTwoFactorEnabled = user.TwoFactorEnabled;
            PersistedSecurityStamp = user.SecurityStamp;
            PersistedAuthenticatorKey = _stagedAuthenticatorKey ?? PersistedAuthenticatorKey;
            PersistedRecoveryCodes = _stagedRecoveryCodes ?? PersistedRecoveryCodes;
            _stagedAuthenticatorKey = null;
            _stagedRecoveryCodes = null;
            return Task.FromResult(IdentityResult.Success);
        }

        public Task<ApplicationUser?> FindByIdAsync(string userId, CancellationToken cancellationToken)
        {
            ApplicationUser? user = userId == _userId
                ? new ApplicationUser
                {
                    Id = _userId,
                    UserName = _email,
                    Email = _email,
                    TwoFactorEnabled = PersistedTwoFactorEnabled,
                    SecurityStamp = PersistedSecurityStamp
                }
                : null;
            return Task.FromResult(user);
        }

        public Task<ApplicationUser?> FindByNameAsync(string normalizedUserName, CancellationToken cancellationToken)
            => Task.FromResult<ApplicationUser?>(null);

        public Task<string> GetUserIdAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.Id);
        public Task<string?> GetUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.UserName);

        public Task SetUserNameAsync(ApplicationUser user, string? userName, CancellationToken cancellationToken)
        {
            user.UserName = userName;
            return Task.CompletedTask;
        }

        public Task<string?> GetNormalizedUserNameAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.NormalizedUserName);

        public Task SetNormalizedUserNameAsync(ApplicationUser user, string? normalizedName, CancellationToken cancellationToken)
        {
            user.NormalizedUserName = normalizedName;
            return Task.CompletedTask;
        }

        public Task<IdentityResult> CreateAsync(ApplicationUser user, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IdentityResult> DeleteAsync(ApplicationUser user, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SetTwoFactorEnabledAsync(ApplicationUser user, bool enabled, CancellationToken cancellationToken)
        {
            user.TwoFactorEnabled = enabled;
            return Task.CompletedTask;
        }

        public Task<bool> GetTwoFactorEnabledAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.TwoFactorEnabled);

        public Task SetAuthenticatorKeyAsync(ApplicationUser user, string key, CancellationToken cancellationToken)
        {
            _stagedAuthenticatorKey = key;
            return Task.CompletedTask;
        }

        public Task<string?> GetAuthenticatorKeyAsync(ApplicationUser user, CancellationToken cancellationToken)
            => Task.FromResult<string?>(_stagedAuthenticatorKey ?? PersistedAuthenticatorKey);

        public Task ReplaceCodesAsync(ApplicationUser user, IEnumerable<string> recoveryCodes, CancellationToken cancellationToken)
        {
            _stagedRecoveryCodes = recoveryCodes.ToArray();
            return Task.CompletedTask;
        }

        public Task<bool> RedeemCodeAsync(ApplicationUser user, string code, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> CountCodesAsync(ApplicationUser user, CancellationToken cancellationToken)
            => Task.FromResult(PersistedRecoveryCodes.Count);

        public Task SetSecurityStampAsync(ApplicationUser user, string stamp, CancellationToken cancellationToken)
        {
            user.SecurityStamp = stamp;
            return Task.CompletedTask;
        }

        public Task<string?> GetSecurityStampAsync(ApplicationUser user, CancellationToken cancellationToken) => Task.FromResult(user.SecurityStamp);

        public void Dispose()
        {
        }
    }
}
