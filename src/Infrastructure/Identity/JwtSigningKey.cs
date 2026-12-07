using System;
using System.Text;
using Microsoft.eShopWeb.ApplicationCore.Constants;

namespace Microsoft.eShopWeb.Infrastructure.Identity;

/// <summary>
/// The key that signs and validates the API's JWTs. Web issues tokens and PublicApi validates them,
/// so both hosts must resolve the same key.
/// </summary>
public sealed class JwtSigningKey
{
    public const string ConfigurationKey = "Authentication:JwtSigningKey";

    // HMAC-SHA256 needs a key of at least 256 bits.
    public const int MinimumLengthInBytes = 32;

    private const string SampleKeyEnvironment = "Development";

    public JwtSigningKey(byte[] value)
    {
        Value = value;
    }

    public byte[] Value { get; }

    /// <summary>
    /// Returns the configured key. The sample key in <see cref="AuthorizationConstants.JWT_SECRET_KEY"/> is
    /// published in source, so anyone could forge tokens with it: it is used only in Development when no key is
    /// configured, and it is refused as a configured value.
    /// </summary>
    public static byte[] Resolve(string? configuredKey, string environmentName)
    {
        if (string.IsNullOrEmpty(configuredKey))
        {
            if (environmentName == SampleKeyEnvironment)
            {
                return Encoding.ASCII.GetBytes(AuthorizationConstants.JWT_SECRET_KEY);
            }

            throw new InvalidOperationException(
                $"'{ConfigurationKey}' must be configured outside the {SampleKeyEnvironment} environment.");
        }

        if (configuredKey == AuthorizationConstants.JWT_SECRET_KEY)
        {
            throw new InvalidOperationException(
                $"'{ConfigurationKey}' must not be the sample key published in the source code.");
        }

        var key = Encoding.UTF8.GetBytes(configuredKey);
        if (key.Length < MinimumLengthInBytes)
        {
            throw new InvalidOperationException(
                $"'{ConfigurationKey}' must be at least {MinimumLengthInBytes} bytes long.");
        }

        return key;
    }
}
