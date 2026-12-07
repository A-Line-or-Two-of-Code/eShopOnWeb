using System;
using System.Collections.Generic;
using System.Threading;
using Ardalis.Specification;
using System.Threading.Tasks;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.ApplicationCore.Services;
using Microsoft.eShopWeb.ApplicationCore.Specifications;
using Moq;
using Xunit;

namespace Microsoft.eShopWeb.UnitTests.ApplicationCore.Services.BasketServiceTests;

public class TransferBasket
{
    private readonly string _nonexistentAnonymousBasketBuyerId = "nonexistent-anonymous-basket-buyer-id";
    private readonly string _existentAnonymousBasketBuyerId = "existent-anonymous-basket-buyer-id";
    private readonly string _nonexistentUserBasketBuyerId = "newuser@microsoft.com";
    private readonly string _existentUserBasketBuyerId = "testuser@microsoft.com";
    private readonly Mock<IRepository<Basket>> _mockBasketRepo = new();
    private readonly Mock<IAppLogger<BasketService>> _mockLogger = new();
    private readonly Mock<IUnitOfWork> _mockUnitOfWork = new();

    public TransferBasket()
    {
        // Runs the transfer's work directly, as a transaction that always commits would.
        _mockUnitOfWork
            .Setup(x => x.ExecuteInTransactionAsync(It.IsAny<Func<CancellationToken, Task<bool>>>(), It.IsAny<CancellationToken>()))
            .Returns((Func<CancellationToken, Task<bool>> work, CancellationToken token) => work(token));
    }

    [Fact]
    public async Task InvokesBasketRepositoryFirstOrDefaultAsyncOnceIfAnonymousBasketNotExists()
    {
        var anonymousBasket = null as Basket;
        var userBasket = new Basket(_existentUserBasketBuyerId);
        _mockBasketRepo.SetupSequence(x => x.FirstOrDefaultAsync(It.IsAny<ISpecification<Basket>>(), default))
            .ReturnsAsync(anonymousBasket)
            .ReturnsAsync(userBasket);
        var basketService = CreateBasketService();
        await basketService.TransferBasketAsync(_nonexistentAnonymousBasketBuyerId, _existentUserBasketBuyerId);
        _mockBasketRepo.Verify(x => x.FirstOrDefaultAsync(It.IsAny<ISpecification<Basket>>(), default), Times.Once);
    }

    [Fact]
    public async Task TransferLocksAnonymousBasketRowBeforeReadingAndMovesTheLinesReadAfterTheLock()
    {
        var calls = new List<string>();
        var anonymousBasketRow = new Basket(_existentAnonymousBasketBuyerId);
        // The lines as committed when the transfer reads them after its lock, including one
        // another request added after the row lookup.
        var anonymousBasketAfterLock = new Basket(_existentAnonymousBasketBuyerId);
        anonymousBasketAfterLock.AddItem(1, 10, 2);
        anonymousBasketAfterLock.AddItem(4, 20, 1);
        var userBasket = new Basket(_existentUserBasketBuyerId);
        _mockBasketRepo.Setup(x => x.FirstOrDefaultAsync(It.IsAny<BasketByBuyerIdSpecification>(), default))
            .Callback(() => calls.Add("find anonymous row"))
            .ReturnsAsync(anonymousBasketRow);
        var basketsWithLines = new Queue<Basket>(new[] { anonymousBasketAfterLock, userBasket });
        _mockBasketRepo.Setup(x => x.FirstOrDefaultAsync(It.IsAny<BasketWithItemsSpecification>(), default))
            .ReturnsAsync(() =>
            {
                calls.Add("read with lines");
                return basketsWithLines.Dequeue();
            });
        _mockBasketRepo.Setup(x => x.UpdateAsync(anonymousBasketRow, default))
            .Callback(() => calls.Add("lock anonymous row"));

        await CreateBasketService().TransferBasketAsync(_existentAnonymousBasketBuyerId, _existentUserBasketBuyerId);

        Assert.Equal(new[] { "find anonymous row", "lock anonymous row", "read with lines", "read with lines" }, calls);
        Assert.Contains(userBasket.Items, x => x.CatalogItemId == 1 && x.Quantity == 2);
        Assert.Contains(userBasket.Items, x => x.CatalogItemId == 4 && x.Quantity == 1);
        _mockBasketRepo.Verify(x => x.DeleteAsync(anonymousBasketAfterLock, default), Times.Once);
    }

    [Fact]
    public async Task TransferAnonymousBasketItemsWhilePreservingExistingUserBasketItems()
    {
        var anonymousBasket = new Basket(_existentAnonymousBasketBuyerId);
        anonymousBasket.AddItem(1, 10, 1);
        anonymousBasket.AddItem(3, 55, 7);
        var userBasket = new Basket(_existentUserBasketBuyerId);
        userBasket.AddItem(1, 10, 4);
        userBasket.AddItem(2, 99, 3);
        SetupAnonymousThenUserBasket(anonymousBasket, userBasket);
        var basketService = CreateBasketService();
        await basketService.TransferBasketAsync(_nonexistentAnonymousBasketBuyerId, _existentUserBasketBuyerId);
        _mockBasketRepo.Verify(x => x.UpdateAsync(userBasket, default), Times.Once);
        Assert.Equal(3, userBasket.Items.Count);
        Assert.Contains(userBasket.Items, x => x.CatalogItemId == 1 && x.UnitPrice == 10 && x.Quantity == 5);
        Assert.Contains(userBasket.Items, x => x.CatalogItemId == 2 && x.UnitPrice == 99 && x.Quantity == 3);
        Assert.Contains(userBasket.Items, x => x.CatalogItemId == 3 && x.UnitPrice == 55 && x.Quantity == 7);
    }

    [Fact]
    public async Task RemovesAnonymousBasketAfterUpdatingUserBasket()
    {
        var anonymousBasket = new Basket(_existentAnonymousBasketBuyerId);
        var userBasket = new Basket(_existentUserBasketBuyerId);
        SetupAnonymousThenUserBasket(anonymousBasket, userBasket);
        var basketService = CreateBasketService();
        await basketService.TransferBasketAsync(_nonexistentAnonymousBasketBuyerId, _existentUserBasketBuyerId);
        _mockBasketRepo.Verify(x => x.UpdateAsync(userBasket, default), Times.Once);
        _mockBasketRepo.Verify(x => x.DeleteAsync(anonymousBasket, default), Times.Once);
    }

    [Fact]
    public async Task CreatesNewUserBasketIfNotExists()
    {
        var anonymousBasket = new Basket(_existentAnonymousBasketBuyerId);
        var userBasket = null as Basket;
        SetupAnonymousThenUserBasket(anonymousBasket, userBasket);
        var basketService = CreateBasketService();
        await basketService.TransferBasketAsync(_existentAnonymousBasketBuyerId, _nonexistentUserBasketBuyerId);
        _mockBasketRepo.Verify(x => x.AddAsync(It.Is<Basket>(x => x.BuyerId == _nonexistentUserBasketBuyerId), default), Times.Once);
    }

    private BasketService CreateBasketService() =>
        new(_mockBasketRepo.Object, _mockLogger.Object, _mockUnitOfWork.Object);

    /// <summary>
    /// The transfer finds the anonymous basket row to lock it, then reads the anonymous basket
    /// with its lines, then the user basket.
    /// </summary>
    private void SetupAnonymousThenUserBasket(Basket anonymousBasket, Basket? userBasket)
    {
        _mockBasketRepo.Setup(x => x.FirstOrDefaultAsync(It.IsAny<BasketByBuyerIdSpecification>(), default))
            .ReturnsAsync(anonymousBasket);
        _mockBasketRepo.SetupSequence(x => x.FirstOrDefaultAsync(It.IsAny<BasketWithItemsSpecification>(), default))
            .ReturnsAsync(anonymousBasket)
            .ReturnsAsync(userBasket);
    }
}
