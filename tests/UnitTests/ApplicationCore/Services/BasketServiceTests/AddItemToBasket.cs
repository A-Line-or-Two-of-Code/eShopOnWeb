using System.Threading.Tasks;
using Microsoft.eShopWeb.ApplicationCore.Entities.BasketAggregate;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;
using Microsoft.eShopWeb.ApplicationCore.Services;
using Microsoft.eShopWeb.ApplicationCore.Specifications;
using Moq;
using Xunit;

namespace Microsoft.eShopWeb.UnitTests.ApplicationCore.Services.BasketServiceTests;

public class AddItemToBasket
{
    private readonly string _buyerId = "Test buyerId";
    private readonly Mock<IRepository<Basket>> _mockBasketRepo = new();
    private readonly Mock<IBuyerBasketStore> _mockBasketStore = new();
    private readonly Mock<IAppLogger<BasketService>> _mockLogger = new();

    [Fact]
    public async Task InvokesBasketRepositoryGetBySpecAsyncOnce()
    {
        var basket = new Basket(_buyerId);
        basket.AddItem(1, It.IsAny<decimal>(), It.IsAny<int>());
        _mockBasketRepo.Setup(x => x.FirstOrDefaultAsync(It.IsAny<BasketWithItemsSpecification>(), default)).ReturnsAsync(basket);

        var basketService = new BasketService(_mockBasketRepo.Object, _mockBasketStore.Object, _mockLogger.Object);

        await basketService.AddItemToBasket(basket.BuyerId, 1, 1.50m);

        _mockBasketRepo.Verify(x => x.FirstOrDefaultAsync(It.IsAny<BasketWithItemsSpecification>(), default), Times.Once);
    }

    [Fact]
    public async Task InvokesBasketRepositoryUpdateAsyncOnce()
    {
        var basket = new Basket(_buyerId);
        basket.AddItem(1, It.IsAny<decimal>(), It.IsAny<int>());
        _mockBasketRepo.Setup(x => x.FirstOrDefaultAsync(It.IsAny<BasketWithItemsSpecification>(), default)).ReturnsAsync(basket);

        var basketService = new BasketService(_mockBasketRepo.Object, _mockBasketStore.Object, _mockLogger.Object);

        await basketService.AddItemToBasket(basket.BuyerId, 1, 1.50m);

        _mockBasketRepo.Verify(x => x.UpdateAsync(basket, default), Times.Once);
    }

    [Fact]
    public async Task LeavesTheBasketStoreAloneWhenTheBuyerHasABasket()
    {
        var basket = new Basket(_buyerId);
        _mockBasketRepo.Setup(x => x.FirstOrDefaultAsync(It.IsAny<BasketWithItemsSpecification>(), default)).ReturnsAsync(basket);

        var basketService = new BasketService(_mockBasketRepo.Object, _mockBasketStore.Object, _mockLogger.Object);

        var result = await basketService.AddItemToBasket(_buyerId, 1, 1.50m);

        Assert.Same(basket, result);
        _mockBasketStore.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task AddsTheItemToTheBasketTheStoreReturnsWhenTheBuyerHasNone()
    {
        var storedBasket = new Basket(_buyerId);
        _mockBasketRepo.Setup(x => x.FirstOrDefaultAsync(It.IsAny<BasketWithItemsSpecification>(), default)).ReturnsAsync((Basket?)null);
        _mockBasketStore.Setup(x => x.GetOrAddAsync(_buyerId, default)).ReturnsAsync(storedBasket);

        var basketService = new BasketService(_mockBasketRepo.Object, _mockBasketStore.Object, _mockLogger.Object);

        var result = await basketService.AddItemToBasket(_buyerId, 7, 1.50m, 2);

        Assert.Same(storedBasket, result);
        var item = Assert.Single(storedBasket.Items);
        Assert.Equal(7, item.CatalogItemId);
        Assert.Equal(2, item.Quantity);
        _mockBasketRepo.Verify(x => x.UpdateAsync(storedBasket, default), Times.Once);
        _mockBasketRepo.Verify(x => x.AddAsync(It.IsAny<Basket>(), default), Times.Never);
    }
}
