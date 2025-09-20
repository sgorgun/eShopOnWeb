namespace Microsoft.eShopWeb.Web.Services;

public interface IReserveOrderPublisher
{
    Task PublishAsync(ReserveOrderItemsCommand cmd, CancellationToken ct = default);
}

public sealed record ReserveOrderItemsCommand(
    string OrderId,
    string CustomerEmail,
    IReadOnlyCollection<OrderItemDto> Items);

public sealed record OrderItemDto(int ItemId, int Quantity);
