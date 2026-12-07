using Microsoft.eShopWeb.Infrastructure.Identity;
using Xunit;

namespace Microsoft.eShopWeb.UnitTests.Infrastructure.Identity;

public class SampleAccountsRules
{
    [Fact]
    public void IsReservedGivenUpperCaseAdminNameInProduction()
    {
        Assert.True(SampleAccounts.IsReservedIn("ADMIN@MICROSOFT.COM", "Production"));
    }

    [Fact]
    public void IsReservedGivenAdminNameWithTrailingSpacesInProduction()
    {
        Assert.True(SampleAccounts.IsReservedIn("admin@microsoft.com  ", "Production"));
    }

    [Fact]
    public void IsReservedGivenDemoUserNameInDocker()
    {
        Assert.True(SampleAccounts.IsReservedIn("demouser@microsoft.com", "Docker"));
    }

    [Fact]
    public void IsNotReservedGivenAdminNameInDevelopment()
    {
        Assert.False(SampleAccounts.IsReservedIn("admin@microsoft.com", "Development"));
    }

    [Fact]
    public void IsNotReservedGivenOtherNameInProduction()
    {
        Assert.False(SampleAccounts.IsReservedIn("someone@example.com", "Production"));
    }

    [Fact]
    public void IsNotReservedGivenNoNameInProduction()
    {
        Assert.False(SampleAccounts.IsReservedIn(null, "Production"));
    }

    [Fact]
    public void IsCurrentSessionGivenMatchingStamps()
    {
        Assert.True(SampleAccounts.IsCurrentSession("a", "a"));
    }

    [Theory]
    [InlineData("a", "b")]
    [InlineData(null, "a")]
    [InlineData("a", null)]
    public void IsNotCurrentSessionGivenDifferentOrMissingStamps(string? presentedStamp, string? storedStamp)
    {
        Assert.False(SampleAccounts.IsCurrentSession(presentedStamp, storedStamp));
    }
}
