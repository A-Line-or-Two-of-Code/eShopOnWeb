#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Entities;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.ApplicationCore.Services;
using Microsoft.eShopWeb.Infrastructure.Data;
using Microsoft.eShopWeb.Infrastructure.Data.Queries;
using Microsoft.eShopWeb.Web.Pages.Basket;
using Microsoft.eShopWeb.Web.Services;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Checkout;

public class BasketCreationConcurrencyTests
{
    private const string BuyerId = "concurrent-basket-buyer";
    private const int OverlapRepetitions = 10;
    private static readonly TimeSpan SignalTimeout = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task OverlappingGetOrCreateCallsForOneBuyerLeaveOneBasketAndReturnIt()
    {
        for (var run = 1; run <= OverlapRepetitions; run++)
        {
            using var database = new SqliteCheckoutDatabase();

            var (results, contexts) = await RunOverlappingGetOrCreateAsync(database);

            try
            {
                await using var verifyContext = database.CreateContext();
                var basket = await verifyContext.Baskets.SingleAsync(b => b.BuyerId == BuyerId);
                Assert.All(results, result => Assert.Equal(basket.Id, result.Id));

                // The losing request must not keep its rejected basket queued for insert, or the
                // next save in that request would fail on the same duplicate key.
                foreach (var context in contexts)
                {
                    Assert.DoesNotContain(context.ChangeTracker.Entries<Basket>(), e => e.State == EntityState.Added);
                    await context.SaveChangesAsync();
                }
            }
            finally
            {
                foreach (var context in contexts)
                {
                    await context.DisposeAsync();
                }
            }
        }
    }

    [Fact]
    public async Task WithoutTheBuyerIdIndexOverlappingCallsCreateTwoBaskets()
    {
        using var database = new SqliteCheckoutDatabase();
        await using (var context = database.CreateContext())
        {
            await context.Database.ExecuteSqlRawAsync("DROP INDEX IX_Baskets_BuyerId");
        }

        var (_, contexts) = await RunOverlappingGetOrCreateAsync(database);
        foreach (var context in contexts)
        {
            await context.DisposeAsync();
        }

        await using var verifyContext = database.CreateContext();
        Assert.Equal(2, await verifyContext.Baskets.CountAsync(b => b.BuyerId == BuyerId));
    }

    [Fact]
    public async Task InsertFailureThatIsNotADuplicateKeyPropagatesEvenWhenABasketExists()
    {
        using var database = new SqliteCheckoutDatabase();
        // The rival basket is committed after this request read "no basket", so the store's
        // retry would find it; the failure must still reach the caller.
        var failInsert = new FailBasketInsertInterceptor(() => database.SeedBasketAsync(BuyerId));
        await using var context = database.CreateContext(failInsert);

        var failure = await Record.ExceptionAsync(() => CreateViewModelService(context).GetOrCreateBasketForUser(BuyerId));

        Assert.IsType<DbUpdateException>(failure);
        await using var verifyContext = database.CreateContext();
        Assert.Equal(1, await verifyContext.Baskets.CountAsync(b => b.BuyerId == BuyerId));
    }

    [Fact]
    public async Task InsertFailureThatIsNotADuplicateKeyPropagatesWhenNoBasketExists()
    {
        using var database = new SqliteCheckoutDatabase();
        var failInsert = new FailBasketInsertInterceptor(() => Task.CompletedTask);
        await using var context = database.CreateContext(failInsert);

        var failure = await Record.ExceptionAsync(() => CreateViewModelService(context).GetOrCreateBasketForUser(BuyerId));

        Assert.IsType<DbUpdateException>(failure);
        await using var verifyContext = database.CreateContext();
        Assert.False(await verifyContext.Baskets.AnyAsync());
    }

    [Fact]
    public async Task ExistingBasketIsReturnedWithItemsWithoutAnInsert()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 3));
        var insertAttempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var context = database.CreateContext(new HoldBasketInsertInterceptor(insertAttempted, Task.CompletedTask));

        var result = await CreateViewModelService(context).GetOrCreateBasketForUser(BuyerId);

        Assert.False(insertAttempted.Task.IsCompleted);
        Assert.Equal(basket.Id, result.Id);
        var line = Assert.Single(result.Items);
        Assert.Equal(mugId, line.CatalogItemId);
        Assert.Equal(3, line.Quantity);
    }

    [Fact]
    public async Task BuyerWhoseBasketWasCheckedOutGetsANewBasket()
    {
        using var database = new SqliteCheckoutDatabase();
        var mugId = database.SeedCatalogItem("Mug", 8.50m);
        var basket = await database.SeedBasketAsync(BuyerId, (mugId, 8.50m, 1));
        await using (var checkoutContext = database.CreateContext())
        {
            await database.CreateCheckoutService(checkoutContext).CheckoutAsync(basket.Id,
                new Dictionary<string, int>(),
                new Address("123 Main St.", "Kent", "OH", "United States", "44240"));
        }

        await using var context = database.CreateContext();
        var result = await CreateViewModelService(context).GetOrCreateBasketForUser(BuyerId);

        await using var verifyContext = database.CreateContext();
        var newBasket = await verifyContext.Baskets.SingleAsync(b => b.BuyerId == BuyerId);
        Assert.NotEqual(basket.Id, newBasket.Id);
        Assert.Equal(newBasket.Id, result.Id);
        Assert.Empty(result.Items);
    }

    [Fact]
    public void SqlServerDetectorRejectsAFailureWithNoSqlServerError()
    {
        var detector = new SqlServerDuplicateKeyDetector();

        Assert.False(detector.IsDuplicateKey(new DbUpdateException("Not from SQL Server.")));
        Assert.False(detector.IsDuplicateKey(new DbUpdateException("Wrapped.", new InvalidOperationException())));
    }

    // Starts two GetOrCreateBasketForUser calls on separate contexts. Each one holds its basket
    // insert until both have reached it, so both have already read "no basket". The contexts are
    // returned open so the caller can inspect what each request still tracks.
    private static async Task<(BasketViewModel[] Results, CatalogContext[] Contexts)> RunOverlappingGetOrCreateAsync(SqliteCheckoutDatabase database)
    {
        var reached = new[]
        {
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously),
        };
        var bothReached = Task.WhenAll(reached.Select(signal => signal.Task)).WaitAsync(SignalTimeout);
        var contexts = reached
            .Select(signal => database.CreateContext(new HoldBasketInsertInterceptor(signal, bothReached)))
            .ToArray();

        var results = await Task.WhenAll(contexts.Select(context =>
            Task.Run(() => CreateViewModelService(context).GetOrCreateBasketForUser(BuyerId))));

        Assert.All(reached, signal => Assert.True(signal.Task.IsCompletedSuccessfully));
        return (results, contexts);
    }

    private static BasketViewModelService CreateViewModelService(CatalogContext context) =>
        new(new EfBuyerBasketStore(context, new SqliteDuplicateKeyDetector()),
            new EfRepository<CatalogItem>(context),
            new UriComposer(new CatalogSettings()),
            new BasketQueryService(context));
}
