using System.Text;
using Microsoft.eShopWeb.ApplicationCore.Constants;
using Microsoft.eShopWeb.Infrastructure.Identity;
using Xunit;

namespace Microsoft.eShopWeb.UnitTests.Infrastructure.Identity;

public class JwtSigningKeyResolve
{
    private const string ThirtyTwoByteKey = "0123456789abcdef0123456789abcdef";

    [Fact]
    public void ThrowsGivenSampleKeyConfiguredInProduction()
    {
        Assert.Throws<InvalidOperationException>(
            () => JwtSigningKey.Resolve(AuthorizationConstants.JWT_SECRET_KEY, "Production"));
    }

    [Fact]
    public void ThrowsGivenNoKeyInDocker()
    {
        Assert.Throws<InvalidOperationException>(() => JwtSigningKey.Resolve(null, "Docker"));
    }

    [Fact]
    public void ThrowsGivenNoKeyInProduction()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => JwtSigningKey.Resolve(null, "Production"));

        Assert.Contains(JwtSigningKey.ConfigurationKey, exception.Message);
    }

    [Fact]
    public void ThrowsGivenThirtyOneByteKeyInProduction()
    {
        Assert.Throws<InvalidOperationException>(() => JwtSigningKey.Resolve(ThirtyTwoByteKey[1..], "Production"));
    }

    [Fact]
    public void ReturnsUtf8BytesGivenThirtyTwoByteKeyInProduction()
    {
        var result = JwtSigningKey.Resolve(ThirtyTwoByteKey, "Production");

        Assert.Equal(Encoding.UTF8.GetBytes(ThirtyTwoByteKey), result);
    }

    [Fact]
    public void ReturnsExactUtf8BytesGivenNonAsciiKey()
    {
        var key = "clé-secrète-ünïcödé-ключ-0123456789";

        var result = JwtSigningKey.Resolve(key, "Production");

        Assert.Equal(Encoding.UTF8.GetBytes(key), result);
    }

    [Fact]
    public void ReturnsSampleKeyGivenNoKeyInDevelopment()
    {
        var result = JwtSigningKey.Resolve(null, "Development");

        Assert.Equal(Encoding.ASCII.GetBytes(AuthorizationConstants.JWT_SECRET_KEY), result);
    }

    [Fact]
    public void ReturnsConfiguredKeyGivenKeyInDevelopment()
    {
        var result = JwtSigningKey.Resolve(ThirtyTwoByteKey, "Development");

        Assert.Equal(Encoding.UTF8.GetBytes(ThirtyTwoByteKey), result);
    }
}
