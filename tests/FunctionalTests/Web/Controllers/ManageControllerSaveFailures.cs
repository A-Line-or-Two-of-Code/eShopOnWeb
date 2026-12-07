using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Microsoft.eShopWeb.FunctionalTests.Web.Controllers;

/// <summary>
/// Renders the authenticator and recovery-code pages through the hosted app, to show that a failed
/// save reaches the user as an error on the page and that a successful save shows the new codes.
/// </summary>
[Collection("Sequential")]
public class ManageControllerSaveFailures : IClassFixture<TestApplication>, IClassFixture<TokenSaveFailureApplication>
{
    private const string DemoUserEmail = "demouser@microsoft.com";
    private const string DemoUserPassword = "Pass@word1";
    private const string RecoveryCodeElement = "<code>";

    private readonly TestApplication _application;
    private readonly TokenSaveFailureApplication _tokenSaveFailureApplication;

    public ManageControllerSaveFailures(TestApplication application, TokenSaveFailureApplication tokenSaveFailureApplication)
    {
        _application = application;
        _tokenSaveFailureApplication = tokenSaveFailureApplication;
    }

    [Fact]
    public async Task FailedKeySaveShowsTheErrorAndNoKeyOnTheEnableAuthenticatorPage()
    {
        await RemoveDemoUserAuthenticatorKeyAsync(_tokenSaveFailureApplication);
        var client = await CreateSignedInClientAsync(_tokenSaveFailureApplication);

        var response = await client.GetAsync("/manage/enable-authenticator");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("Your authenticator key could not be created. Please try again.", body);
        Assert.Contains("id=\"qrCodeData\"", body);
        Assert.DoesNotMatch("id=\"qrCodeData\" data-url=\"[^\"]+\"", body);
    }

    [Fact]
    public async Task FailedRecoveryCodeSaveShowsTheErrorAndNoCodes()
    {
        await SetDemoUserTwoFactorEnabledAsync(_tokenSaveFailureApplication, enabled: true);
        try
        {
            var client = await CreateSignedInClientAsync(_tokenSaveFailureApplication);

            var response = await PostGenerateRecoveryCodesAsync(client);
            var body = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Recovery codes could not be saved. Please try again.", body);
            Assert.DoesNotContain(RecoveryCodeElement, body);
        }
        finally
        {
            await SetDemoUserTwoFactorEnabledAsync(_tokenSaveFailureApplication, enabled: false);
        }
    }

    [Fact]
    public async Task SuccessfulRecoveryCodeSaveShowsTheTenNewCodes()
    {
        await SetDemoUserTwoFactorEnabledAsync(_application, enabled: true);
        try
        {
            var client = await CreateSignedInClientAsync(_application);

            var response = await PostGenerateRecoveryCodesAsync(client);
            var body = await response.Content.ReadAsStringAsync();

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Contains("Recovery codes", body);
            Assert.Equal(10, Regex.Matches(body, Regex.Escape(RecoveryCodeElement)).Count);
        }
        finally
        {
            await SetDemoUserTwoFactorEnabledAsync(_application, enabled: false);
        }
    }

    private static async Task<HttpClient> CreateSignedInClientAsync(TestApplication application)
    {
        var client = application.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = true });
        var loginPage = await client.GetStringAsync("/Identity/Account/Login");
        var loginForm = new List<KeyValuePair<string, string>>
        {
            new("email", DemoUserEmail),
            new("password", DemoUserPassword),
            new(WebPageHelpers.TokenTag, WebPageHelpers.GetRequestVerificationToken(loginPage))
        };
        var response = await client.PostAsync("/Identity/Account/Login", new FormUrlEncodedContent(loginForm));
        response.EnsureSuccessStatusCode();
        return client;
    }

    private static async Task<HttpResponseMessage> PostGenerateRecoveryCodesAsync(HttpClient client)
    {
        var accountPage = await client.GetStringAsync("/manage/my-account");
        var form = new List<KeyValuePair<string, string>>
        {
            new(WebPageHelpers.TokenTag, WebPageHelpers.GetRequestVerificationToken(accountPage))
        };
        return await client.PostAsync("/manage/generate-recovery-codes", new FormUrlEncodedContent(form));
    }

    // Writes the flag straight to the database. Going through UserManager would also rotate the
    // security stamp, which can sign the test's session out.
    private static async Task SetDemoUserTwoFactorEnabledAsync(TestApplication application, bool enabled)
    {
        using var scope = application.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>();
        var user = await context.Users.SingleAsync(candidate => candidate.Email == DemoUserEmail);
        user.TwoFactorEnabled = enabled;
        await context.SaveChangesAsync();
    }

    private static async Task RemoveDemoUserAuthenticatorKeyAsync(TestApplication application)
    {
        using var scope = application.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<AppIdentityDbContext>();
        var user = await context.Users.SingleAsync(candidate => candidate.Email == DemoUserEmail);
        var keyTokens = await context.UserTokens
            .Where(token => token.UserId == user.Id && token.Name == "AuthenticatorKey")
            .ToListAsync();
        context.UserTokens.RemoveRange(keyTokens);
        await context.SaveChangesAsync();
    }
}
