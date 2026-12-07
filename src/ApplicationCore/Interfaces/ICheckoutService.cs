using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;

namespace Microsoft.eShopWeb.ApplicationCore.Interfaces;

public interface ICheckoutService
{
    /// <summary>
    /// Applies the posted quantities to the basket, places an order for it and removes the basket.
    /// </summary>
    Task CheckoutAsync(int basketId,
        Dictionary<string, int> quantities,
        Address shipToAddress,
        CancellationToken cancellationToken = default);
}
