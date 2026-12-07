using System.IdentityModel.Tokens.Jwt;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.eShopWeb.ApplicationCore.Constants;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Microsoft.eShopWeb.FunctionalTests.Web;

/// <summary>
/// Web issues the tokens that the admin page sends to PublicApi, so Web must sign with the configured key.
/// PublicApi's side of the same key is checked in PublicApiIntegrationTests: the two hosts cannot start in
/// one test process, because PublicApi's endpoint scan fails on an assembly that the Web host loads.
/// </summary>
[Collection("Sequential")]
public class WebIssuedTokenWithConfiguredKeyTest
{
    private const string ConfiguredSigningKey = "web-issued-token-test-key-0123456789abcdef";

    [Fact]
    public async Task WebSignsAdminTokenWithTheConfiguredKey()
    {
        var token = await IssueAdminTokenFromWebAsync();

        var principal = new JwtSecurityTokenHandler().ValidateToken(
            token, ValidationParametersFor(Encoding.UTF8.GetBytes(ConfiguredSigningKey)), out _);

        Assert.True(principal.IsInRole(BlazorShared.Authorization.Constants.Roles.ADMINISTRATORS));
    }

    [Fact]
    public async Task WebAdminTokenFailsValidationWithTheSampleKeyWhenAKeyIsConfigured()
    {
        var token = await IssueAdminTokenFromWebAsync();

        Assert.ThrowsAny<SecurityTokenException>(() => new JwtSecurityTokenHandler().ValidateToken(
            token, ValidationParametersFor(Encoding.ASCII.GetBytes(AuthorizationConstants.JWT_SECRET_KEY)), out _));
    }

    private static async Task<string> IssueAdminTokenFromWebAsync()
    {
        using var web = new TestApplication().WithWebHostBuilder(builder =>
            builder.UseSetting(JwtSigningKey.ConfigurationKey, ConfiguredSigningKey));
        using var scope = web.Services.CreateScope();
        var tokenClaimsService = scope.ServiceProvider.GetRequiredService<ITokenClaimsService>();
        return await tokenClaimsService.GetTokenAsync("admin@microsoft.com");
    }

    // The same validation settings that PublicApi's JWT bearer handler uses.
    private static TokenValidationParameters ValidationParametersFor(byte[] key) => new()
    {
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(key),
        ValidateIssuer = false,
        ValidateAudience = false
    };
}
