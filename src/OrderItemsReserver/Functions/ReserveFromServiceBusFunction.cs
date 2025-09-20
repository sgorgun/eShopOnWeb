using System.Text;
using System.Text.Json;
using Azure.Storage.Blobs;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OrderItemsReserver.Models;
using Polly;
using Polly.Retry;

namespace OrderItemsReserver;

public class ReserveFromServiceBusFunction
{
    private readonly BlobContainerClient _container;
    private readonly ILogger<ReserveFromServiceBusFunction> _logger;
    private readonly string _fallbackUrl;
    private readonly HttpClient _httpClient = new();
    private readonly AsyncRetryPolicy _retry;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    public ReserveFromServiceBusFunction(
        BlobServiceClient blobServiceClient,
        IConfiguration cfg,
        ILogger<ReserveFromServiceBusFunction> logger)
    {
        _logger = logger;

        var containerName = cfg["Blob:Container"] ?? "orders";
        _container = blobServiceClient.GetBlobContainerClient(containerName);
        _container.CreateIfNotExists();

        _fallbackUrl = cfg["Fallback:LogicAppUrl"] ?? string.Empty;

        // 3 attempts: 2s, 4s, 8s
        _retry = Policy
            .Handle<Exception>()
            .WaitAndRetryAsync(3, attempt => TimeSpan.FromSeconds(Math.Pow(2, attempt)),
                (ex, ts, attempt, _) =>
                    _logger.LogWarning(ex, "Upload attempt {Attempt} failed. Retrying in {Delay}s", attempt, ts.TotalSeconds));
    }

    [Function("ReserveFromServiceBus")]
    public async Task RunAsync(
        [ServiceBusTrigger("%ServiceBusQueueName%", Connection = "ServiceBusConnection")]
        string body)
    {
        OrderRequest? request = null;

        try
        {
            request = JsonSerializer.Deserialize<OrderRequest>(body, JsonOpts);
            if (request is null || request.Items is null || request.Items.Count == 0)
                throw new InvalidOperationException("Invalid payload. Expected { orderId, items[{itemId, quantity}] }.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to deserialize Service Bus message: {Body}", body);
            throw; // goes to DLQ
        }

        var minimal = new
        {
            orderId = request.OrderId,
            items = request.Items.Select(i => new { itemId = i.ItemId, quantity = i.Quantity }),
            createdAt = DateTimeOffset.UtcNow
        };

        var blobName = $"{DateTimeOffset.UtcNow:yyyy/MM/dd}/order-{request.OrderId}.json";
        var targetBlob = _container.GetBlobClient(blobName);

        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(minimal, new JsonSerializerOptions { WriteIndented = true });
            await _retry.ExecuteAsync(async () =>
            {
                using var ms = new MemoryStream(bytes);
                await targetBlob.UploadAsync(ms, overwrite: true);
            });

            _logger.LogInformation("Uploaded blob {BlobName} for order {OrderId}", blobName, request.OrderId);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Uploading to Blob failed for order {OrderId}. Triggering fallback.", request.OrderId);
            await SendFallbackAsync(request, ex);
        }
    }

    private async Task SendFallbackAsync(OrderRequest request, Exception ex)
    {
        if (string.IsNullOrWhiteSpace(_fallbackUrl))
        {
            _logger.LogWarning("Fallback:LogicAppUrl not configured; skipping fallback for order {OrderId}", request.OrderId);
            return;
        }

        var payload = new
        {
            orderId = request.OrderId,
            items = request.Items.Select(i => new { itemId = i.ItemId, quantity = i.Quantity }),
            error = ex.Message,
            occurredAt = DateTimeOffset.UtcNow
        };

        using var content = new StringContent(JsonSerializer.Serialize(payload, JsonOpts), Encoding.UTF8, "application/json");
        using var resp = await _httpClient.PostAsync(_fallbackUrl, content);
        if (!resp.IsSuccessStatusCode)
        {
            _logger.LogError("Fallback Logic App returned {Status}: {Text}", (int)resp.StatusCode, await resp.Content.ReadAsStringAsync());
        }
        else
        {
            _logger.LogInformation("Fallback requested for order {OrderId}", request.OrderId);
        }
    }
}
