using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Microsoft.eShopWeb.Web.Configuration;

//TODO : replace IMemoryCache with a distributed cache if you are in multi-host scenario
public class RevokeAuthenticationEvents : CookieAuthenticationEvents
{
    private readonly IMemoryCache _cache;
    private readonly ILogger _logger;
    private readonly IHostEnvironment _environment;
    private readonly UserManager<ApplicationUser> _userManager;

    public RevokeAuthenticationEvents(
        IMemoryCache cache,
        ILogger<RevokeAuthenticationEvents> logger,
        IHostEnvironment environment,
        UserManager<ApplicationUser> userManager)
    {
        _cache = cache;
        _logger = logger;
        _environment = environment;
        _userManager = userManager;
    }

    public override async Task ValidatePrincipal(CookieValidatePrincipalContext context)
    {
        var userId = context.Principal?.Claims.First(c => c.Type == ClaimTypes.Name);
        var identityKey = context.Request.Cookies[ConfigureCookieSettings.IdentifierCookieName];

        if (_cache.TryGetValue($"{userId?.Value}:{identityKey}", out var revokeKeys))
        {
            _logger.LogDebug($"Access has been revoked for: {userId?.Value}.");
            await RejectAsync(context);
            return;
        }

        if (context.Principal is not null
            && await SampleAccountSessions.IsCookieRefusedAsync(context.Principal, _environment.EnvironmentName, _userManager))
        {
            _logger.LogInformation("Refused a sample account session issued before its published password was removed.");
            await RejectAsync(context);
        }
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }
}
