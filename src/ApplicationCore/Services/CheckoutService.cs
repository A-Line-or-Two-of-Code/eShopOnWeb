using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Ardalis.Result;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.ApplicationCore.Exceptions;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;

namespace Microsoft.eShopWeb.ApplicationCore.Services;

public class CheckoutService : ICheckoutService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IOrderService _orderService;
    private readonly IBasketService _basketService;

    public CheckoutService(IUnitOfWork unitOfWork, IOrderService orderService, IBasketService basketService)
    {
        _unitOfWork = unitOfWork;
        _orderService = orderService;
        _basketService = basketService;
    }

    public async Task CheckoutAsync(int basketId,
        Dictionary<string, int> quantities,
        Address shipToAddress,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EmptyBasketOnCheckoutException? emptyBasket;
        try
        {
            emptyBasket = await _unitOfWork.ExecuteInTransactionAsync(
                _ => PlaceOrderAsync(basketId, quantities, shipToAddress),
                cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // A zero-row update or delete means another request changed or removed this basket or
            // one of its lines, for example by checking it out. Nothing from this attempt commits.
            throw new BasketNotFoundException(basketId);
        }

        if (emptyBasket is not null)
        {
            ExceptionDispatchInfo.Throw(emptyBasket);
        }
    }

    /// <summary>
    /// The quantity save comes first because it writes the basket row, which locks it until
    /// commit: the order is then built from every item committed before the lock. An item added
    /// after it waits until checkout commits, then either fails or lands in a new basket,
    /// instead of being deleted with this one.
    /// </summary>
    private async Task<EmptyBasketOnCheckoutException?> PlaceOrderAsync(int basketId,
        Dictionary<string, int> quantities,
        Address shipToAddress)
    {
        var quantitiesResult = await _basketService.SetQuantities(basketId, quantities);
        if (quantitiesResult.Status == ResultStatus.NotFound)
        {
            throw new BasketNotFoundException(basketId);
        }

        try
        {
            await _orderService.CreateOrderAsync(basketId, shipToAddress);
        }
        catch (EmptyBasketOnCheckoutException exception)
        {
            // Returned rather than thrown so the quantity change still commits, as it did
            // before checkout ran in a transaction; the caller rethrows it after the commit.
            return exception;
        }

        await _basketService.DeleteBasketAsync(basketId);
        return null;
    }
}
