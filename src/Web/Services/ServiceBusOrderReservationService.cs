using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;

namespace Microsoft.eShopWeb.Web.Services;

/// <summary>
/// IOrderReservationService implementation that publishes to Azure Service Bus.
/// </summary>
public sealed class ServiceBusOrderReservationService : IOrderReservationService
{
    private readonly ServiceBusReserveOrderPublisher _publisher;
    private readonly ILogger<ServiceBusOrderReservationService> _logger;

    public ServiceBusOrderReservationService(ServiceBusReserveOrderPublisher publisher, ILogger<ServiceBusOrderReservationService> logger)
    {
        _publisher = publisher;
        _logger = logger;
    }

    public async Task NotifyAsync(Order order, CancellationToken cancellationToken = default)
    {
        try
        {
            await _publisher.PublishAsync(order, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to publish reservation message for order {OrderId}", order.Id);
        }
    }
}
