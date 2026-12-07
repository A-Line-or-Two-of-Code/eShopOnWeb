using Microsoft.eShopWeb.ApplicationCore.Constants;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Xunit;

namespace Microsoft.eShopWeb.UnitTests.Infrastructure.Identity;

public class AdministratorProvisioningResolve
{
    private const string OperatorEmail = "operator@example.com";
    private const string OperatorPassword = "Operator-Chosen-Passw0rd!";

    [Fact]
    public void ThrowsWithoutThePasswordGivenTheSamplePassword()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => AdministratorProvisioning.Resolve(OperatorEmail, AuthorizationConstants.DEFAULT_PASSWORD));

        Assert.Contains(AdministratorProvisioning.PasswordKey, exception.Message);
        Assert.DoesNotContain(AuthorizationConstants.DEFAULT_PASSWORD, exception.Message);
    }

    [Theory]
    [InlineData("admin@microsoft.com")]
    [InlineData("Demouser@Microsoft.com")]
    public void ThrowsNamingEmailKeyGivenASampleUserName(string email)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => AdministratorProvisioning.Resolve(email, OperatorPassword));

        Assert.Contains(AdministratorProvisioning.EmailKey, exception.Message);
        Assert.DoesNotContain(OperatorPassword, exception.Message);
    }

    [Fact]
    public void ThrowsNamingPasswordKeyGivenEmailWithoutPassword()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => AdministratorProvisioning.Resolve(OperatorEmail, null));

        Assert.Contains(AdministratorProvisioning.PasswordKey, exception.Message);
    }

    [Fact]
    public void ThrowsNamingEmailKeyGivenPasswordWithEmptyEmail()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => AdministratorProvisioning.Resolve("", OperatorPassword));

        Assert.Contains(AdministratorProvisioning.EmailKey, exception.Message);
        Assert.DoesNotContain(OperatorPassword, exception.Message);
    }

    [Fact]
    public void ReturnsNullGivenNeitherSetting()
    {
        Assert.Null(AdministratorProvisioning.Resolve(null, null));
    }

    [Fact]
    public void ReturnsNullGivenBothSettingsEmpty()
    {
        Assert.Null(AdministratorProvisioning.Resolve("", ""));
    }

    [Fact]
    public void ExposesTheConfiguredEmailAndPassword()
    {
        var administrator = AdministratorProvisioning.Resolve(OperatorEmail, OperatorPassword);

        Assert.NotNull(administrator);
        Assert.Equal(OperatorEmail, administrator.Email);
        Assert.Equal(OperatorPassword, administrator.Password);
    }

    [Fact]
    public void ToStringDoesNotContainThePassword()
    {
        var administrator = AdministratorProvisioning.Resolve(OperatorEmail, OperatorPassword);

        Assert.NotNull(administrator);
        Assert.DoesNotContain(OperatorPassword, administrator.ToString());
    }
}
