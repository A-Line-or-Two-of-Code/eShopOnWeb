using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.ApplicationCore.Specifications;

namespace Microsoft.eShopWeb.Infrastructure.Data;

public class EfBuyerBasketStore : IBuyerBasketStore
{
    private readonly CatalogContext _context;
    private readonly EfRepository<Basket> _baskets;
    private readonly IDuplicateKeyDetector _duplicateKeyDetector;

    public EfBuyerBasketStore(CatalogContext context, IDuplicateKeyDetector duplicateKeyDetector)
    {
        _context = context;
        _baskets = new EfRepository<Basket>(context);
        _duplicateKeyDetector = duplicateKeyDetector;
    }

    public async Task<Basket> GetOrAddAsync(string buyerId, CancellationToken cancellationToken = default)
    {
        var buyerBasket = new BasketWithItemsSpecification(buyerId);
        var existing = await _baskets.FirstOrDefaultAsync(buyerBasket, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var basket = new Basket(buyerId);
        try
        {
            return await _baskets.AddAsync(basket, cancellationToken);
        }
        catch (DbUpdateException exception) when (_duplicateKeyDetector.IsDuplicateKey(exception))
        {
            // The unique index on BuyerId rejected the insert, so another request created this
            // buyer's basket after our read. EF keeps the rejected basket tracked as Added, and a
            // later save in this request would try the insert again, so stop tracking it.
            _context.Entry(basket).State = EntityState.Detached;

            // Read once only: if checkout already deleted the winner's basket, the original
            // failure is reported rather than looping.
            var winner = await _baskets.FirstOrDefaultAsync(buyerBasket, cancellationToken);
            if (winner is null)
            {
                throw;
            }
            return winner;
        }
    }
}
