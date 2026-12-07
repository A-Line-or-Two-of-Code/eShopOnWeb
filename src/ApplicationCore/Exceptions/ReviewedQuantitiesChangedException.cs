using System;

namespace Microsoft.eShopWeb.ApplicationCore.Exceptions;

/// <summary>
/// Thrown when the basket lines a buyer reviewed no longer match the basket at checkout, so the
/// buyer must review the basket again before it can be ordered.
/// </summary>
public class ReviewedQuantitiesChangedException : Exception
{
    public ReviewedQuantitiesChangedException(int basketId)
        : base($"Basket {basketId} changed after the buyer reviewed it.")
    {
    }

    public ReviewedQuantitiesChangedException()
        : base("The basket changed after the buyer reviewed it.")
    {
    }

    public ReviewedQuantitiesChangedException(string message) : base(message)
    {
    }

    public ReviewedQuantitiesChangedException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
