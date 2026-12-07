using System.Collections.Generic;
using System.Linq;
using Ardalis.GuardClauses;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;

namespace Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;

public class Basket : BaseEntity, IAggregateRoot
{
    public string BuyerId { get; private set; }
    private readonly List<BasketItem> _items = new List<BasketItem>();
    public IReadOnlyCollection<BasketItem> Items => _items.AsReadOnly();

    public int TotalItems => _items.Sum(i => i.Quantity);


    public Basket(string buyerId)
    {
        BuyerId = buyerId;
    }

    public void AddItem(int catalogItemId, decimal unitPrice, int quantity = 1)
    {
        if (!Items.Any(i => i.CatalogItemId == catalogItemId))
        {
            _items.Add(new BasketItem(catalogItemId, quantity, unitPrice));
            return;
        }
        var existingItem = Items.First(i => i.CatalogItemId == catalogItemId);
        existingItem.AddQuantity(quantity);
    }

    public void RemoveEmptyItems()
    {
        _items.RemoveAll(i => i.Quantity == 0);
    }

    /// <summary>
    /// Tells whether this basket's lines differ from the lines a buyer reviewed, given as line id
    /// to quantity. They match only when both name the same lines with the same quantities, so a
    /// changed quantity, a line added or removed since review, or an id of no line here all differ.
    /// </summary>
    public bool HasLinesOtherThan(IReadOnlyDictionary<string, int> reviewedQuantities)
    {
        return reviewedQuantities.Count != _items.Count
            || _items.Any(item => !reviewedQuantities.TryGetValue(item.Id.ToString(), out var reviewedQuantity)
                || reviewedQuantity != item.Quantity);
    }

    public void SetNewBuyerId(string buyerId)
    {
        BuyerId = buyerId;
    }
}
