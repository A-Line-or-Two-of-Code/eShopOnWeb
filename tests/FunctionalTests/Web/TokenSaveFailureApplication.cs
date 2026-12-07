using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Microsoft.eShopWeb.FunctionalTests.Web;

/// <summary>
/// The web app with an Identity store that refuses every save carrying a new user token, such as an
/// authenticator key or recovery codes. Other saves, such as sign-in bookkeeping, still succeed.
/// </summary>
public class TokenSaveFailureApplication : TestApplication
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
            services.AddScoped<IUserStore<ApplicationUser>>(serviceProvider =>
                new TokenSaveFailingUserStore(serviceProvider.GetRequiredService<AppIdentityDbContext>())));
    }

    private sealed class TokenSaveFailingUserStore : UserStore<ApplicationUser, IdentityRole, AppIdentityDbContext>
    {
        public TokenSaveFailingUserStore(AppIdentityDbContext context)
            : base(context)
        {
        }

        public override Task<IdentityResult> UpdateAsync(ApplicationUser user, CancellationToken cancellationToken = default)
        {
            var stagesUserToken = Context.ChangeTracker.Entries<IdentityUserToken<string>>()
                .Any(entry => entry.State is EntityState.Added or EntityState.Modified);
            return stagesUserToken
                ? Task.FromResult(IdentityResult.Failed(ErrorDescriber.ConcurrencyFailure()))
                : base.UpdateAsync(user, cancellationToken);
        }
    }
}
