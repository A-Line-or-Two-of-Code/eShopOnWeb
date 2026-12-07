using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.eShopWeb.Web.Configuration;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace Microsoft.eShopWeb.UnitTests.Web.Configuration;

public class RevokeAuthenticationEventsValidatePrincipal : IDisposable
{
    private const string StaleStamp = "stamp-before-the-password-was-removed";

    private readonly ServiceProvider _services;
    private readonly IServiceScope _scope;
    private readonly UserManager<ApplicationUser> _userManager;

    public RevokeAuthenticationEventsValidatePrincipal()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddMemoryCache();
        services.AddAuthentication().AddCookie();
        services.AddDbContext<AppIdentityDbContext>(options =>
            options.UseInMemoryDatabase($"RevokeAuthenticationEventsIdentity-{Guid.NewGuid()}"));
        services.AddIdentityCore<ApplicationUser>().AddEntityFrameworkStores<AppIdentityDbContext>();
        _services = services.BuildServiceProvider();
        _scope = _services.CreateScope();
        _userManager = _scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    }

    [Fact]
    public async Task RejectsSampleAdminSessionWithStaleStampInProduction()
    {
        await CreateSampleAdminAsync();

        var context = await ValidateAsync("Production", StaleStamp);

        Assert.Null(context.Principal);
    }

    [Fact]
    public async Task RejectsSampleAdminSessionWithoutStampInProduction()
    {
        await CreateSampleAdminAsync();

        var context = await ValidateAsync("Production", presentedStamp: null);

        Assert.Null(context.Principal);
    }

    [Fact]
    public async Task KeepsSampleAdminSessionWithCurrentStampInProduction()
    {
        var admin = await CreateSampleAdminAsync();

        var context = await ValidateAsync("Production", await _userManager.GetSecurityStampAsync(admin));

        Assert.NotNull(context.Principal);
    }

    [Fact]
    public async Task KeepsSampleAdminSessionWithStaleStampInDevelopment()
    {
        await CreateSampleAdminAsync();

        var context = await ValidateAsync("Development", StaleStamp);

        Assert.NotNull(context.Principal);
    }

    public void Dispose()
    {
        _scope.Dispose();
        _services.Dispose();
    }

    private async Task<ApplicationUser> CreateSampleAdminAsync()
    {
        var admin = new ApplicationUser { UserName = SampleAccounts.AdminUserName, Email = SampleAccounts.AdminUserName };
        var result = await _userManager.CreateAsync(admin);
        Assert.True(result.Succeeded);
        return admin;
    }

    private async Task<CookieValidatePrincipalContext> ValidateAsync(string environmentName, string? presentedStamp)
    {
        var claims = new List<Claim> { new(ClaimTypes.Name, SampleAccounts.AdminUserName) };
        if (presentedStamp is not null)
        {
            claims.Add(new Claim(SampleAccountSessions.SecurityStampClaimType, presentedStamp));
        }

        var scheme = new AuthenticationScheme(
            CookieAuthenticationDefaults.AuthenticationScheme, displayName: null, typeof(CookieAuthenticationHandler));
        var ticket = new AuthenticationTicket(
            new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)),
            CookieAuthenticationDefaults.AuthenticationScheme);
        var httpContext = new DefaultHttpContext { RequestServices = _scope.ServiceProvider };
        var context = new CookieValidatePrincipalContext(httpContext, scheme, new CookieAuthenticationOptions(), ticket);

        var events = new RevokeAuthenticationEvents(
            _scope.ServiceProvider.GetRequiredService<IMemoryCache>(),
            _scope.ServiceProvider.GetRequiredService<ILogger<RevokeAuthenticationEvents>>(),
            Mock.Of<IHostEnvironment>(environment => environment.EnvironmentName == environmentName),
            _userManager);
        await events.ValidatePrincipal(context);
        return context;
    }
}
