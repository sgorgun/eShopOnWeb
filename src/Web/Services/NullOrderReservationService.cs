using System.Threading;
using System.Threading.Tasks;
using Microsoft.eShopWeb.ApplicationCore.Entities.OrderAggregate;
using Microsoft.eShopWeb.ApplicationCore.Interfaces;

namespace Microsoft.eShopWeb.Web.Services;

public sealed class NullOrderReservationService : IOrderReservationService
{
    public Task NotifyAsync(Order order, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
