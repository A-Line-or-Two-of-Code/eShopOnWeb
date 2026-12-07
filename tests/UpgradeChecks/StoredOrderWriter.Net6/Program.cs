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
//   drop <manifestPath>   drops that database, but only when this program created it.
//
// Ownership is recorded in "<manifestPath>.owned", written only after CREATE DATABASE succeeds:
// the database name and the database_guid SQL Server assigned to it. drop deletes the database
// only when the server still holds that name with that guid, so a name that was already taken,
// or the same name on another server or re-created later, is never dropped.
public static class Program
{
    private const string ConnectionVariable = "ESHOP_UPGRADE_CHECK_CONNECTION";
    private const string OwnershipMarkerSuffix = ".owned";
    private static readonly TimeSpan ServerWaitLimit = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ServerRetryDelay = TimeSpan.FromSeconds(2);

    // Every line across both orders has its own product id, name and picture, so a detail
    // attached to the wrong line, or to the wrong order, shows up as a mismatch.
    private static readonly IReadOnlyList<IReadOnlyList<ProductLine>> OrdersToSave = new[]
    {
        new[]
        {
            new ProductLine(101, ".NET Bot Black Sweatshirt", "http://catalogbaseurltobereplaced/images/products/1.png", 19.50m, 1),
            new ProductLine(102, ".NET Black & White Mug", "http://catalogbaseurltobereplaced/images/products/2.png", 8.50m, 2),
            new ProductLine(103, "Prism White T-Shirt", "http://catalogbaseurltobereplaced/images/products/3.png", 12.00m, 3),
        },
        new[]
        {
            new ProductLine(204, ".NET Foundation Sweatshirt", "http://catalogbaseurltobereplaced/images/products/4.png", 12.00m, 4),
            new ProductLine(205, "Roslyn Red Sheet", "http://catalogbaseurltobereplaced/images/products/5.png", 8.50m, 5),
            new ProductLine(206, ".NET Blue Sweatshirt", "http://catalogbaseurltobereplaced/images/products/6.png", 12.00m, 6),
        },
    };

    public static async Task<int> Main(string[] args)
    {
        if (args.Length != 2 || (args[0] != "write" && args[0] != "drop"))
        {
            Console.Error.WriteLine("Usage: StoredOrderWriter.Net6 write|drop <manifestPath>");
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

        var manifestPath = args[1];
        try
        {
            return args[0] == "write"
                ? await WriteAsync(connectionString, databaseName, manifestPath)
                : await DropAsync(connectionString, databaseName, manifestPath);
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"{args[0]} failed: {exception}");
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

        // CREATE DATABASE fails when the name exists, so reaching the marker proves this run created it.
        try
        {
            await context.GetService<IRelationalDatabaseCreator>().CreateAsync();
        }
        catch (SqlException exception)
        {
            Console.Error.WriteLine($"Could not create database '{databaseName}'; it is not this run's to use or drop. {exception.Message}");
            return 1;
        }
        try
        {
            var databaseGuid = await FindDatabaseGuidAsync(connectionString, databaseName)
                ?? throw new InvalidOperationException($"Database '{databaseName}' was created but its database_guid could not be read.");
            await File.WriteAllTextAsync(OwnershipMarkerPath(manifestPath), $"{databaseName}{Environment.NewLine}{databaseGuid}");
        }
        catch
        {
            // Without a marker the script's cleanup leaves the database alone, so the database this
            // process just created is dropped here before the failure is reported.
            await context.Database.EnsureDeletedAsync();
            throw;
        }

        await context.Database.MigrateAsync();

        var orders = OrdersToSave.Select(NewOrder).ToList();
        context.Orders.AddRange(orders);
        await context.SaveChangesAsync();

        var manifest = new StoredOrderManifest(
            RuntimeInformation.FrameworkDescription,
            EfCoreVersion(),
            orders.Select(Record).ToList());
        await File.WriteAllTextAsync(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }));

        Console.WriteLine($"Saved {orders.Count} orders to '{databaseName}' and recorded them in {manifestPath}.");
        return 0;
    }

    private static async Task<int> DropAsync(string connectionString, string databaseName, string manifestPath)
    {
        var markerPath = OwnershipMarkerPath(manifestPath);
        if (!File.Exists(markerPath))
        {
            Console.Error.WriteLine($"No ownership marker at {markerPath}; '{databaseName}' was not created by this run, so it is left alone.");
            return 1;
        }

        var marker = (await File.ReadAllLinesAsync(markerPath)).Select(line => line.Trim()).ToArray();
        if (marker.Length != 2 || !Guid.TryParse(marker[1], out var ownedDatabaseGuid))
        {
            Console.Error.WriteLine($"The ownership marker at {markerPath} does not hold a database name and database_guid; nothing was dropped.");
            return 1;
        }
        if (marker[0] != databaseName)
        {
            Console.Error.WriteLine($"The ownership marker names '{marker[0]}', not '{databaseName}'; nothing was dropped.");
            return 1;
        }

        if (!await DropIfOwnedAsync(connectionString, databaseName, ownedDatabaseGuid))
        {
            Console.Error.WriteLine($"'{databaseName}' on this server is not the database this run created (database_guid {ownedDatabaseGuid}); nothing was dropped.");
            return 1;
        }
        File.Delete(markerPath);

        Console.WriteLine($"Dropped database '{databaseName}'.");
        return 0;
    }

    // Returns the database_guid SQL Server gave the named database when it was created, or null when
    // the server has no database of that name.
    private static async Task<Guid?> FindDatabaseGuidAsync(string connectionString, string databaseName)
    {
        await using var connection = new SqlConnection(MasterConnectionString(connectionString));
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            "SELECT database_guid FROM sys.database_recovery_status WHERE database_id = DB_ID(@databaseName)",
            connection);
        command.Parameters.AddWithValue("@databaseName", databaseName);
        return await command.ExecuteScalarAsync() is Guid databaseGuid ? databaseGuid : null;
    }

    // A name can be reused, on another server or after a drop and re-create; the database_guid SQL
    // Server assigned at creation cannot. The guid check and the DROP run in one server-side batch,
    // so no client round trip separates the identity check from the deletion.
    private static async Task<bool> DropIfOwnedAsync(string connectionString, string databaseName, Guid ownedDatabaseGuid)
    {
        await using var connection = new SqlConnection(MasterConnectionString(connectionString));
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            @"IF EXISTS (SELECT 1 FROM sys.database_recovery_status
                         WHERE database_id = DB_ID(@databaseName) AND database_guid = @databaseGuid)
              BEGIN
                  EXEC (N'DROP DATABASE ' + QUOTENAME(@databaseName));
                  SELECT 1;
              END
              ELSE
                  SELECT 0;",
            connection);
        command.Parameters.AddWithValue("@databaseName", databaseName);
        command.Parameters.AddWithValue("@databaseGuid", ownedDatabaseGuid);
        return await command.ExecuteScalarAsync() is 1;
    }

    private static string MasterConnectionString(string connectionString) =>
        new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" }.ConnectionString;

    // A server container can accept TCP connections before it accepts logins, so retry until one succeeds.
    private static async Task<bool> WaitForServerAsync(string connectionString)
    {
        var masterConnectionString = MasterConnectionString(connectionString);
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

    private static Order NewOrder(IReadOnlyList<ProductLine> lines, int orderIndex) =>
        new(
            $"upgrade-check-buyer-{orderIndex + 1}",
            new Address("123 Main St.", "Kent", "OH", "United States", "44240"),
            // Each line gets its own CatalogItemOrdered: EF tracks an owned instance under one owner only.
            lines.Select(line => new OrderItem(
                new CatalogItemOrdered(line.CatalogItemId, line.ProductName, line.PictureUri),
                line.UnitPrice,
                line.Units)).ToList());

    private static RecordedOrder Record(Order order) =>
        new(
            order.Id,
            order.OrderItems.Count,
            order.OrderItems
                .Select(item => new RecordedLine(item.Id, item.ItemOrdered.CatalogItemId, item.ItemOrdered.ProductName, item.ItemOrdered.PictureUri))
                .ToList());

    private static string OwnershipMarkerPath(string manifestPath) => manifestPath + OwnershipMarkerSuffix;

    private static string EfCoreVersion() =>
        typeof(DbContext).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(DbContext).Assembly.GetName().Version?.ToString()
        ?? "unknown";

    private sealed record ProductLine(int CatalogItemId, string ProductName, string PictureUri, decimal UnitPrice, int Units);
}
