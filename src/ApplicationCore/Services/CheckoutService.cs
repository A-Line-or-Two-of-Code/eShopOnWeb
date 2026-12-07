using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Ardalis.Result;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.ApplicationCore.Exceptions;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.ApplicationCore.Specifications;

namespace Microsoft.eShopWeb.ApplicationCore.Services;

public class CheckoutService : ICheckoutService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRepository<Basket> _basketRepository;
    private readonly IOrderService _orderService;
    private readonly IBasketService _basketService;

    public CheckoutService(IUnitOfWork unitOfWork,
        IRepository<Basket> basketRepository,
        IOrderService orderService,
        IBasketService basketService)
    {
        _unitOfWork = unitOfWork;
        _basketRepository = basketRepository;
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
                token => PlaceOrderAsync(basketId, quantities, shipToAddress, token),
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
    /// The basket row is written before its lines are read. That write locks the row until
    /// commit, and every basket edit also writes that row, so the comparison with the reviewed
    /// lines and the order both use the lines as they stand once no other request can change
    /// them. An edit made after the lock waits until checkout commits, then either fails or lands
    /// in a new basket, instead of being deleted with this one. When the locked lines differ from
    /// the reviewed ones, the throw rolls back the lock write and nothing else has been written.
    /// </summary>
    private async Task<EmptyBasketOnCheckoutException?> PlaceOrderAsync(int basketId,
        Dictionary<string, int> quantities,
        Address shipToAddress,
        CancellationToken cancellationToken)
    {
        var basket = await _basketRepository.GetByIdAsync(basketId, cancellationToken)
            ?? throw new BasketNotFoundException(basketId);
        await _basketRepository.UpdateAsync(basket, cancellationToken);

        var lockedBasket = await _basketRepository.FirstOrDefaultAsync(
                new BasketWithItemsSpecification(basketId), cancellationToken)
            ?? throw new BasketNotFoundException(basketId);
        if (lockedBasket.HasLinesOtherThan(quantities))
        {
            throw new ReviewedQuantitiesChangedException(basketId);
        }

        // The posted quantities now equal the stored ones; this save still removes any stored
        // zero-quantity line, so a basket holding only such lines reports empty below.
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
