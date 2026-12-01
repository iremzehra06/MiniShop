using Microsoft.EntityFrameworkCore;
using MiniShop.Application;
using MiniShop.Domain;
using MiniShop.Infrastructure;
using MiniShop.Persistence;

namespace MiniShop.API;

public sealed class OrderService(ShopDb db, ICartStore cart, ICacheService cache, IEmailService mail, OrdersBus bus)
    : IOrderConsumer
{
    public Task<List<Order>> List(Guid? userId) => db.Orders.AsNoTracking().Include(x => x.Items)
        .Where(x => userId == null || x.UserId == userId).OrderByDescending(x => x.CreatedAt).ToListAsync();

    public async Task<Order> Checkout(Guid userId)
    {
        var snapshot = await cart.Read(userId);
        if (snapshot.Items.Count == 0) throw new ShopConflict("Sepetin boş.");

        var order = await db.Orders.Include(x => x.Items).SingleOrDefaultAsync(
            x => x.UserId == userId && x.CartVersion == snapshot.Version);
        if (order is not null) return order;

        var ids = snapshot.Items.Keys.ToArray();
        var products = await db.Products.Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id);
        if (snapshot.Items.Any(item => !products.TryGetValue(item.Key, out var product) || product.Stock < item.Value))
            throw new ShopConflict("Sepette stokta bulunmayan ürün var.");

        order = new Order
        {
            UserId = userId, CartVersion = snapshot.Version,
            TotalAmount = snapshot.Items.Sum(item => products[item.Key].Price * item.Value)
        };
        foreach (var (id, quantity) in snapshot.Items)
            order.Items.Add(new OrderItem { OrderId = order.Id, ProductId = id, Quantity = quantity, UnitPrice = products[id].Price });
        db.Orders.Add(order);
        try
        {
            await db.Save();
            return order;
        }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            return await db.Orders.Include(x => x.Items).SingleOrDefaultAsync(
                x => x.UserId == userId && x.CartVersion == snapshot.Version) ?? throw new ShopConflict("Sipariş kaydedilemedi.");
        }
    }

    public async Task<Order?> UpdateStatus(Guid id, OrderStatus status)
    {
        var order = await db.Orders.FindAsync(id);
        if (order is null) return null;
        try { order.TransitionTo(status); }
        catch (InvalidOperationException error) { throw new ShopConflict(error.Message); }
        await db.Save();
        return order;
    }

    public async Task Handle(string operation, OrderCreatedEvent message)
    {
        if (operation == "stock")
        {
            await ProcessStock(message);
            return;
        }

        var order = await db.Orders.SingleAsync(x => x.Id == message.OrderId);
        if (!order.StockProcessed || order.Status == OrderStatus.Cancelled) return;
        if (operation == "cart")
        {
            await cart.ClearIfVersion(message.UserId, message.CartVersion);
            return;
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        var changed = await db.Orders.Where(x => x.Id == order.Id && !x.ConfirmationSent)
            .ExecuteUpdateAsync(update => update.SetProperty(x => x.ConfirmationSent, true));
        if (changed != 0)
        {
            var user = await db.Users.SingleAsync(x => x.Id == order.UserId);
            await mail.Send(user.Email, "Siparişin alındı", $"<p>Sipariş numaran <strong>{order.Id}</strong>.</p><p>Toplam {order.TotalAmount:F2} TL.</p>");
        }
        await tx.CommitAsync();
    }

    private async Task ProcessStock(OrderCreatedEvent message)
    {
        var order = await db.Orders.Include(x => x.Items).SingleAsync(x => x.Id == message.OrderId);
        if (!order.StockProcessed)
        {
            var ids = order.Items.Select(x => x.ProductId).ToArray();
            var products = await db.Products.Where(x => ids.Contains(x.Id)).OrderBy(x => x.Id).ToDictionaryAsync(x => x.Id);
            if (order.Items.Any(item => !products.TryGetValue(item.ProductId, out var product) || product.Stock < item.Quantity))
                order.RejectForInsufficientStock();
            else
                foreach (var item in order.Items)
                    products[item.ProductId].DeductStock(item.Quantity);
            order.StockProcessed = true;
            await db.Save();
        }
        if (order.Status == OrderStatus.Cancelled) return;
        await cache.Remove(CatalogService.ProductListKey);
        await bus.Publish("accepted", message, 0, default);
    }
}

public sealed class ShopConflict(string message) : Exception(message);
