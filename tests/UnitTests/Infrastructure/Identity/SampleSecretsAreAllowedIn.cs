using Microsoft.eShopWeb.Infrastructure.Identity;
using Xunit;

namespace Microsoft.eShopWeb.UnitTests.Infrastructure.Identity;

public class SampleSecretsAreAllowedIn
{
    [Fact]
    public void ReturnsTrueGivenDevelopment()
    {
        Assert.True(SampleSecrets.AreAllowedIn("Development"));
    }

    [Theory]
    [InlineData("Docker")]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("")]
    [InlineData("development")]
    public void ReturnsFalseGivenAnyOtherEnvironment(string environmentName)
    {
        Assert.False(SampleSecrets.AreAllowedIn(environmentName));
    }
}
