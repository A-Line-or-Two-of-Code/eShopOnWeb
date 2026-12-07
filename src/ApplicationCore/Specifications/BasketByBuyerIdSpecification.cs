using Ardalis.Specification;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;

namespace Microsoft.eShopWeb.ApplicationCore.Specifications;

/// <summary>
/// A buyer's basket without its lines, for a write that only needs the basket row.
/// </summary>
public sealed class BasketByBuyerIdSpecification : Specification<Basket>, ISingleResultSpecification
{
    public BasketByBuyerIdSpecification(string buyerId)
    {
        Query.Where(b => b.BuyerId == buyerId);
    }
}
