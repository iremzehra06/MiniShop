using Microsoft.EntityFrameworkCore;
using MiniShop.Application;
using MiniShop.Domain;
using MiniShop.Persistence;

namespace MiniShop.API;

public sealed class OrderDispatcher(IServiceScopeFactory scopes, ILogger<OrderDispatcher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(2));
        while (await timer.WaitForNextTickAsync(ct))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ShopDb>();
                var bus = scope.ServiceProvider.GetRequiredService<IEventBus>();
                var pending = await db.Orders.AsNoTracking().Where(x => !x.EventDispatched)
                    .OrderBy(x => x.CreatedAt).Take(100).ToListAsync(ct);
                foreach (var order in pending)
                {
                    await bus.Publish(new OrderCreatedEvent(order.Id, order.UserId, order.CartVersion), ct);
                    await db.Orders.Where(x => x.Id == order.Id)
                        .ExecuteUpdateAsync(update => update.SetProperty(x => x.EventDispatched, true), ct);
                }
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(error, "Order dispatch will retry.");
            }
        }
    }
}
