#nullable enable

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.ApplicationCore.Services;
using Microsoft.eShopWeb.Infrastructure.Data;
using Moq;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Checkout;

/// <summary>
/// Moving an anonymous basket into a signed-in user's basket, on a SQLite database so that a
/// failed save shows what each earlier save left committed.
/// </summary>
public class TransferBasketTransactionTests
{
    private const string AnonymousBuyerId = "6a0e7c1e-3d0b-4c43-9a59-2f1f8f2d7b11";
    private const string UserBuyerId = "transfer-user@microsoft.com";
    private static readonly TimeSpan TransferSignalTimeout = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task TransferWithFailedAnonymousBasketDeleteKeepsBothBasketsAsTheyWere()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var shirtId = database.SeedCatalogItem("Shirt", 19.49m);
        await database.SeedBasketAsync(UserBuyerId, (shirtId, 19.49m, 3));
        await database.SeedBasketAsync(AnonymousBuyerId, (mugId, 8.50m, 2));

        await TransferWithFailingAnonymousBasketDeleteAsync(database);

        await using var verifyContext = database.CreateContext();
        var userBasket = await LoadExistingTransferBasketAsync(verifyContext, UserBuyerId);
        var userLine = Assert.Single(userBasket.Items);
        Assert.Equal(shirtId, userLine.CatalogItemId);
        Assert.Equal(3, userLine.Quantity);
        var anonymousBasket = await LoadExistingTransferBasketAsync(verifyContext, AnonymousBuyerId);
        var anonymousLine = Assert.Single(anonymousBasket.Items);
        Assert.Equal(mugId, anonymousLine.CatalogItemId);
        Assert.Equal(2, anonymousLine.Quantity);
    }

    [Fact]
    public async Task TransferWithFailedAnonymousBasketDeleteCreatesNoUserBasket()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        await database.SeedBasketAsync(AnonymousBuyerId, (mugId, 8.50m, 2));

        await TransferWithFailingAnonymousBasketDeleteAsync(database);

        await using var verifyContext = database.CreateContext();
        Assert.Null(await LoadTransferBasketAsync(verifyContext, UserBuyerId));
        var anonymousBasket = await LoadExistingTransferBasketAsync(verifyContext, AnonymousBuyerId);
        var anonymousLine = Assert.Single(anonymousBasket.Items);
        Assert.Equal(mugId, anonymousLine.CatalogItemId);
        Assert.Equal(2, anonymousLine.Quantity);
    }

    [Fact]
    public async Task RetriedTransferAfterFailedDeleteMovesEachLineOnce()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        await database.SeedBasketAsync(UserBuyerId);
        await database.SeedBasketAsync(AnonymousBuyerId, (mugId, 8.50m, 2));

        await TransferWithFailingAnonymousBasketDeleteAsync(database);

        await TransferOnNewContextAsync(database);

        await using var verifyContext = database.CreateContext();
        var userBasket = await LoadExistingTransferBasketAsync(verifyContext, UserBuyerId);
        var userLine = Assert.Single(userBasket.Items);
        Assert.Equal(mugId, userLine.CatalogItemId);
        Assert.Equal(2, userLine.Quantity);
        Assert.Null(await LoadTransferBasketAsync(verifyContext, AnonymousBuyerId));
    }

    [Fact]
    public async Task SuccessfulTransferMergesLinesIntoExistingUserBasketAndDeletesAnonymousBasket()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var shirtId = database.SeedCatalogItem("Shirt", 19.49m);
        await database.SeedBasketAsync(UserBuyerId, (mugId, 8.50m, 4), (shirtId, 19.49m, 3));
        await database.SeedBasketAsync(AnonymousBuyerId, (mugId, 8.50m, 1));

        await TransferOnNewContextAsync(database);

        await using var verifyContext = database.CreateContext();
        var userBasket = await LoadExistingTransferBasketAsync(verifyContext, UserBuyerId);
        Assert.Equal(2, userBasket.Items.Count);
        Assert.Equal(5, userBasket.Items.Single(i => i.CatalogItemId == mugId).Quantity);
        Assert.Equal(3, userBasket.Items.Single(i => i.CatalogItemId == shirtId).Quantity);
        Assert.Null(await LoadTransferBasketAsync(verifyContext, AnonymousBuyerId));
    }

    [Fact]
    public async Task SuccessfulTransferWithoutUserBasketCreatesOneHoldingAnonymousLines()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        await database.SeedBasketAsync(AnonymousBuyerId, (mugId, 8.50m, 2));

        await TransferOnNewContextAsync(database);

        await using var verifyContext = database.CreateContext();
        var userBasket = await LoadExistingTransferBasketAsync(verifyContext, UserBuyerId);
        var userLine = Assert.Single(userBasket.Items);
        Assert.Equal(mugId, userLine.CatalogItemId);
        Assert.Equal(2, userLine.Quantity);
        Assert.Null(await LoadTransferBasketAsync(verifyContext, AnonymousBuyerId));
    }

    [Fact]
    public async Task QuantityCommittedBeforeTheLockWriteIsTheQuantityMoved()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        await database.SeedBasketAsync(AnonymousBuyerId, (mugId, 8.50m, 2));

        // Changes the anonymous line to 5 just before the transfer's lock write is saved, as an
        // edit committed after the transfer found the basket would. A lock write that saved
        // lines loaded earlier would put the quantity back to 2.
        await using (var context = database.CreateContext(new SetAnonymousLineQuantityBeforeFirstSaveInterceptor(5)))
        {
            await CreateTransferBasketService(context).TransferBasketAsync(AnonymousBuyerId, UserBuyerId);
        }

        await using var verifyContext = database.CreateContext();
        var userBasket = await LoadExistingTransferBasketAsync(verifyContext, UserBuyerId);
        var userLine = Assert.Single(userBasket.Items);
        Assert.Equal(mugId, userLine.CatalogItemId);
        Assert.Equal(5, userLine.Quantity);
    }

    /// <summary>
    /// SQLite takes one write lock for the whole database when the transaction begins, so this
    /// test passes whatever row the transfer writes first. It checks the outcome only; the
    /// row-lock order is checked in the TransferBasket unit tests.
    /// </summary>
    [Fact]
    public async Task ItemAddedWhileTransferIsHeldIsMovedKeptOrRejected()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var shirtId = database.SeedCatalogItem("Shirt", 19.49m);
        await database.SeedBasketAsync(AnonymousBuyerId, (mugId, 8.50m, 1));

        var transferHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var addReachedItsWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // The transfer stays held after its first save, the write that locks the anonymous basket,
        // until the add has read the basket and started its save. A wait that times out fails the
        // transfer, and with it the test.
        var holdTransfer = new HoldAfterFirstTransferSaveInterceptor(() =>
        {
            transferHeld.TrySetResult();
            return addReachedItsWrite.Task.WaitAsync(TransferSignalTimeout);
        });

        var transfer = Task.Run(async () =>
        {
            await using var context = database.CreateContext(holdTransfer);
            await CreateTransferBasketService(context).TransferBasketAsync(AnonymousBuyerId, UserBuyerId);
        });
        await transferHeld.Task.WaitAsync(TransferSignalTimeout);
        var addFailure = await Task.Run(() => TryAddItemForTransferAsync(database, shirtId,
            new SignalOnFirstSaveInterceptor(addReachedItsWrite)));
        await transfer;

        await using var verifyContext = database.CreateContext();
        var userBasket = await LoadExistingTransferBasketAsync(verifyContext, UserBuyerId);
        Assert.Contains(userBasket.Items, i => i.CatalogItemId == mugId && i.Quantity == 1);
        var shirtKept = await verifyContext.BasketItems.AnyAsync(i => i.CatalogItemId == shirtId);
        Assert.True(shirtKept || addFailure is not null,
            "The add reported success, but its line is in no basket.");
    }

    private static async Task<Exception?> TryAddItemForTransferAsync(SqliteCheckoutDatabase database,
        int catalogItemId,
        params IInterceptor[] interceptors)
    {
        await using var context = database.CreateContext(interceptors);
        try
        {
            await CreateTransferBasketService(context).AddItemToBasket(AnonymousBuyerId, catalogItemId, 19.49m);
            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    /// <summary>
    /// Before the first save, sets the quantity of every anonymous basket line through the
    /// save's own transaction, so the change is in place before that save writes.
    /// </summary>
    private sealed class SetAnonymousLineQuantityBeforeFirstSaveInterceptor : SaveChangesInterceptor
    {
        private readonly int _quantity;
        private bool _done;

        public SetAnonymousLineQuantityBeforeFirstSaveInterceptor(int quantity)
        {
            _quantity = quantity;
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (!_done)
            {
                _done = true;
                var transaction = (SqliteTransaction)eventData.Context!.Database.CurrentTransaction!.GetDbTransaction();
                await using var command = transaction.Connection!.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = "UPDATE BasketItems SET Quantity = $quantity " +
                    "WHERE BasketId IN (SELECT Id FROM Baskets WHERE BuyerId = $buyerId);";
                command.Parameters.AddWithValue("$quantity", _quantity);
                command.Parameters.AddWithValue("$buyerId", AnonymousBuyerId);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            return result;
        }
    }

    /// <summary>Runs a callback once, after the first save a request completes.</summary>
    private sealed class HoldAfterFirstTransferSaveInterceptor : SaveChangesInterceptor
    {
        private readonly Func<Task> _hold;
        private bool _held;

        public HoldAfterFirstTransferSaveInterceptor(Func<Task> hold)
        {
            _hold = hold;
        }

        public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            if (!_held)
            {
                _held = true;
                await _hold();
            }
            return result;
        }
    }

    private static async Task TransferWithFailingAnonymousBasketDeleteAsync(SqliteCheckoutDatabase database)
    {
        await using var failingContext = database.CreateContext(new FailBasketDeleteInterceptor());
        await Assert.ThrowsAsync<InjectedCheckoutFailureException>(
            () => CreateTransferBasketService(failingContext).TransferBasketAsync(AnonymousBuyerId, UserBuyerId));
    }

    private static async Task TransferOnNewContextAsync(SqliteCheckoutDatabase database)
    {
        await using var context = database.CreateContext();
        await CreateTransferBasketService(context).TransferBasketAsync(AnonymousBuyerId, UserBuyerId);
    }

    private static BasketService CreateTransferBasketService(CatalogContext context) =>
        new(new EfRepository<Basket>(context),
            new Mock<IAppLogger<BasketService>>().Object,
            new EfUnitOfWork(context, new Mock<IAppLogger<EfUnitOfWork>>().Object));

    private static Task<Basket?> LoadTransferBasketAsync(CatalogContext context, string buyerId) =>
        context.Baskets.Include(b => b.Items).SingleOrDefaultAsync(b => b.BuyerId == buyerId);

    private static async Task<Basket> LoadExistingTransferBasketAsync(CatalogContext context, string buyerId)
    {
        var basket = await LoadTransferBasketAsync(context, buyerId);
        Assert.NotNull(basket);
        return basket;
    }
}
