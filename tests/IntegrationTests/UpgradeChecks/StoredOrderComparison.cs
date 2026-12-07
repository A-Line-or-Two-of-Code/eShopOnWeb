#nullable enable

using System.Collections.Generic;
using System.Linq;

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
