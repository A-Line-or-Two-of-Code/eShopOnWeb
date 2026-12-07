using System.Threading.Tasks;
using Microsoft.AspNetCore.Identity;

namespace Microsoft.eShopWeb.Infrastructure.Identity;

/// <summary>
/// Stops anyone creating a user with a published sample user name outside Development, for example through public
/// registration. Updates to a sample row that is already stored still pass, so startup can disable its password.
/// </summary>
public sealed class SampleUserNameValidator : IUserValidator<ApplicationUser>
{
    public const string ReservedUserNameErrorCode = "ReservedSampleUserName";

    private readonly string _environmentName;

    public SampleUserNameValidator(string environmentName)
    {
        _environmentName = environmentName;
    }

    public async Task<IdentityResult> ValidateAsync(UserManager<ApplicationUser> manager, ApplicationUser user)
    {
        var userName = await manager.GetUserNameAsync(user);
        if (userName is null || !SampleAccounts.IsReservedIn(userName, _environmentName))
        {
            return IdentityResult.Success;
        }

        var storedUser = await manager.FindByNameAsync(userName);
        if (storedUser is not null && await manager.GetUserIdAsync(storedUser) == await manager.GetUserIdAsync(user))
        {
            return IdentityResult.Success;
        }

        return IdentityResult.Failed(new IdentityError
        {
            Code = ReservedUserNameErrorCode,
            Description = $"The user name '{userName}' is reserved for the published sample account."
        });
    }
}
