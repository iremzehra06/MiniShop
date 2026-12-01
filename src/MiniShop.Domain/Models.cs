namespace MiniShop.Domain;

public enum Role { Customer, Admin }
public enum OrderStatus { Pending, Paid, Shipped, Delivered, Cancelled }

public abstract class Entity
{
    public Guid Id { get; init; } = Guid.NewGuid();
}

public sealed class User : Entity
{
    public required string Email { get; init; }
    public string PasswordHash { get; set; } = "";
    public Role Role { get; init; }
    public bool IsEmailConfirmed { get; set; }
    public int TokenVersion { get; set; }
}

public sealed class Category : Entity
{
    public required string Name { get; set; }
}

public sealed class Product : Entity
{
    public required string Name { get; set; }
    public decimal Price { get; set; }
    public int Stock { get; set; }
    public Guid CategoryId { get; set; }

    public void DeductStock(int quantity)
    {
        if (quantity <= 0 || quantity > Stock)
            throw new InvalidOperationException("Yetersiz stok.");
        Stock -= quantity;
    }
}

public sealed class Order : Entity
{
    public Guid UserId { get; init; }
    public OrderStatus Status { get; private set; }
    public decimal TotalAmount { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public List<OrderItem> Items { get; init; } = [];
    public bool StockProcessed { get; set; }
    public Guid CartVersion { get; init; }
    public bool EventDispatched { get; set; }
    public bool ConfirmationSent { get; set; }

    public void TransitionTo(OrderStatus next)
    {
        if (next == Status) return;
        if (!StockProcessed || (Status, next) is not (
            (OrderStatus.Pending, OrderStatus.Paid) or
            (OrderStatus.Paid, OrderStatus.Shipped) or
            (OrderStatus.Shipped, OrderStatus.Delivered)))
            throw new InvalidOperationException("Geçersiz sipariş durumu.");
        Status = next;
    }

    public void RejectForInsufficientStock() => Status = OrderStatus.Cancelled;
}

public sealed class OrderItem : Entity
{
    public Guid OrderId { get; init; }
    public Guid ProductId { get; init; }
    public int Quantity { get; init; }
    public decimal UnitPrice { get; init; }
}

public sealed record OrderCreatedEvent(Guid OrderId, Guid UserId, Guid CartVersion);
