#nullable enable

using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.UpgradeChecks;

// The SQL Server upgrade check only runs where SQL Server and a .NET 6 runtime exist, so these
// tests prove without a database that the comparison it relies on catches each kind of fault.
public class StoredOrderComparisonTests
{
    private const int OrderA = 1;
    private const int OrderB = 2;
    private const int OrderC = 3;
    private const string BuyerWithTwoOrders = "buyer-with-two-orders";
    private const string BuyerWithOneOrder = "buyer-with-one-order";
    private const string BuyerPath = "CustomerOrdersWithItemsSpecification";

    private static readonly IReadOnlyList<RecordedOrder> RecordedOrders = new[]
    {
        new RecordedOrder(OrderA, BuyerWithTwoOrders, 2, new[]
        {
            new RecordedLine(11, 101, "Red Mug", "http://catalogbaseurltobereplaced/images/products/1.png"),
            new RecordedLine(12, 102, "Blue Shirt", "http://catalogbaseurltobereplaced/images/products/2.png")
        }),
        new RecordedOrder(OrderB, BuyerWithTwoOrders, 2, new[]
        {
            new RecordedLine(21, 201, "Green Hoodie", "http://catalogbaseurltobereplaced/images/products/3.png"),
            new RecordedLine(22, 202, "Black Cap", "http://catalogbaseurltobereplaced/images/products/4.png")
        })
    };

    [Fact]
    public void ProductNamesSwappedBetweenLinesOfOneOrderReportBothLines()
    {
        var reloaded = ReloadedAsRecorded();
        reloaded[OrderA] = ReplaceLine(reloaded[OrderA]!, 11, item => item with { ProductName = "Blue Shirt" });
        reloaded[OrderA] = ReplaceLine(reloaded[OrderA]!, 12, item => item with { ProductName = "Red Mug" });

        var mismatches = StoredOrderComparison.FindMismatches(RecordedOrders, reloaded);

        Assert.Equal(2, mismatches.Count);
        Assert.Contains(mismatches, m => m.Contains("line 11") && m.Contains("ProductName"));
        Assert.Contains(mismatches, m => m.Contains("line 12") && m.Contains("ProductName"));
    }

    [Fact]
    public void CatalogItemIdFromAnotherOrderIsReportedOnTheLineThatCarriesIt()
    {
        var reloaded = ReloadedAsRecorded();
        reloaded[OrderA] = ReplaceLine(reloaded[OrderA]!, 11, item => item with { CatalogItemId = 201 });

        var mismatch = Assert.Single(StoredOrderComparison.FindMismatches(RecordedOrders, reloaded));

        Assert.Contains($"Order {OrderA}, line 11", mismatch);
        Assert.Contains("CatalogItemId", mismatch);
    }

    [Fact]
    public void NullItemOrderedIsReportedAsMissingAndNeverMatches()
    {
        var reloaded = ReloadedAsRecorded();
        var order = reloaded[OrderB]!;
        reloaded[OrderB] = order with
        {
            Lines = order.Lines.Select(line => line.OrderItemId == 22 ? line with { ItemOrdered = null } : line).ToList()
        };

        var mismatch = Assert.Single(StoredOrderComparison.FindMismatches(RecordedOrders, reloaded));

        Assert.Contains($"Order {OrderB}, line 22", mismatch);
        Assert.Contains("ItemOrdered is missing", mismatch);
    }

    [Fact]
    public void OrderThatDidNotLoadIsReportedAsMissing()
    {
        var reloaded = ReloadedAsRecorded();
        reloaded[OrderB] = null;

        var mismatch = Assert.Single(StoredOrderComparison.FindMismatches(RecordedOrders, reloaded));

        Assert.Contains($"Order {OrderB}: not found", mismatch);
    }

    [Fact]
    public void OrderAbsentFromTheReloadIsReportedAsMissing()
    {
        var reloaded = ReloadedAsRecorded();
        reloaded.Remove(OrderA);

        var mismatch = Assert.Single(StoredOrderComparison.FindMismatches(RecordedOrders, reloaded));

        Assert.Contains($"Order {OrderA}: not found", mismatch);
    }

    [Fact]
    public void OrderLoadedWithNoLinesIsReportedAsALineCountMismatchNotAsMissing()
    {
        var reloaded = ReloadedAsRecorded();
        reloaded[OrderA] = new ReloadedOrder(OrderA, new List<ReloadedLine>());

        var mismatches = StoredOrderComparison.FindMismatches(RecordedOrders, reloaded);

        Assert.Contains(mismatches, m => m.Contains($"Order {OrderA}: expected 2 lines, loaded 0"));
        Assert.DoesNotContain(mismatches, m => m.Contains("not found"));
    }

    [Fact]
    public void RecordedLineAbsentFromTheReloadIsReportedAsMissing()
    {
        var reloaded = ReloadedAsRecorded();
        var order = reloaded[OrderB]!;
        reloaded[OrderB] = order with { Lines = order.Lines.Where(line => line.OrderItemId != 21).ToList() };

        var mismatches = StoredOrderComparison.FindMismatches(RecordedOrders, reloaded);

        Assert.Contains(mismatches, m => m.Contains($"Order {OrderB}, line 21: missing"));
    }

    [Fact]
    public void ReloadedLineTheWriterNeverRecordedIsReported()
    {
        var reloaded = ReloadedAsRecorded();
        var order = reloaded[OrderA]!;
        var extraLine = new ReloadedLine(99, new ReloadedItemOrdered(999, "Extra", "http://catalogbaseurltobereplaced/images/products/9.png"));
        reloaded[OrderA] = order with { Lines = order.Lines.Append(extraLine).ToList() };

        var mismatches = StoredOrderComparison.FindMismatches(RecordedOrders, reloaded);

        Assert.Contains(mismatches, m => m.Contains($"Order {OrderA}, line 99: not recorded"));
    }

    [Fact]
    public void OnlyCatalogItemIdDifferingIsReportedOnce()
    {
        var reloaded = ReloadedAsRecorded();
        reloaded[OrderB] = ReplaceLine(reloaded[OrderB]!, 21, item => item with { CatalogItemId = 999 });

        var mismatch = Assert.Single(StoredOrderComparison.FindMismatches(RecordedOrders, reloaded));

        Assert.Contains("CatalogItemId", mismatch);
    }

    [Fact]
    public void OnlyProductNameDifferingIsReportedOnce()
    {
        var reloaded = ReloadedAsRecorded();
        reloaded[OrderB] = ReplaceLine(reloaded[OrderB]!, 21, item => item with { ProductName = "Other" });

        var mismatch = Assert.Single(StoredOrderComparison.FindMismatches(RecordedOrders, reloaded));

        Assert.Contains("ProductName", mismatch);
    }

    [Fact]
    public void OnlyPictureUriDifferingIsReportedOnce()
    {
        var reloaded = ReloadedAsRecorded();
        reloaded[OrderB] = ReplaceLine(reloaded[OrderB]!, 21, item => item with { PictureUri = null });

        var mismatch = Assert.Single(StoredOrderComparison.FindMismatches(RecordedOrders, reloaded));

        Assert.Contains("PictureUri", mismatch);
    }

    [Fact]
    public void SameLinesInADifferentOrderMatch()
    {
        var reloaded = ReloadedAsRecorded();
        var order = reloaded[OrderA]!;
        reloaded[OrderA] = order with { Lines = order.Lines.Reverse().ToList() };

        Assert.Empty(StoredOrderComparison.FindMismatches(RecordedOrders, reloaded));
    }

    [Fact]
    public void ManifestWithNoRecordedOrdersIsReportedInsteadOfPassing()
    {
        var mismatch = Assert.Single(StoredOrderComparison.FindMismatches(
            new List<RecordedOrder>(),
            new Dictionary<int, ReloadedOrder?>()));

        Assert.Contains("no orders", mismatch);
    }

    private static readonly IReadOnlyList<RecordedOrder> BuyerPathRecordedOrders = RecordedOrders
        .Append(new RecordedOrder(OrderC, BuyerWithOneOrder, 1, new[]
        {
            new RecordedLine(31, 301, "White Sock", "http://catalogbaseurltobereplaced/images/products/5.png")
        }))
        .ToList();

    [Fact]
    public void BuyerPathOrdersAsRecordedMatch()
    {
        Assert.Empty(StoredOrderComparison.FindBuyerPathMismatches(BuyerPathRecordedOrders, BuyerPathReloadedAsRecorded()));
    }

    [Fact]
    public void BuyerPathReturningOneOfTheBuyersTwoOrdersReportsTheOtherAsNotFound()
    {
        var reloaded = BuyerPathReloadedAsRecorded();
        reloaded[BuyerWithTwoOrders] = reloaded[BuyerWithTwoOrders].Where(order => order.OrderId != OrderB).ToList();

        var mismatch = Assert.Single(StoredOrderComparison.FindBuyerPathMismatches(BuyerPathRecordedOrders, reloaded));

        Assert.StartsWith($"{BuyerPath}, buyer {BuyerWithTwoOrders}: ", mismatch);
        Assert.Contains($"Order {OrderB}: not found", mismatch);
    }

    [Fact]
    public void BuyerPathReturningAnotherBuyersOrderIsReported()
    {
        var reloaded = BuyerPathReloadedAsRecorded();
        var otherBuyersOrder = reloaded[BuyerWithTwoOrders].Single(order => order.OrderId == OrderA);
        reloaded[BuyerWithOneOrder] = reloaded[BuyerWithOneOrder].Append(otherBuyersOrder).ToList();

        var mismatch = Assert.Single(StoredOrderComparison.FindBuyerPathMismatches(BuyerPathRecordedOrders, reloaded));

        Assert.StartsWith($"{BuyerPath}, buyer {BuyerWithOneOrder}: ", mismatch);
        Assert.Contains($"Order {OrderA}: returned but not recorded for this buyer", mismatch);
    }

    [Fact]
    public void BuyerPathReturningAnOrderTheWriterNeverRecordedIsReported()
    {
        var reloaded = BuyerPathReloadedAsRecorded();
        var unrecordedOrder = new ReloadedOrder(99, new List<ReloadedLine>());
        reloaded[BuyerWithOneOrder] = reloaded[BuyerWithOneOrder].Append(unrecordedOrder).ToList();

        var mismatch = Assert.Single(StoredOrderComparison.FindBuyerPathMismatches(BuyerPathRecordedOrders, reloaded));

        Assert.StartsWith($"{BuyerPath}, buyer {BuyerWithOneOrder}: ", mismatch);
        Assert.Contains("Order 99: returned but not recorded for this buyer", mismatch);
    }

    [Fact]
    public void BuyerPathReturningTheSameOrderTwiceIsReportedOnce()
    {
        var reloaded = BuyerPathReloadedAsRecorded();
        var repeatedOrder = reloaded[BuyerWithOneOrder].Single();
        reloaded[BuyerWithOneOrder] = new List<ReloadedOrder> { repeatedOrder, repeatedOrder };

        var mismatch = Assert.Single(StoredOrderComparison.FindBuyerPathMismatches(BuyerPathRecordedOrders, reloaded));

        Assert.StartsWith($"{BuyerPath}, buyer {BuyerWithOneOrder}: ", mismatch);
        Assert.Contains($"Order {OrderC}: returned 2 times", mismatch);
    }

    [Fact]
    public void BuyerPathReturningNothingForABuyerReportsEachOfTheirOrdersAsNotFound()
    {
        var reloaded = BuyerPathReloadedAsRecorded();
        reloaded.Remove(BuyerWithTwoOrders);

        var mismatches = StoredOrderComparison.FindBuyerPathMismatches(BuyerPathRecordedOrders, reloaded);

        Assert.Equal(2, mismatches.Count);
        Assert.Contains(mismatches, m => m == $"{BuyerPath}, buyer {BuyerWithTwoOrders}: Order {OrderA}: not found.");
        Assert.Contains(mismatches, m => m == $"{BuyerPath}, buyer {BuyerWithTwoOrders}: Order {OrderB}: not found.");
    }

    [Fact]
    public void BuyerPathNullItemOrderedIsReportedAsMissingWithTheBuyerLabel()
    {
        var reloaded = BuyerPathReloadedAsRecorded();
        reloaded[BuyerWithTwoOrders] = reloaded[BuyerWithTwoOrders]
            .Select(order => order.OrderId == OrderB
                ? order with { Lines = order.Lines.Select(line => line.OrderItemId == 22 ? line with { ItemOrdered = null } : line).ToList() }
                : order)
            .ToList();

        var mismatch = Assert.Single(StoredOrderComparison.FindBuyerPathMismatches(BuyerPathRecordedOrders, reloaded));

        Assert.Equal($"{BuyerPath}, buyer {BuyerWithTwoOrders}: Order {OrderB}, line 22: ItemOrdered is missing.", mismatch);
    }

    [Fact]
    public void BuyerPathProductNameDifferenceIsReportedOnceWithTheBuyerLabel()
    {
        var reloaded = BuyerPathReloadedAsRecorded();
        reloaded[BuyerWithOneOrder] = reloaded[BuyerWithOneOrder]
            .Select(order => ReplaceLine(order, 31, item => item with { ProductName = "Other" }))
            .ToList();

        var mismatch = Assert.Single(StoredOrderComparison.FindBuyerPathMismatches(BuyerPathRecordedOrders, reloaded));

        Assert.StartsWith($"{BuyerPath}, buyer {BuyerWithOneOrder}: Order {OrderC}, line 31", mismatch);
        Assert.Contains("ProductName", mismatch);
    }

    [Fact]
    public void BuyerPathWithNoRecordedOrdersIsReportedInsteadOfPassing()
    {
        var mismatch = Assert.Single(StoredOrderComparison.FindBuyerPathMismatches(
            new List<RecordedOrder>(),
            new Dictionary<string, IReadOnlyList<ReloadedOrder>>()));

        Assert.StartsWith($"{BuyerPath}: ", mismatch);
        Assert.Contains("no orders", mismatch);
    }

    [Fact]
    public void LabelReadPathPrefixesEachMismatchWithTheReadPath()
    {
        var labelled = StoredOrderComparison.LabelReadPath(
            "OrderWithItemsByIdSpec",
            new[] { "Order 1: not found.", "Order 2, line 21: missing." });

        Assert.Equal(
            new[] { "OrderWithItemsByIdSpec: Order 1: not found.", "OrderWithItemsByIdSpec: Order 2, line 21: missing." },
            labelled);
    }

    private static Dictionary<string, IReadOnlyList<ReloadedOrder>> BuyerPathReloadedAsRecorded()
    {
        var reloadedById = BuyerPathRecordedOrders.ToDictionary(
            order => order.OrderId,
            order => new ReloadedOrder(
                order.OrderId,
                order.Lines
                    .Select(line => new ReloadedLine(
                        line.OrderItemId,
                        new ReloadedItemOrdered(line.CatalogItemId, line.ProductName, line.PictureUri)))
                    .ToList()));
        return BuyerPathRecordedOrders
            .GroupBy(order => order.BuyerId)
            .ToDictionary(
                buyer => buyer.Key,
                buyer => (IReadOnlyList<ReloadedOrder>)buyer.Select(order => reloadedById[order.OrderId]).ToList());
    }

    private const int NullPictureOrderItemId = 31;

    // One order whose second line was stored with no picture.
    private static readonly IReadOnlyList<RecordedOrder> RecordedOrdersWithNullPicture = new[]
    {
        new RecordedOrder(OrderA, BuyerWithOneOrder, 2, new[]
        {
            new RecordedLine(11, 101, "Red Mug", "http://catalogbaseurltobereplaced/images/products/1.png"),
            new RecordedLine(NullPictureOrderItemId, 207, ".NET Bot Gift Card", null)
        })
    };

    [Fact]
    public void ManifestWithOnlyPictureUrlsIsReportedAsMissingANullPictureLine()
    {
        Assert.NotNull(StoredOrderComparison.DescribeMissingNullPictureLine(RecordedOrders));
    }

    [Fact]
    public void ManifestWithANullPictureLineIsAccepted()
    {
        Assert.Null(StoredOrderComparison.DescribeMissingNullPictureLine(RecordedOrdersWithNullPicture));
    }

    [Fact]
    public void EmptyManifestIsReportedAsMissingANullPictureLine()
    {
        Assert.NotNull(StoredOrderComparison.DescribeMissingNullPictureLine(new List<RecordedOrder>()));
    }

    [Fact]
    public void RecordedNullPictureReloadedAsNullMatches()
    {
        var reloaded = ReloadedAsRecorded(RecordedOrdersWithNullPicture);

        Assert.Empty(StoredOrderComparison.FindMismatches(RecordedOrdersWithNullPicture, reloaded));
    }

    [Fact]
    public void RecordedNullPictureReloadedWithAUrlIsReportedOnce()
    {
        var reloaded = ReloadedAsRecorded(RecordedOrdersWithNullPicture);
        reloaded[OrderA] = ReplaceLine(reloaded[OrderA]!, NullPictureOrderItemId,
            item => item with { PictureUri = "http://catalogbaseurltobereplaced/images/products/7.png" });

        var mismatch = Assert.Single(StoredOrderComparison.FindMismatches(RecordedOrdersWithNullPicture, reloaded));

        Assert.Contains($"Order {OrderA}, line {NullPictureOrderItemId}", mismatch);
        Assert.Contains("PictureUri", mismatch);
    }

    [Fact]
    public void RecordedNullPictureLineReloadedWithoutItemOrderedIsReportedAsMissing()
    {
        var reloaded = ReloadedAsRecorded(RecordedOrdersWithNullPicture);
        var order = reloaded[OrderA]!;
        reloaded[OrderA] = order with
        {
            Lines = order.Lines
                .Select(line => line.OrderItemId == NullPictureOrderItemId ? line with { ItemOrdered = null } : line)
                .ToList()
        };

        var mismatch = Assert.Single(StoredOrderComparison.FindMismatches(RecordedOrdersWithNullPicture, reloaded));

        Assert.Contains($"Order {OrderA}, line {NullPictureOrderItemId}", mismatch);
        Assert.Contains("ItemOrdered is missing", mismatch);
    }

    [Fact]
    public void RecordedNullPictureLineReloadedWithAnotherCatalogItemIdIsReported()
    {
        var reloaded = ReloadedAsRecorded(RecordedOrdersWithNullPicture);
        reloaded[OrderA] = ReplaceLine(reloaded[OrderA]!, NullPictureOrderItemId, item => item with { CatalogItemId = 101 });

        var mismatch = Assert.Single(StoredOrderComparison.FindMismatches(RecordedOrdersWithNullPicture, reloaded));

        Assert.Contains($"line {NullPictureOrderItemId}", mismatch);
        Assert.Contains("CatalogItemId", mismatch);
    }

    [Fact]
    public void RecordedNullPictureLineReloadedWithAnotherProductNameIsReported()
    {
        var reloaded = ReloadedAsRecorded(RecordedOrdersWithNullPicture);
        reloaded[OrderA] = ReplaceLine(reloaded[OrderA]!, NullPictureOrderItemId, item => item with { ProductName = "Red Mug" });

        var mismatch = Assert.Single(StoredOrderComparison.FindMismatches(RecordedOrdersWithNullPicture, reloaded));

        Assert.Contains($"line {NullPictureOrderItemId}", mismatch);
        Assert.Contains("ProductName", mismatch);
    }

    private static Dictionary<int, ReloadedOrder?> ReloadedAsRecorded() => ReloadedAsRecorded(RecordedOrders);

    private static Dictionary<int, ReloadedOrder?> ReloadedAsRecorded(IReadOnlyList<RecordedOrder> recordedOrders) =>
        recordedOrders.ToDictionary(
            order => order.OrderId,
            order => (ReloadedOrder?)new ReloadedOrder(
                order.OrderId,
                order.Lines
                    .Select(line => new ReloadedLine(
                        line.OrderItemId,
                        new ReloadedItemOrdered(line.CatalogItemId, line.ProductName, line.PictureUri)))
                    .ToList()));

    private static ReloadedOrder ReplaceLine(
        ReloadedOrder order,
        int orderItemId,
        System.Func<ReloadedItemOrdered, ReloadedItemOrdered> change) =>
        order with
        {
            Lines = order.Lines
                .Select(line => line.OrderItemId == orderItemId ? line with { ItemOrdered = change(line.ItemOrdered!) } : line)
                .ToList()
        };
}
