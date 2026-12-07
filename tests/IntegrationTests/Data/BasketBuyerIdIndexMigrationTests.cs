#nullable enable

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.Infrastructure.Data.Migrations;
using Microsoft.eShopWeb.IntegrationTests.Checkout;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Data;

// The migration's merge SQL runs here on SQLite. The test database is built from the model, which
// already has the unique index, so each test drops it first to make room for duplicate baskets.
public class BasketBuyerIdIndexMigrationTests
{
    private const string DuplicatedBuyer = "duplicated-buyer";
    private const string SingleBasketBuyer = "single-basket-buyer";
    private const int ItemA = 1;
    private const int ItemB = 2;
    private const string CreateBuyerIdIndexSql = "CREATE UNIQUE INDEX IX_Baskets_BuyerId ON Baskets (BuyerId)";

    [Fact]
    public void CatalogModelHasUniqueIndexOnBasketBuyerId()
    {
        using var database = new SqliteCheckoutDatabase();
        using var context = database.CreateContext();

        var basketType = context.Model.FindEntityType(typeof(Basket))!;
        var buyerIdIndex = basketType.GetIndexes()
            .Single(index => index.Properties.Select(p => p.Name).SequenceEqual(new[] { nameof(Basket.BuyerId) }));

        Assert.True(buyerIdIndex.IsUnique);
    }

    [Fact]
    public async Task MergeMovesEveryLineOfDuplicateBasketsOntoOneBasketUnchanged()
    {
        using var database = new SqliteCheckoutDatabase();
        DropBuyerIdIndex(database);
        var survivor = await database.SeedBasketAsync(DuplicatedBuyer, (ItemA, 1.50m, 1));
        await database.SeedBasketAsync(DuplicatedBuyer, (ItemA, 2.00m, 2), (ItemB, 3.00m, 1));

        RunSql(database, AddUniqueBasketBuyerIdIndex.MergeDuplicateBasketsSql);
        RunSql(database, CreateBuyerIdIndexSql);

        await using var context = database.CreateContext();
        var basket = await context.Baskets.Include(b => b.Items).SingleAsync(b => b.BuyerId == DuplicatedBuyer);
        Assert.Equal(survivor.Id, basket.Id);
        Assert.Equal(
            new[] { (ItemA, 1.50m, 1), (ItemA, 2.00m, 2), (ItemB, 3.00m, 1) },
            Lines(basket));
    }

    [Fact]
    public async Task MergeLeavesABuyerWithOneBasketUntouched()
    {
        using var database = new SqliteCheckoutDatabase();
        DropBuyerIdIndex(database);
        await database.SeedBasketAsync(DuplicatedBuyer, (ItemA, 1.50m, 1));
        await database.SeedBasketAsync(DuplicatedBuyer, (ItemB, 3.00m, 1));
        var single = await database.SeedBasketAsync(SingleBasketBuyer, (ItemA, 1.50m, 1));
        // Basket.AddItem combines lines for one item, so the second line for item A is written directly.
        await InsertLineAsync(database, single.Id, ItemA, 2.00m, 2);

        RunSql(database, AddUniqueBasketBuyerIdIndex.MergeDuplicateBasketsSql);

        await using var context = database.CreateContext();
        var basket = await context.Baskets.Include(b => b.Items).SingleAsync(b => b.BuyerId == SingleBasketBuyer);
        Assert.Equal(single.Id, basket.Id);
        Assert.Equal(new[] { (ItemA, 1.50m, 1), (ItemA, 2.00m, 2) }, Lines(basket));
    }

    [Fact]
    public async Task MergeKeepsAnExtraBasketThatGainsALineDuringTheMerge()
    {
        using var database = new SqliteCheckoutDatabase();
        DropBuyerIdIndex(database);
        await database.SeedBasketAsync(DuplicatedBuyer, (ItemA, 1.50m, 1));
        var extra = await database.SeedBasketAsync(DuplicatedBuyer, (ItemB, 3.00m, 1));
        var moveLines = AddUniqueBasketBuyerIdIndex.MergeDuplicateBasketsSql[0];
        var deleteEmptyBaskets = AddUniqueBasketBuyerIdIndex.MergeDuplicateBasketsSql[1];

        RunSql(database, moveLines);
        await InsertLineAsync(database, extra.Id, ItemA, 2.00m, 2);
        RunSql(database, deleteEmptyBaskets);

        await using var context = database.CreateContext();
        var baskets = await context.Baskets.Include(b => b.Items).Where(b => b.BuyerId == DuplicatedBuyer).ToListAsync();
        Assert.Equal(2, baskets.Count);
        Assert.Equal(new[] { (ItemA, 2.00m, 2) }, Lines(baskets.Single(b => b.Id == extra.Id)));
        Assert.Equal(3, baskets.Sum(b => b.Items.Count));
        Assert.Throws<SqliteException>(() => RunSql(database, CreateBuyerIdIndexSql));
    }

    [Fact]
    public async Task UniqueIndexCannotBeCreatedOverDuplicatesWithoutTheMerge()
    {
        using var database = new SqliteCheckoutDatabase();
        DropBuyerIdIndex(database);
        await database.SeedBasketAsync(DuplicatedBuyer, (ItemA, 1.50m, 1));
        await database.SeedBasketAsync(DuplicatedBuyer, (ItemB, 3.00m, 1));

        Assert.Throws<SqliteException>(() => RunSql(database, CreateBuyerIdIndexSql));
    }

    private static void DropBuyerIdIndex(SqliteCheckoutDatabase database) =>
        RunSql(database, "DROP INDEX IX_Baskets_BuyerId");

    private static void RunSql(SqliteCheckoutDatabase database, params string[] statements)
    {
        using var context = database.CreateContext();
        foreach (var statement in statements)
        {
            context.Database.ExecuteSqlRaw(statement);
        }
    }

    private static async Task InsertLineAsync(SqliteCheckoutDatabase database, int basketId, int catalogItemId, decimal unitPrice, int quantity)
    {
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlAsync(
            $"INSERT INTO BasketItems (BasketId, CatalogItemId, UnitPrice, Quantity) VALUES ({basketId}, {catalogItemId}, {unitPrice}, {quantity})");
    }

    private static (int CatalogItemId, decimal UnitPrice, int Quantity)[] Lines(Basket basket) =>
        basket.Items
            .OrderBy(item => item.CatalogItemId)
            .ThenBy(item => item.UnitPrice)
            .Select(item => (item.CatalogItemId, item.UnitPrice, item.Quantity))
            .ToArray();
}
