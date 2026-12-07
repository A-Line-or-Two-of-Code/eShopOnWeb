using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.ApplicationCore.Specifications;
using Microsoft.eShopWeb.Infrastructure.Data;
using Microsoft.eShopWeb.UnitTests.Builders;
using Xunit;

namespace Microsoft.eShopWeb.IntegrationTests.Repositories.OrderRepositoryTests;

public class ItemOrderedMaterialization
{
    [Fact]
    public async Task ReloadedOrderItemsKeepTheirItemOrderedDetails()
    {
        var orderBuilder = new OrderBuilder();
        var options = new DbContextOptionsBuilder<CatalogContext>()
            .UseInMemoryDatabase(databaseName: $"ItemOrderedMaterialization-{Guid.NewGuid()}")
            .Options;

        // Each owned item needs its own instance: EF tracks an owned instance under one owner only.
        var order = orderBuilder.WithItems(new List<OrderItem>
        {
            new OrderItem(NewTestItemOrdered(orderBuilder), 5.50m, 2),
            new OrderItem(NewTestItemOrdered(orderBuilder), 7.50m, 5)
        });
        using (var writeContext = new CatalogContext(options))
        {
            writeContext.Orders.Add(order);
            await writeContext.SaveChangesAsync();
        }

        // A second context has nothing tracked, so the items are rebuilt from stored values.
        using var readContext = new CatalogContext(options);
        var orderRepository = new EfRepository<Order>(readContext);
        var reloadedOrder = await orderRepository.FirstOrDefaultAsync(new OrderWithItemsByIdSpec(order.Id));

        Assert.NotNull(reloadedOrder);
        Assert.Equal(2, reloadedOrder.OrderItems.Count);
        Assert.All(reloadedOrder.OrderItems, item =>
        {
            Assert.NotNull(item.ItemOrdered);
            Assert.Equal(orderBuilder.TestProductName, item.ItemOrdered.ProductName);
            Assert.Equal(orderBuilder.TestPictureUri, item.ItemOrdered.PictureUri);
            Assert.Equal(orderBuilder.TestCatalogItemId, item.ItemOrdered.CatalogItemId);
        });
    }

    private static CatalogItemOrdered NewTestItemOrdered(OrderBuilder orderBuilder) =>
        new CatalogItemOrdered(orderBuilder.TestCatalogItemId, orderBuilder.TestProductName, orderBuilder.TestPictureUri);
}
