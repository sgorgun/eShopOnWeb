using System.Text.Json;
using Azure.Storage.Blobs;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;

namespace DeliveryOrderProcessor;

public class ReserveFromServiceBus
{
    private readonly BlobServiceClient _blobServiceClient;
    private readonly ILogger _logger;

    public ReserveFromServiceBus(BlobServiceClient blobServiceClient, ILoggerFactory loggerFactory)
    {
        _blobServiceClient = blobServiceClient;
        _logger = loggerFactory.CreateLogger<ReserveFromServiceBus>();
    }

    [Function("ReserveFromServiceBus")]
    public async Task RunAsync(
        [ServiceBusTrigger("%ServiceBusQueueName%", Connection = "ServiceBusConnection")] string message)
    {
        _logger.LogInformation("Received message: {Message}", message);

        try
        {
            var containerName = Environment.GetEnvironmentVariable("Blob:Container") ?? "orders";
            var container = _blobServiceClient.GetBlobContainerClient(containerName);
            await container.CreateIfNotExistsAsync();

            var blobName = $"order-{Guid.NewGuid()}.json";
            var blob = container.GetBlobClient(blobName);

            await blob.UploadAsync(BinaryData.FromString(message));
            _logger.LogInformation("Uploaded {BlobName}", blobName);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to upload order to Blob");
            throw;
        }
    }
}
