using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ardalis.Result;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.ApplicationCore.Exceptions;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.ApplicationCore.Specifications;

namespace Microsoft.eShopWeb.ApplicationCore.Services;

public class BasketService : IBasketService
{
    private readonly IRepository<Basket> _basketRepository;
    private readonly IAppLogger<BasketService> _logger;
    private readonly IUnitOfWork _unitOfWork;

    public BasketService(IRepository<Basket> basketRepository,
        IAppLogger<BasketService> logger,
        IUnitOfWork unitOfWork)
    {
        _basketRepository = basketRepository;
        _logger = logger;
        _unitOfWork = unitOfWork;
    }

    public async Task<Basket> AddItemToBasket(string username, int catalogItemId, decimal price, int quantity = 1)
    {
        var basketSpec = new BasketWithItemsSpecification(username);
        var basket = await _basketRepository.FirstOrDefaultAsync(basketSpec);

        if (basket == null)
        {
            basket = new Basket(username);
            await _basketRepository.AddAsync(basket);
        }

        basket.AddItem(catalogItemId, price, quantity);

        await _basketRepository.UpdateAsync(basket);
        return basket;
    }

    public async Task DeleteBasketAsync(int basketId)
    {
        var basket = await _basketRepository.GetByIdAsync(basketId);
        if (basket is null)
        {
            throw new BasketNotFoundException(basketId);
        }
        await _basketRepository.DeleteAsync(basket);
    }

    public async Task<Result<Basket>> SetQuantities(int basketId, Dictionary<string, int> quantities)
    {
        var basketSpec = new BasketWithItemsSpecification(basketId);
        var basket = await _basketRepository.FirstOrDefaultAsync(basketSpec);
        if (basket == null) return Result<Basket>.NotFound();

        foreach (var item in basket.Items)
        {
            if (quantities.TryGetValue(item.Id.ToString(), out var quantity))
            {
                if (_logger != null) _logger.LogInformation($"Updating quantity of item ID:{item.Id} to {quantity}.");
                item.SetQuantity(quantity);
            }
        }
        basket.RemoveEmptyItems();
        await _basketRepository.UpdateAsync(basket);
        return basket;
    }

    /// <summary>
    /// Moves the anonymous basket's lines into the user's basket. Every save runs in one
    /// transaction, so a failure at any step leaves both baskets as they were and a later
    /// sign-in can move the lines again without adding them twice.
    /// </summary>
    public async Task TransferBasketAsync(string anonymousId, string userName)
    {
        await _unitOfWork.ExecuteInTransactionAsync(
            token => MoveAnonymousBasketLinesAsync(anonymousId, userName, token));
    }

    /// <summary>
    /// The anonymous basket row is written before its lines are read, as checkout does. That
    /// write locks the row until commit, and every basket edit also writes that row, so a line
    /// another request adds or changes is either read here and moved as committed, or its save
    /// waits and then fails on the deleted basket. The row is loaded without its lines for the
    /// lock, because writing loaded lines would save their values from before the lock.
    /// </summary>
    /// <returns>Whether an anonymous basket was found and moved.</returns>
    private async Task<bool> MoveAnonymousBasketLinesAsync(string anonymousId, string userName,
        CancellationToken cancellationToken)
    {
        var anonymousBasketRow = await _basketRepository.FirstOrDefaultAsync(
            new BasketByBuyerIdSpecification(anonymousId), cancellationToken);
        if (anonymousBasketRow == null) return false;
        await _basketRepository.UpdateAsync(anonymousBasketRow, cancellationToken);
        var anonymousBasket = await _basketRepository.FirstOrDefaultAsync(
            new BasketWithItemsSpecification(anonymousId), cancellationToken);
        if (anonymousBasket == null) return false;

        var userBasketSpec = new BasketWithItemsSpecification(userName);
        var userBasket = await _basketRepository.FirstOrDefaultAsync(userBasketSpec, cancellationToken);
        if (userBasket == null)
        {
            userBasket = new Basket(userName);
            await _basketRepository.AddAsync(userBasket, cancellationToken);
        }
        foreach (var item in anonymousBasket.Items)
        {
            userBasket.AddItem(item.CatalogItemId, item.UnitPrice, item.Quantity);
        }
        await _basketRepository.UpdateAsync(userBasket, cancellationToken);
        await _basketRepository.DeleteAsync(anonymousBasket, cancellationToken);
        return true;
    }
}
