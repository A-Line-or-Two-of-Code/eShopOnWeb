using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;

namespace Microsoft.eShopWeb.ApplicationCore.Interfaces;

public interface ICheckoutService
{
    /// <summary>
    /// Places an order for the basket and removes it, provided the posted line ids and quantities
    /// are exactly the basket's lines once checkout has locked it. Otherwise nothing is saved and
    /// <see cref="Exceptions.ReviewedQuantitiesChangedException"/> is thrown.
    /// </summary>
    Task CheckoutAsync(int basketId,
        Dictionary<string, int> quantities,
        Address shipToAddress,
        CancellationToken cancellationToken = default);
}
