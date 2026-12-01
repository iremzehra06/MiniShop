using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MiniShop.Application;
using MiniShop.Domain;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace MiniShop.Infrastructure;

public sealed class OrdersBus(ConnectionFactory factory) : IEventBus
{
    public const string Exchange = "minishop.orders";
    public const string DeadExchange = "minishop.orders.dead";
    public static readonly string[] Operations = ["stock", "mail", "cart"];

    public static async Task Configure(IChannel channel, CancellationToken ct)
    {
        await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Topic, durable: true, cancellationToken: ct);
        await channel.ExchangeDeclareAsync(DeadExchange, ExchangeType.Direct, durable: true, cancellationToken: ct);
        foreach (var operation in Operations)
        {
            var queue = Queue(operation);
            await channel.QueueDeclareAsync(queue, true, false, false,
                new Dictionary<string, object?> { ["x-dead-letter-exchange"] = DeadExchange }, cancellationToken: ct);
            await channel.QueueBindAsync(queue, Exchange, operation == "stock" ? "created" : "accepted", cancellationToken: ct);
            await channel.QueueBindAsync(queue, Exchange, $"retry.{operation}", cancellationToken: ct);
            await channel.QueueDeclareAsync(queue + ".dead", true, false, false, cancellationToken: ct);
            foreach (var key in new[] { operation == "stock" ? "created" : "accepted", $"retry.{operation}" })
                await channel.QueueBindAsync(queue + ".dead", DeadExchange, key, cancellationToken: ct);
        }
    }

    public static string Queue(string operation) => $"minishop.order.{operation}";

    public Task Publish(OrderCreatedEvent message, CancellationToken cancellationToken = default) =>
        Publish("created", message, 0, cancellationToken);

    public async Task Publish(string key, OrderCreatedEvent message, int attempts, CancellationToken ct)
    {
        await using var connection = await factory.CreateConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(new CreateChannelOptions(true, true), ct);
        await Configure(channel, ct);
        var properties = new BasicProperties
        {
            Persistent = true,
            MessageId = message.OrderId.ToString(),
            Headers = new Dictionary<string, object?> { ["attempts"] = attempts }
        };
        await channel.BasicPublishAsync(Exchange, key, true, properties, JsonSerializer.SerializeToUtf8Bytes(message), ct);
    }
}

public sealed class OrderWorker(ConnectionFactory factory, OrdersBus bus, IServiceScopeFactory scopes,
    ILogger<OrderWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var connection = await factory.CreateConnectionAsync(ct);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
                await OrdersBus.Configure(channel, ct);
                await channel.BasicQosAsync(0, 1, false, ct);
                foreach (var operation in OrdersBus.Operations)
                {
                    var consumer = new AsyncEventingBasicConsumer(channel);
                    consumer.ReceivedAsync += (_, e) => Handle(channel, operation, e, ct);
                    await channel.BasicConsumeAsync(OrdersBus.Queue(operation), false, consumer, cancellationToken: ct);
                }
                while (connection.IsOpen && channel.IsOpen)
                    await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                log.LogWarning(error, "RabbitMQ worker will reconnect.");
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
    }

    private async Task Handle(IChannel channel, string operation, BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        OrderCreatedEvent? message = null;
        try
        {
            message = JsonSerializer.Deserialize<OrderCreatedEvent>(delivery.Body.Span)
                ?? throw new JsonException("Missing order message.");
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IOrderConsumer>().Handle(operation, message);
            await channel.BasicAckAsync(delivery.DeliveryTag, false, ct);
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            log.LogWarning(error, "Order operation {Operation} failed for {OrderId}", operation, message?.OrderId);
            var attempts = delivery.BasicProperties.Headers?.TryGetValue("attempts", out var raw) == true && raw is int count ? count : 0;
            if (message is null || attempts >= 3)
            {
                await channel.BasicNackAsync(delivery.DeliveryTag, false, false, ct);
                return;
            }
            await Task.Delay(TimeSpan.FromSeconds(attempts + 1), ct);
            try
            {
                await bus.Publish($"retry.{operation}", message, attempts + 1, ct);
                await channel.BasicAckAsync(delivery.DeliveryTag, false, ct);
            }
            catch (Exception publishError) when (!ct.IsCancellationRequested)
            {
                log.LogWarning(publishError, "Could not publish order retry");
                await channel.BasicNackAsync(delivery.DeliveryTag, false, true, ct);
            }
        }
    }
}
