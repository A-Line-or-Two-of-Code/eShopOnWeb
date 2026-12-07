using Microsoft.AspNetCore.Mvc;
using Microsoft.eShopWeb.Web.Controllers;
using Microsoft.eShopWeb.Web.ViewModels.Manage;
using Xunit;

namespace Microsoft.eShopWeb.UnitTests.Web.Controllers.ManageControllerTests;

public class GenerateRecoveryCodes
{
    private const string UserId = "recovery-codes-user-1";
    private const string Email = "recovery-codes-user@example.com";
    private const string AuthenticatorKey = "JBSWY3DPEHPK3PXP";
    private static readonly IReadOnlyList<string> ExistingRecoveryCodes = new[] { "code-1", "code-2" };

    [Fact]
    public async Task FailedCodeSaveReturnsWarningViewWithModelErrorAndKeepsOldCodes()
    {
        var store = CreateStoreWithTwoFactorOn();
        store.FailSave = true;
        var controller = ManageControllerTestFactory.CreateController(store, UserId, tokenIsValid: true);

        var result = await controller.GenerateRecoveryCodes();

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal(nameof(ManageController.GenerateRecoveryCodes), view.ViewName);
        Assert.Null(view.Model);
        Assert.False(controller.ModelState.IsValid);
        var entry = controller.ModelState[string.Empty];
        Assert.NotNull(entry);
        Assert.Equal("Recovery codes could not be saved. Please try again.", Assert.Single(entry.Errors).ErrorMessage);
        Assert.Equal(ExistingRecoveryCodes, store.PersistedRecoveryCodes);
        Assert.Equal(1, store.UpdateCallCount);
    }

    [Fact]
    public async Task FailedCodeSaveMessageRevealsNoSecretOrStoreDetail()
    {
        var store = CreateStoreWithTwoFactorOn();
        store.FailSave = true;
        var stamp = store.PersistedSecurityStamp;
        var controller = ManageControllerTestFactory.CreateController(store, UserId, tokenIsValid: true);

        await controller.GenerateRecoveryCodes();

        var entry = controller.ModelState[string.Empty];
        Assert.NotNull(entry);
        Assert.NotNull(stamp);
        var message = Assert.Single(entry.Errors).ErrorMessage;
        Assert.Contains("try again", message, StringComparison.OrdinalIgnoreCase);
        foreach (var code in ExistingRecoveryCodes)
        {
            Assert.DoesNotContain(code, message, StringComparison.OrdinalIgnoreCase);
        }
        Assert.DoesNotContain(stamp, message);
        Assert.DoesNotContain("save failed", message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("still work", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SuccessfulCodeSaveShowsTheTenSavedCodes()
    {
        var store = CreateStoreWithTwoFactorOn();
        var controller = ManageControllerTestFactory.CreateController(store, UserId, tokenIsValid: true);

        var result = await controller.GenerateRecoveryCodes();

        var view = Assert.IsType<ViewResult>(result);
        Assert.Equal(nameof(ManageController.ShowRecoveryCodes), view.ViewName);
        var model = Assert.IsType<ShowRecoveryCodesViewModel>(view.Model);
        var codes = Assert.IsType<string[]>(model.RecoveryCodes);
        Assert.Equal(10, codes.Length);
        Assert.Equal(codes, store.PersistedRecoveryCodes);
        Assert.Equal(1, store.UpdateCallCount);
    }

    private static RecordingUserStore CreateStoreWithTwoFactorOn() =>
        new(UserId, Email, AuthenticatorKey, twoFactorEnabled: true, ExistingRecoveryCodes);
}
