using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;
using Microsoft.eShopWeb.ApplicationCore.Constants;

namespace Microsoft.eShopWeb.Infrastructure.Identity;

/// <summary>
/// Stops a sample account outside Development from getting the published password back, for example through the
/// change-password page, after startup removed it.
/// </summary>
public sealed class SampleAccountPasswordValidator : IPasswordValidator<ApplicationUser>
{
    public const string PublishedPasswordErrorCode = "PublishedSamplePassword";

    private readonly string _environmentName;

    public SampleAccountPasswordValidator(string environmentName)
    {
        _environmentName = environmentName;
    }

    public async Task<IdentityResult> ValidateAsync(
        UserManager<ApplicationUser> manager, ApplicationUser user, string? password)
    {
        if (password != AuthorizationConstants.DEFAULT_PASSWORD
            || !SampleAccounts.IsReservedIn(await manager.GetUserNameAsync(user), _environmentName))
        {
            return IdentityResult.Success;
        }

        return IdentityResult.Failed(new IdentityError
        {
            Code = PublishedPasswordErrorCode,
            Description = "The sample accounts cannot use the password published in the source code."
        });
    }
}
