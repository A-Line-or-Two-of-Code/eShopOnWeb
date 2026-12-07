using System;
using Microsoft.eShopWeb.ApplicationCore.Constants;

namespace Microsoft.eShopWeb.Infrastructure.Identity;

/// <summary>
/// The administrator account an operator supplies through private configuration, so deployed hosts do not
/// depend on the published sample administrator.
/// </summary>
/// <remarks>
/// This is a class rather than a record so that no generated <c>ToString</c> writes the password to a log.
/// </remarks>
public sealed class AdministratorProvisioning
{
    public const string EmailKey = "Identity:Administrator:Email";
    public const string PasswordKey = "Identity:Administrator:Password";

    private AdministratorProvisioning(string email, string password)
    {
        Email = email;
        Password = password;
    }

    public string Email { get; }

    public string Password { get; }

    /// <summary>
    /// Returns the configured administrator, or null when neither setting is configured. Throws when only one
    /// setting is configured, when the email is a published sample user name, or when the password is the
    /// published sample password. No message contains the password.
    /// </summary>
    public static AdministratorProvisioning? Resolve(string? email, string? password)
    {
        if (string.IsNullOrEmpty(email) && string.IsNullOrEmpty(password))
        {
            return null;
        }

        if (string.IsNullOrEmpty(email))
        {
            throw new InvalidOperationException($"'{EmailKey}' must be configured when '{PasswordKey}' is.");
        }

        if (string.IsNullOrEmpty(password))
        {
            throw new InvalidOperationException($"'{PasswordKey}' must be configured when '{EmailKey}' is.");
        }

        if (SampleAccounts.IsSampleUserName(email))
        {
            throw new InvalidOperationException(
                $"'{EmailKey}' must not be a sample user name published in the source code.");
        }

        if (password == AuthorizationConstants.DEFAULT_PASSWORD)
        {
            throw new InvalidOperationException(
                $"'{PasswordKey}' must not be the sample password published in the source code.");
        }

        return new AdministratorProvisioning(email, password);
    }
}
