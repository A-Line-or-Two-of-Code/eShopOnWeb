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

    private static readonly IReadOnlyList<RecordedOrder> RecordedOrders = new[]
    {
        new RecordedOrder(OrderA, 2, new[]
        {
            new RecordedLine(11, 101, "Red Mug", "http://catalogbaseurltobereplaced/images/products/1.png"),
            new RecordedLine(12, 102, "Blue Shirt", "http://catalogbaseurltobereplaced/images/products/2.png")
        }),
        new RecordedOrder(OrderB, 2, new[]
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

    private const int NullPictureOrderItemId = 31;

    // One order whose second line was stored with no picture.
    private static readonly IReadOnlyList<RecordedOrder> RecordedOrdersWithNullPicture = new[]
    {
        new RecordedOrder(OrderA, 2, new[]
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
