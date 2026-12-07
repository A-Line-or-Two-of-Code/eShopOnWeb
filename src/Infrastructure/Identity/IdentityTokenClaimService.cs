using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.IdentityModel.Tokens;

namespace Microsoft.eShopWeb.Infrastructure.Identity;

public class IdentityTokenClaimService : ITokenClaimsService
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly JwtSigningKey _signingKey;

    public IdentityTokenClaimService(UserManager<ApplicationUser> userManager, JwtSigningKey signingKey)
    {
        _userManager = userManager;
        _signingKey = signingKey;
    }

    public async Task<string> GetTokenAsync(string userName)
    {
        var tokenHandler = new JwtSecurityTokenHandler();
        var key = _signingKey.Value;
        var user = await _userManager.FindByNameAsync(userName)
            ?? throw new ArgumentNullException(nameof(userName), $"No user named '{userName}' exists.");
        var roles = await _userManager.GetRolesAsync(user);
        var claims = new List<Claim>
        {
            // The stored name, not the requested one: a database lookup can match a name written differently, and
            // the API's sample-account check reads this claim.
            new Claim(ClaimTypes.Name, user.UserName ?? userName),
            // Lets the API refuse a sample account's tokens issued before its published password was removed.
            new Claim(SampleAccountSessions.TokenStampClaimType,
                SampleAccountSessions.TokenStampOf(await _userManager.GetSecurityStampAsync(user)))
        };

        foreach (var role in roles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims.ToArray()),
            Expires = DateTime.UtcNow.AddDays(7),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256Signature)
        };
        var token = tokenHandler.CreateToken(tokenDescriptor);
        return tokenHandler.WriteToken(token);
    }
}
