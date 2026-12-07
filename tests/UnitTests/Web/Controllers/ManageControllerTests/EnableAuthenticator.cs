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

    [Fact]
    public async Task FailedNewKeySaveShowsErrorAndNoKey()
    {
        var store = new RecordingUserStore(UserId, Email, authenticatorKey: "", twoFactorEnabled: false, OldRecoveryCodes) { FailAuthenticatorKeySave = true };
        var stampBefore = store.PersistedSecurityStamp;
        var controller = CreateController(store, tokenIsValid: true);

        var result = await controller.EnableAuthenticator();

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<EnableAuthenticatorViewModel>(view.Model);
        Assert.True(string.IsNullOrEmpty(model.SharedKey));
        Assert.True(string.IsNullOrEmpty(model.AuthenticatorUri));
        Assert.False(controller.ModelState.IsValid);
        var entry = controller.ModelState[string.Empty];
        Assert.NotNull(entry);
        var message = Assert.Single(entry.Errors).ErrorMessage;
        Assert.Contains("try again", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("save failed", message, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(stampBefore);
        Assert.DoesNotContain(stampBefore, message);
        Assert.Equal("", store.PersistedAuthenticatorKey);
        Assert.Equal(stampBefore, store.PersistedSecurityStamp);
        Assert.Equal(1, store.UpdateCallCount);
    }

    [Fact]
    public async Task EmptyKeyIsCreatedAndShownWhenTheSaveSucceeds()
    {
        var store = new RecordingUserStore(UserId, Email, authenticatorKey: "", twoFactorEnabled: false, OldRecoveryCodes);
        var controller = CreateController(store, tokenIsValid: true);

        var result = await controller.EnableAuthenticator();

        var view = Assert.IsType<ViewResult>(result);
        var model = Assert.IsType<EnableAuthenticatorViewModel>(view.Model);
        Assert.True(controller.ModelState.IsValid);
        Assert.False(string.IsNullOrEmpty(model.SharedKey));
        Assert.False(string.IsNullOrEmpty(store.PersistedAuthenticatorKey));
        Assert.False(string.IsNullOrEmpty(model.AuthenticatorUri));
    }

    private static ManageController CreateController(RecordingUserStore store, bool tokenIsValid)
        => ManageControllerTestFactory.CreateController(store, UserId, tokenIsValid);
}
