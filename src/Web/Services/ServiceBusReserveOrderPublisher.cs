using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;

namespace Microsoft.eShopWeb.Web.Services;

/// <summary>
/// Publishes order-reservation messages to Azure Service Bus.
/// </summary>
public sealed class ServiceBusReserveOrderPublisher : IAsyncDisposable
{
    private readonly ServiceBusClient _client;
    private readonly ServiceBusSender _sender;

    public ServiceBusReserveOrderPublisher(string connectionString, string queueOrTopicName)
    {
        _client = new ServiceBusClient(connectionString);
        _sender = _client.CreateSender(queueOrTopicName);
    }

    public async Task PublishAsync(Order order, CancellationToken ct = default)
    {
        var payload = new
        {
            orderId = order.Id,
            items = order.OrderItems.Select(i => new { itemId = i.ItemOrdered.CatalogItemId, quantity = i.Units })
        };
        var json = JsonSerializer.Serialize(payload);
        var message = new ServiceBusMessage(json)
        {
            ContentType = "application/json"
        };
        await _sender.SendMessageAsync(message, ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _sender.DisposeAsync();
        await _client.DisposeAsync();
    }
}
