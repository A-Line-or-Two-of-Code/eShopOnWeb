using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.Infrastructure.Data;
using Microsoft.eShopWeb.IntegrationTests.UpgradeChecks;

namespace Microsoft.eShopWeb.UpgradeChecks.StoredOrderWriter;

// Writes orders into SQL Server the way the .NET 6 app did, so the .NET 10 reader test can check
// that the upgraded mapping reads them back intact.
//
//   write <manifestPath>  creates the database named in ESHOP_UPGRADE_CHECK_CONNECTION, applies the
//                         migrations, saves the orders and records them in the manifest.
//
// The program never deletes a database. A delete by name cannot be tied to the database this run
// created, so the fixture's lifetime belongs to the disposable SQL Server it runs against, which
// is removed as a whole when the run ends.
public static class Program
{
    private const string ConnectionVariable = "ESHOP_UPGRADE_CHECK_CONNECTION";
    private static readonly TimeSpan ServerWaitLimit = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ServerRetryDelay = TimeSpan.FromSeconds(2);

    private const string BuyerWithTwoOrders = "upgrade-check-buyer-1";
    private const string BuyerWithOneOrder = "upgrade-check-buyer-2";

    // CatalogItemOrdered's constructor rejects a missing picture, so a line meant to be stored
    // without one is built with this URL and has its picture cleared before the save.
    private const string PictureClearedBeforeSave = "http://catalogbaseurltobereplaced/images/products/cleared-before-save.png";

    // Every line across all orders has its own product id and name, and every picture is distinct
    // or missing, so a detail attached to the wrong line, or to the wrong order, shows up as a
    // mismatch. Product 207 has no picture: the old schema allows a NULL ItemOrdered_PictureUri,
    // and the upgraded mapping must still build ItemOrdered for such a row. One buyer has two
    // orders and another buyer has one, so a load by buyer that returns too few orders, or
    // another buyer's order, shows up as a mismatch too.
    private static readonly IReadOnlyList<OrderToSave> OrdersToSave = new[]
    {
        new OrderToSave(BuyerWithTwoOrders, new[]
        {
            new ProductLine(101, ".NET Bot Black Sweatshirt", "http://catalogbaseurltobereplaced/images/products/1.png", 19.50m, 1),
            new ProductLine(102, ".NET Black & White Mug", "http://catalogbaseurltobereplaced/images/products/2.png", 8.50m, 2),
            new ProductLine(103, "Prism White T-Shirt", "http://catalogbaseurltobereplaced/images/products/3.png", 12.00m, 3),
        }),
        new OrderToSave(BuyerWithTwoOrders, new[]
        {
            new ProductLine(204, ".NET Foundation Sweatshirt", "http://catalogbaseurltobereplaced/images/products/4.png", 12.00m, 4),
            new ProductLine(205, "Roslyn Red Sheet", "http://catalogbaseurltobereplaced/images/products/5.png", 8.50m, 5),
            new ProductLine(206, ".NET Blue Sweatshirt", "http://catalogbaseurltobereplaced/images/products/6.png", 12.00m, 6),
            new ProductLine(207, ".NET Bot Gift Card", null, 25.00m, 7),
        }),
        new OrderToSave(BuyerWithOneOrder, new[]
        {
            new ProductLine(307, "Kudu Purple Hoodie", "http://catalogbaseurltobereplaced/images/products/7.png", 8.50m, 7),
            new ProductLine(308, "Cup<T> White Mug", "http://catalogbaseurltobereplaced/images/products/8.png", 12.00m, 8),
        }),
    };

    public static async Task<int> Main(string[] args)
    {
        if (args.Length != 2 || args[0] != "write")
        {
            Console.Error.WriteLine("Usage: StoredOrderWriter.Net6 write <manifestPath>");
            return 2;
        }

        var connectionString = Environment.GetEnvironmentVariable(ConnectionVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            Console.Error.WriteLine($"{ConnectionVariable} is not set.");
            return 2;
        }

        var databaseName = new SqlConnectionStringBuilder(connectionString).InitialCatalog;
        if (string.IsNullOrWhiteSpace(databaseName))
        {
            Console.Error.WriteLine($"{ConnectionVariable} names no database (Initial Catalog).");
            return 2;
        }

        try
        {
            return await WriteAsync(connectionString, databaseName, args[1]);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"write failed: {exception}");
            return 1;
        }
    }

    private static async Task<int> WriteAsync(string connectionString, string databaseName, string manifestPath)
    {
        Console.WriteLine($"Writer runtime: {RuntimeInformation.FrameworkDescription}, EF Core {EfCoreVersion()}");

        if (!await WaitForServerAsync(connectionString))
        {
            Console.Error.WriteLine($"SQL Server not reachable within {ServerWaitLimit.TotalSeconds} seconds.");
            return 1;
        }

        await using var context = NewContext(connectionString);

        // CREATE DATABASE fails when the name exists, so the orders are never written into a
        // database this run did not create.
        try
        {
            await context.GetService<IRelationalDatabaseCreator>().CreateAsync();
        }
        catch (SqlException exception)
        {
            Console.Error.WriteLine($"Could not create database '{databaseName}'; it is not this run's to use. {exception.Message}");
            return 1;
        }

        await context.Database.MigrateAsync();

        var orders = OrdersToSave.Select(NewOrder).ToList();
        context.Orders.AddRange(orders);
        ClearPicturesOfLinesWithoutOne(context, orders);
        await context.SaveChangesAsync();

        var manifest = new StoredOrderManifest(
            RuntimeInformation.FrameworkDescription,
            EfCoreVersion(),
            orders.Select(Record).ToList());
        await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

        Console.WriteLine($"Saved {orders.Count} orders to '{databaseName}' and recorded them in {manifestPath}.");
        return 0;
    }

    // A server container can accept TCP connections before it accepts logins, so retry until one succeeds.
    private static async Task<bool> WaitForServerAsync(string connectionString)
    {
        var masterConnectionString = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" }.ConnectionString;
        // One deadline covers each login attempt as well as the pauses between them, so a server
        // that accepts TCP but never completes a login cannot hold the writer past the limit.
        using var deadline = new CancellationTokenSource(ServerWaitLimit);
        while (true)
        {
            try
            {
                await using var connection = new SqlConnection(masterConnectionString);
                await connection.OpenAsync(deadline.Token);
                return true;
            }
            catch (SqlException exception)
            {
                Console.WriteLine($"Waiting for SQL Server: {exception.Message}");
            }
            catch (OperationCanceledException)
            {
                return false;
            }

            try
            {
                await Task.Delay(ServerRetryDelay, deadline.Token);
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }
    }

    private static CatalogContext NewContext(string connectionString) =>
        new(new DbContextOptionsBuilder<CatalogContext>().UseSqlServer(connectionString).Options);

    private static Order NewOrder(OrderToSave orderToSave) =>
        new(
            orderToSave.BuyerId,
            new Address("123 Main St.", "Kent", "OH", "United States", "44240"),
            // Each line gets its own CatalogItemOrdered: EF tracks an owned instance under one owner only.
            orderToSave.Lines.Select(line => new OrderItem(
                new CatalogItemOrdered(line.CatalogItemId, line.ProductName, line.PictureUri ?? PictureClearedBeforeSave),
                line.UnitPrice,
                line.Units)).ToList());

    // Sets the tracked picture to null so the INSERT stores NULL, and the manifest, which Record
    // builds from these same entities, records null for the line too. Lines are matched by product
    // id, which is unique across the fixture, so the null lands on the intended product whatever
    // order the items come back in.
    private static void ClearPicturesOfLinesWithoutOne(CatalogContext context, IReadOnlyList<Order> orders)
    {
        var productsWithoutPicture = OrdersToSave
            .SelectMany(order => order.Lines)
            .Where(line => line.PictureUri is null)
            .Select(line => line.CatalogItemId)
            .ToHashSet();
        var itemsWithoutPicture = orders
            .SelectMany(order => order.OrderItems)
            .Where(item => productsWithoutPicture.Contains(item.ItemOrdered.CatalogItemId));
        foreach (var item in itemsWithoutPicture)
        {
            context.Entry(item.ItemOrdered).Property(nameof(CatalogItemOrdered.PictureUri)).CurrentValue = null;
        }
    }

    private static RecordedOrder Record(Order order) =>
        new(
            order.Id,
            order.BuyerId,
            order.OrderItems.Count,
            order.OrderItems
                .Select(item => new RecordedLine(item.Id, item.ItemOrdered.CatalogItemId, item.ItemOrdered.ProductName, item.ItemOrdered.PictureUri))
                .ToList());

    private static string EfCoreVersion() =>
        typeof(DbContext).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(DbContext).Assembly.GetName().Version?.ToString()
        ?? "unknown";

    private sealed record OrderToSave(string BuyerId, IReadOnlyList<ProductLine> Lines);

    private sealed record ProductLine(int CatalogItemId, string ProductName, string? PictureUri, decimal UnitPrice, int Units);
}
