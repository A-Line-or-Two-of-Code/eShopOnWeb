using System;

namespace Microsoft.eShopWeb.ApplicationCore.Exceptions;

/// <summary>
/// The database cannot commit several saves together, so work that needs that was refused
/// before it wrote anything.
/// </summary>
public class TransactionsNotSupportedException : NotSupportedException
{
    public TransactionsNotSupportedException(string message) : base(message)
    {
    }
}
