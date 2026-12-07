using System.Threading;
using System.Threading.Tasks;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;

namespace Microsoft.eShopWeb.ApplicationCore.Interfaces;

public interface IBuyerBasketStore
{
    /// <summary>
    /// Returns the buyer's basket with its items, creating an empty one when the buyer has none.
    /// When another request creates the buyer's basket at the same moment, both get that one basket.
    /// </summary>
    Task<Basket> GetOrAddAsync(string buyerId, CancellationToken cancellationToken = default);
}
