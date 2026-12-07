using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Microsoft.eShopWeb.FunctionalTests.Web.Controllers;

/// <summary>
/// Enabling an authenticator replaces the user's recovery codes and redirects to the page that shows them,
/// so that page must render the new codes or the user is left without any usable ones.
/// </summary>
[Collection("Sequential")]
public class ManageControllerRecoveryCodes : IClassFixture<TestApplication>
{
    private const string Password = "Pass@word1";
    private const int ExpectedRecoveryCodeCount = 10;
    private static readonly Regex RecoveryCodePattern = new("<code>([^<]+)</code>");

    private readonly TestApplication _factory;
    private readonly HttpClient _client;

    public ManageControllerRecoveryCodes(TestApplication factory)
    {
        _factory = factory;
        _client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false
        });
    }

    [Fact]
    public async Task EnableAuthenticatorRedirectShowsTheNewlyStoredRecoveryCodesAsync()
    {
        // A fresh user keeps the shared seeded accounts free of two-factor sign-in.
        var email = await CreateUserAndSignInAsync();

        var enablePage = await _client.GetAsync("/manage/enable-authenticator");
        enablePage.EnsureSuccessStatusCode();
        var enableForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Code"] = await CurrentAuthenticatorCodeAsync(email),
            [WebPageHelpers.TokenTag] = WebPageHelpers.GetRequestVerificationToken(await enablePage.Content.ReadAsStringAsync())
        });

        var enableResponse = await _client.PostAsync("/manage/enable-authenticator", enableForm);

        Assert.Equal(HttpStatusCode.Redirect, enableResponse.StatusCode);
        var showCodesLocation = enableResponse.Headers.Location;
        Assert.NotNull(showCodesLocation);
        Assert.Equal("/manage/show-recovery-codes", showCodesLocation.OriginalString);

        var showCodesResponse = await _client.GetAsync(showCodesLocation);

        Assert.Equal(HttpStatusCode.OK, showCodesResponse.StatusCode);
        var shownCodes = RecoveryCodePattern.Matches(await showCodesResponse.Content.ReadAsStringAsync())
            .Select(match => match.Groups[1].Value)
            .ToList();
        Assert.Equal(ExpectedRecoveryCodeCount, shownCodes.Distinct().Count());
        await AssertEveryCodeIsStoredForUserAsync(email, shownCodes);
    }

    [Fact]
    public async Task ShowRecoveryCodesWithoutPendingCodesRedirectsToTwoFactorPageAsync()
    {
        await CreateUserAndSignInAsync();

        var response = await _client.GetAsync("/manage/show-recovery-codes");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/manage/two-factor-authentication", response.Headers.Location?.OriginalString);
    }

    private async Task<string> CreateUserAndSignInAsync()
    {
        var email = $"recovery-codes-{Guid.NewGuid():N}@example.com";
        using (var scope = _factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var created = await userManager.CreateAsync(new ApplicationUser { UserName = email, Email = email }, Password);
            Assert.True(created.Succeeded);
        }

        var loginPage = await _client.GetAsync("/identity/account/login");
        loginPage.EnsureSuccessStatusCode();
        var loginForm = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = email,
            ["Password"] = Password,
            [WebPageHelpers.TokenTag] = WebPageHelpers.GetRequestVerificationToken(await loginPage.Content.ReadAsStringAsync())
        });
        var loginResponse = await _client.PostAsync("/identity/account/login", loginForm);
        Assert.Equal(HttpStatusCode.Redirect, loginResponse.StatusCode);

        return email;
    }

    private async Task<string> CurrentAuthenticatorCodeAsync(string email)
    {
        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);
        var key = await userManager.GetAuthenticatorKeyAsync(user);
        Assert.False(string.IsNullOrEmpty(key));

        return Rfc6238Code(Base32Decode(key), DateTimeOffset.UtcNow);
    }

    private async Task AssertEveryCodeIsStoredForUserAsync(string email, IReadOnlyList<string> codes)
    {
        using var scope = _factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync(email);
        Assert.NotNull(user);
        Assert.Equal(codes.Count, await userManager.CountRecoveryCodesAsync(user));

        foreach (var code in codes)
        {
            Assert.True((await userManager.RedeemTwoFactorRecoveryCodeAsync(user, code)).Succeeded);
        }
    }

    /// <summary>
    /// The time-based one-time password an authenticator app shows: HMAC-SHA1 over the 30-second time step,
    /// truncated to six digits, as Identity's authenticator token provider expects.
    /// </summary>
    private static string Rfc6238Code(byte[] key, DateTimeOffset now)
    {
        var counter = new byte[sizeof(long)];
        BinaryPrimitives.WriteInt64BigEndian(counter, now.ToUnixTimeSeconds() / 30);
        var hash = HMACSHA1.HashData(key, counter);
        var offset = hash[^1] & 0x0F;
        var binaryCode = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(offset, sizeof(int))) & 0x7FFFFFFF;
        return (binaryCode % 1_000_000).ToString("D6");
    }

    private static byte[] Base32Decode(string encoded)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var output = new List<byte>();
        int buffer = 0;
        int bitsInBuffer = 0;
        foreach (var character in encoded.TrimEnd('=').ToUpperInvariant())
        {
            buffer = (buffer << 5) | alphabet.IndexOf(character);
            bitsInBuffer += 5;
            if (bitsInBuffer >= 8)
            {
                bitsInBuffer -= 8;
                output.Add((byte)(buffer >> bitsInBuffer));
                buffer &= (1 << bitsInBuffer) - 1;
            }
        }

        return output.ToArray();
    }
}
