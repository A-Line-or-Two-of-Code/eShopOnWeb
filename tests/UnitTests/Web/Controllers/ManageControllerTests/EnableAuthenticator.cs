using Microsoft.AspNetCore.Mvc;
using Microsoft.eShopWeb.Web.Controllers;
using Microsoft.eShopWeb.Web.ViewModels.Manage;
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

    private static ManageController CreateController(RecordingUserStore store, bool tokenIsValid)
        => ManageControllerTestFactory.CreateController(store, UserId, tokenIsValid);
}
