using System.IdentityModel.Tokens.Jwt;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Microsoft.eShopWeb.FunctionalTests.Web;

/// <summary>
/// Web issues the tokens the admin page sends to PublicApi, and PublicApi refuses a sample account's token whose
/// security stamp hash is not current. So Web's own token service must carry the hash of the stored stamp, and never
/// the raw stamp, which anyone holding the token can read.
/// </summary>
[Collection("Sequential")]
public class WebIssuedTokenSecurityStampTest
{
    [Fact]
    public async Task WebTokenCarriesTheHashOfTheStoredStampAndNotTheStampItself()
    {
        using var web = new TestApplication();
        using var scope = web.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = await userManager.FindByNameAsync(SampleAccounts.AdminUserName);
        Assert.NotNull(admin);
        var storedStamp = await userManager.GetSecurityStampAsync(admin);

        var token = await scope.ServiceProvider.GetRequiredService<ITokenClaimsService>()
            .GetTokenAsync(SampleAccounts.AdminUserName);

        var claims = new JwtSecurityTokenHandler().ReadJwtToken(token).Claims;
        Assert.Contains(claims, claim => claim.Type == SampleAccountSessions.TokenStampClaimType
            && claim.Value == SampleAccountSessions.TokenStampOf(storedStamp));
        Assert.DoesNotContain(storedStamp, Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(token.Split('.')[1])));
    }
}
