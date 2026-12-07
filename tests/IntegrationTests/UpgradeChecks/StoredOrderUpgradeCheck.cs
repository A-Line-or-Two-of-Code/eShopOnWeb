#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.ApplicationCore.Specifications;
using Microsoft.eShopWeb.Infrastructure.Data;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.UpgradeChecks;

// Reads, through the .NET 10 data layer, orders that the .NET 6 writer saved to SQL Server,
// both by order id (order details) and by buyer (My Orders), and fails when any line comes back without its ItemOrdered details or with another line's.
// The in-memory tests cannot show this: EF Core decides whether to build the optional owned
// ItemOrdered from the columns SQL Server returns. tests/UpgradeChecks/run-stored-order-check.sh
// runs the writer and then this test; ordinary test runs skip it.
public class StoredOrderUpgradeCheck
{
    [SkippableFact]
    public async Task OrdersSavedByDotNet6ReadBackIntactOnSqlServer()
    {
        var missingVariable = StoredOrderUpgradeCheckSettings.FindMissingVariable(Environment.GetEnvironmentVariable);
        if (missingVariable is not null)
        {
            var reason = $"{missingVariable} is not set; tests/UpgradeChecks/run-stored-order-check.sh sets it when it runs the SQL Server upgrade check.";
            // The script sets the required variable, so a run it starts can never pass as a skip.
            Assert.False(StoredOrderUpgradeCheckSettings.IsRequired(Environment.GetEnvironmentVariable), reason);
            Skip.If(true, reason);
        }

        var manifestPath = Environment.GetEnvironmentVariable(StoredOrderUpgradeCheckSettings.ManifestVariable)!;
        var connectionString = Environment.GetEnvironmentVariable(StoredOrderUpgradeCheckSettings.ConnectionVariable)!;
        var manifest = JsonSerializer.Deserialize<StoredOrderManifest>(await File.ReadAllTextAsync(manifestPath))
            ?? throw new InvalidDataException($"The manifest at {manifestPath} is empty.");

        var wrongRuntime = StoredOrderUpgradeCheckSettings.DescribeWrongRuntime(manifest.WriterRuntime);
        Assert.True(wrongRuntime is null, wrongRuntime);

        // The line-by-line comparison only checks the lines the writer recorded, so it cannot
        // notice a writer that stopped saving the line with no picture.
        var missingNullPictureLine = StoredOrderComparison.DescribeMissingNullPictureLine(manifest.Orders);
        Assert.True(missingNullPictureLine is null, missingNullPictureLine);

        var options = new DbContextOptionsBuilder<CatalogContext>()
            .UseSqlServer(connectionString)
            .Options;
        using var readContext = new CatalogContext(options);
        var orderRepository = new EfRepository<Order>(readContext);

        var reloadedByOrderId = new Dictionary<int, ReloadedOrder?>();
        foreach (var recordedOrder in manifest.Orders)
        {
            var order = await orderRepository.FirstOrDefaultAsync(new OrderWithItemsByIdSpec(recordedOrder.OrderId));
            reloadedByOrderId[recordedOrder.OrderId] = order is null ? null : ToReloadedOrder(order);
        }

        // The buyer read gets its own context, as a My Orders request does. The by-id context
        // already tracks every order and its lines, and EF Core would attach those to the buyer
        // query's orders, so lines the buyer query failed to load would still appear.
        using var buyerReadContext = new CatalogContext(options);
        var buyerOrderRepository = new EfRepository<Order>(buyerReadContext);

        var reloadedByBuyerId = new Dictionary<string, IReadOnlyList<ReloadedOrder>>();
        foreach (var buyerId in manifest.Orders.Select(order => order.BuyerId).Distinct())
        {
            var orders = await buyerOrderRepository.ListAsync(new CustomerOrdersWithItemsSpecification(buyerId));
            reloadedByBuyerId[buyerId] = orders.Select(ToReloadedOrder).ToList();
        }

        var mismatches = StoredOrderComparison
            .LabelReadPath(nameof(OrderWithItemsByIdSpec), StoredOrderComparison.FindMismatches(manifest.Orders, reloadedByOrderId))
            .Concat(StoredOrderComparison.FindBuyerPathMismatches(manifest.Orders, reloadedByBuyerId))
            .ToList();
        Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
    }

    private static ReloadedOrder ToReloadedOrder(Order order) =>
        new(
            order.Id,
            order.OrderItems
                .Select(item => new ReloadedLine(
                    item.Id,
                    // ItemOrdered is declared non-nullable, but the optional mapping lets EF Core leave it null.
                    item.ItemOrdered is null
                        ? null
                        : new ReloadedItemOrdered(item.ItemOrdered.CatalogItemId, item.ItemOrdered.ProductName, item.ItemOrdered.PictureUri)))
                .ToList());
}

/// <summary>How the SQL Server upgrade check decides whether to run, skip or fail before it reads anything.</summary>
public static class StoredOrderUpgradeCheckSettings
{
    public const string ManifestVariable = "ESHOP_UPGRADE_CHECK_MANIFEST";
    public const string ConnectionVariable = "ESHOP_UPGRADE_CHECK_CONNECTION";
    public const string RequiredVariable = "ESHOP_UPGRADE_CHECK_REQUIRED";

    private const string DotNet6RuntimePrefix = ".NET 6.";

    /// <summary>Returns the first reader variable that is unset or blank, or null when both are set.</summary>
    public static string? FindMissingVariable(Func<string, string?> readVariable) =>
        new[] { ManifestVariable, ConnectionVariable }
            .FirstOrDefault(name => string.IsNullOrWhiteSpace(readVariable(name)));

    public static bool IsRequired(Func<string, string?> readVariable) =>
        !string.IsNullOrWhiteSpace(readVariable(RequiredVariable));

    /// <summary>Returns why the manifest does not prove a .NET 6 write, or null when it does.</summary>
    public static string? DescribeWrongRuntime(string writerRuntime) =>
        writerRuntime.StartsWith(DotNet6RuntimePrefix, StringComparison.Ordinal)
            ? null
            : $"The orders were written on '{writerRuntime}', not .NET 6, so the write did not run on .NET 6.";
}
