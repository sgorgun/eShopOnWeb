using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace Microsoft.eShopWeb.Web.Services;

public sealed class ServiceBusReserveOrderPublisher : IReserveOrderPublisher, IAsyncDisposable
{
    private readonly ServiceBusClient _client;
    private readonly ServiceBusSender _sender;
    private readonly ILogger<ServiceBusReserveOrderPublisher> _logger;

    public ServiceBusReserveOrderPublisher(IConfiguration cfg, ILogger<ServiceBusReserveOrderPublisher> logger)
    {
        _logger = logger;

        var cs = cfg["ServiceBus:ConnectionString"] ?? cfg["ServiceBus__ConnectionString"]
                 ?? throw new InvalidOperationException("Missing ServiceBus CS");
        var queue = cfg["ServiceBus:QueueName"] ?? cfg["ServiceBus__QueueName"]
                    ?? throw new InvalidOperationException("Missing ServiceBus QueueName");

        _client = new ServiceBusClient(cs);
        _sender = _client.CreateSender(queue);

        _logger.LogInformation("ServiceBus publisher ready. Queue: {Queue}", queue);
    }

    public async Task PublishAsync(ReserveOrderItemsCommand cmd, CancellationToken ct = default)
    {
        try
        {
            var json = JsonSerializer.Serialize(cmd, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var msg = new ServiceBusMessage(json)
            {
                MessageId = cmd.OrderId,
                ContentType = "application/json"
            };
            await _sender.SendMessageAsync(msg, ct);
            _logger.LogInformation("Sent SB message for Order {OrderId}", cmd.OrderId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send SB message for Order {OrderId}", cmd.OrderId);
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _sender.DisposeAsync();
        await _client.DisposeAsync();
    }
}
