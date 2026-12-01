using MiniShop.Domain;

namespace MiniShop.Domain.Tests;

public class OrderTests
{
    [Fact]
    public void StockCannotBecomeNegative()
    {
        var product = new Product { Name = "Kupa", Stock = 4 };
        product.DeductStock(3);
        Assert.Throws<InvalidOperationException>(() => product.DeductStock(2));
        Assert.Equal(1, product.Stock);
    }

    [Fact]
    public void OrderMustFollowTransitionsAfterStockConfirmation()
    {
        var order = new Order();
        Assert.Throws<InvalidOperationException>(() => order.TransitionTo(OrderStatus.Paid));
        order.StockProcessed = true;
        Assert.Throws<InvalidOperationException>(() => order.TransitionTo(OrderStatus.Shipped));
        order.TransitionTo(OrderStatus.Paid);
        order.TransitionTo(OrderStatus.Shipped);
        order.TransitionTo(OrderStatus.Delivered);
        Assert.Equal(OrderStatus.Delivered, order.Status);
    }
}
