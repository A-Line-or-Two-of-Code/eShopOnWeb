using Microsoft.AspNetCore.Mvc;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.eShopWeb.Web.Controllers;
using Xunit;

namespace Microsoft.eShopWeb.UnitTests.Web.Controllers.ManageControllerTests;

public class ResetAuthenticator
{
    private const string UserId = "reset-user-1";
    private const string Email = "reset-user@example.com";
    private const string OldAuthenticatorKey = "JBSWY3DPEHPK3PXP";
    private static readonly IReadOnlyList<string> ExistingRecoveryCodes = new[] { "code-1", "code-2" };

    [Fact]
    public async Task FailedKeySaveKeepsTwoFactorOnOldKeyAndStamp()
    {
        var store = CreateStoreWithTwoFactorOn();
        store.FailAuthenticatorKeySave = true;
        var stampBefore = store.PersistedSecurityStamp;
        var controller = ManageControllerTestFactory.CreateController(store, UserId, tokenIsValid: true);

        var result = await controller.ResetAuthenticator();

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal(nameof(ManageController.ResetAuthenticator), view.ViewName);
        Assert.False(controller.ModelState.IsValid);
        Assert.True(controller.ModelState.ContainsKey(string.Empty));
        Assert.True(store.PersistedTwoFactorEnabled);
        Assert.Equal(OldAuthenticatorKey, store.PersistedAuthenticatorKey);
        Assert.Equal(stampBefore, store.PersistedSecurityStamp);
    }

    [Fact]
    public async Task FailedKeySaveRestoresFlagAndStampOnLoadedUser()
    {
        var store = CreateStoreWithTwoFactorOn();
        store.FailAuthenticatorKeySave = true;
        var stampBefore = store.PersistedSecurityStamp;
        var controller = ManageControllerTestFactory.CreateController(store, UserId, tokenIsValid: true);

        await controller.ResetAuthenticator();

        var loadedUser = Assert.IsType<ApplicationUser>(store.LastUpdatedUser);
        Assert.True(loadedUser.TwoFactorEnabled);
        Assert.Equal(stampBefore, loadedUser.SecurityStamp);
    }

    [Fact]
    public async Task FailedKeySaveMessageRevealsNoSecretOrStoreDetail()
    {
        var store = CreateStoreWithTwoFactorOn();
        store.FailAuthenticatorKeySave = true;
        var stampBefore = store.PersistedSecurityStamp;
        var controller = ManageControllerTestFactory.CreateController(store, UserId, tokenIsValid: true);

        await controller.ResetAuthenticator();

        var entry = controller.ModelState[string.Empty];
        Assert.NotNull(entry);
        Assert.NotNull(stampBefore);
        var message = Assert.Single(entry.Errors).ErrorMessage;
        Assert.Contains("authenticator key could not be reset", message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("try again", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(OldAuthenticatorKey, message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(stampBefore, message);
        Assert.DoesNotContain("save failed", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SuccessfulResetSavesOnceWithFlagOffNewKeyAndNewStamp()
    {
        var store = CreateStoreWithTwoFactorOn();
        var stampBefore = store.PersistedSecurityStamp;
        var controller = ManageControllerTestFactory.CreateController(store, UserId, tokenIsValid: true);

        var result = await controller.ResetAuthenticator();

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(ManageController.EnableAuthenticator), redirect.ActionName);
        Assert.Equal(1, store.UpdateCallCount);
        Assert.False(store.PersistedTwoFactorEnabled);
        Assert.NotEqual(OldAuthenticatorKey, store.PersistedAuthenticatorKey);
        Assert.NotEqual(stampBefore, store.PersistedSecurityStamp);
    }

    [Fact]
    public async Task RetryAfterFailedKeySaveResetsTheAuthenticator()
    {
        var store = CreateStoreWithTwoFactorOn();
        store.FailAuthenticatorKeySave = true;
        await ManageControllerTestFactory.CreateController(store, UserId, tokenIsValid: true).ResetAuthenticator();

        store.FailAuthenticatorKeySave = false;
        var result = await ManageControllerTestFactory.CreateController(store, UserId, tokenIsValid: true).ResetAuthenticator();

        var redirect = Assert.IsType<RedirectToActionResult>(result);
        Assert.Equal(nameof(ManageController.EnableAuthenticator), redirect.ActionName);
        Assert.False(store.PersistedTwoFactorEnabled);
        Assert.NotEqual(OldAuthenticatorKey, store.PersistedAuthenticatorKey);
    }

    private static RecordingUserStore CreateStoreWithTwoFactorOn() =>
        new(UserId, Email, OldAuthenticatorKey, twoFactorEnabled: true, ExistingRecoveryCodes);
}
