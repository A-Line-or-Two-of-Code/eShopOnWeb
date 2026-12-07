#nullable enable

using System.Collections.Generic;
using System.Linq;
using Microsoft.eShopWeb.ApplicationCore.Specifications;

namespace Microsoft.eShopWeb.IntegrationTests.UpgradeChecks;

// Compares the orders the .NET 6 writer recorded with the orders the .NET 10 reader loaded.
// Lines are matched by order Id and order item Id, so details that moved to another line or
// another order are reported instead of passing as a matching set.
public static class StoredOrderComparison
{
    public static IReadOnlyList<string> FindMismatches(
        IReadOnlyList<RecordedOrder> recorded,
        IReadOnlyDictionary<int, ReloadedOrder?> reloadedByOrderId)
    {
        // With nothing recorded nothing is read back, and an empty comparison would pass without
        // checking a single stored order.
        if (recorded.Count == 0)
        {
            return new[] { "The manifest records no orders, so no stored order was checked." };
        }

        var mismatches = new List<string>();
        foreach (var recordedOrder in recorded)
        {
            reloadedByOrderId.TryGetValue(recordedOrder.OrderId, out var reloadedOrder);
            if (reloadedOrder is null)
            {
                mismatches.Add($"Order {recordedOrder.OrderId}: not found.");
                continue;
            }

            mismatches.AddRange(CompareOrder(recordedOrder, reloadedOrder));
        }

        return mismatches;
    }

    /// <summary>
    /// Compares the orders each buyer's query returned with the orders the writer recorded for
    /// that buyer. Each mismatch names the buyer read path and the buyer.
    /// </summary>
    public static IReadOnlyList<string> FindBuyerPathMismatches(
        IReadOnlyList<RecordedOrder> recorded,
        IReadOnlyDictionary<string, IReadOnlyList<ReloadedOrder>> reloadedByBuyerId)
    {
        const string buyerPath = nameof(CustomerOrdersWithItemsSpecification);
        if (recorded.Count == 0)
        {
            return LabelReadPath(buyerPath, FindMismatches(recorded, new Dictionary<int, ReloadedOrder?>()));
        }

        var mismatches = new List<string>();
        foreach (var buyerOrders in recorded.GroupBy(order => order.BuyerId))
        {
            var buyerId = buyerOrders.Key;
            var returned = reloadedByBuyerId.TryGetValue(buyerId, out var orders) ? orders : new List<ReloadedOrder>();
            mismatches.AddRange(LabelReadPath($"{buyerPath}, buyer {buyerId}", CompareBuyerOrders(buyerOrders.ToList(), returned).ToList()));
        }

        return mismatches;
    }

    /// <summary>Prefixes each mismatch with the read path that found it, so a failure says which query broke.</summary>
    public static IReadOnlyList<string> LabelReadPath(string readPath, IReadOnlyList<string> mismatches) =>
        mismatches.Select(mismatch => $"{readPath}: {mismatch}").ToList();

    private static IEnumerable<string> CompareBuyerOrders(
        IReadOnlyList<RecordedOrder> recordedForBuyer,
        IReadOnlyList<ReloadedOrder> returned)
    {
        var recordedIds = recordedForBuyer.Select(order => order.OrderId).ToHashSet();
        var returnedById = returned.GroupBy(order => order.OrderId).ToList();

        // FindMismatches walks only the recorded orders, so an order the query should not have
        // returned, or returned twice, is reported here.
        foreach (var copies in returnedById)
        {
            if (!recordedIds.Contains(copies.Key))
            {
                yield return $"Order {copies.Key}: returned but not recorded for this buyer.";
            }
            var count = copies.Count();
            if (count > 1)
            {
                yield return $"Order {copies.Key}: returned {count} times.";
            }
        }

        // One copy per order id keeps the lookup buildable when an order came back twice.
        var firstCopyById = returnedById
            .Where(copies => recordedIds.Contains(copies.Key))
            .ToDictionary(copies => copies.Key, copies => (ReloadedOrder?)copies.First());
        foreach (var mismatch in FindMismatches(recordedForBuyer, firstCopyById))
        {
            yield return mismatch;
        }
    }

    /// <summary>
    /// Returns why the manifest does not cover a stored line with no picture, or null when it does.
    /// </summary>
    /// <remarks>
    /// The line-by-line comparison only checks the lines the writer recorded, so a writer that never
    /// stored a null picture would pass it without testing how such a row reads back.
    /// </remarks>
    public static string? DescribeMissingNullPictureLine(IReadOnlyList<RecordedOrder> recorded) =>
        recorded.SelectMany(order => order.Lines).Any(line => line.PictureUri is null)
            ? null
            : "The manifest records no line whose PictureUri is null, so a stored line with no picture was not checked.";

    private static IEnumerable<string> CompareOrder(RecordedOrder recordedOrder, ReloadedOrder reloadedOrder)
    {
        var orderId = recordedOrder.OrderId;
        if (reloadedOrder.Lines.Count != recordedOrder.LineCount)
        {
            yield return $"Order {orderId}: expected {recordedOrder.LineCount} lines, loaded {reloadedOrder.Lines.Count}.";
        }

        var reloadedLines = reloadedOrder.Lines.ToDictionary(line => line.OrderItemId);
        foreach (var recordedLine in recordedOrder.Lines)
        {
            if (!reloadedLines.TryGetValue(recordedLine.OrderItemId, out var reloadedLine))
            {
                yield return $"Order {orderId}, line {recordedLine.OrderItemId}: missing.";
                continue;
            }

            foreach (var mismatch in CompareLine(orderId, recordedLine, reloadedLine))
            {
                yield return mismatch;
            }
        }

        var recordedLineIds = recordedOrder.Lines.Select(line => line.OrderItemId).ToHashSet();
        foreach (var extraLine in reloadedOrder.Lines.Where(line => !recordedLineIds.Contains(line.OrderItemId)))
        {
            yield return $"Order {orderId}, line {extraLine.OrderItemId}: not recorded by the writer.";
        }
    }

    private static IEnumerable<string> CompareLine(int orderId, RecordedLine recorded, ReloadedLine reloaded)
    {
        var where = $"Order {orderId}, line {recorded.OrderItemId}";
        if (reloaded.ItemOrdered is null)
        {
            yield return $"{where}: ItemOrdered is missing.";
            yield break;
        }

        var itemOrdered = reloaded.ItemOrdered;
        if (itemOrdered.CatalogItemId != recorded.CatalogItemId)
        {
            yield return $"{where}: CatalogItemId expected {recorded.CatalogItemId}, loaded {itemOrdered.CatalogItemId}.";
        }
        if (itemOrdered.ProductName != recorded.ProductName)
        {
            yield return $"{where}: ProductName expected '{recorded.ProductName}', loaded '{itemOrdered.ProductName}'.";
        }
        if (itemOrdered.PictureUri != recorded.PictureUri)
        {
            yield return $"{where}: PictureUri expected '{recorded.PictureUri}', loaded '{itemOrdered.PictureUri}'.";
        }
    }
}
