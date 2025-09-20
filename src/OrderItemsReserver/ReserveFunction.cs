using System.Net;
using System.Text;
using System.Text.Json;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OrderItemsReserver.Models;

namespace OrderItemsReserver;

public class ReserveFunction
{
    private readonly BlobServiceClient _blobServiceClient;
    private readonly IOptions<OrdersOptions> _options;
    private readonly ILogger<ReserveFunction> _logger;
    private readonly IHttpClientFactory _httpClientFactory;

    public ReserveFunction(
        BlobServiceClient blobServiceClient,
        IOptions<OrdersOptions> options,
        ILogger<ReserveFunction> logger,
        IHttpClientFactory httpClientFactory)
    {
        _blobServiceClient = blobServiceClient;
        _options = options;
        _logger = logger;
        _httpClientFactory = httpClientFactory;
    }

    [Function("Reserve")]
    public async Task<HttpResponseData> Run(
        [HttpTrigger(AuthorizationLevel.Function, "post")] HttpRequestData req)
    {
        OrderRequest? request = null;
        try
        {
            request = await JsonSerializer.DeserializeAsync<OrderRequest>(
                req.Body,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            if (request is null || request.Items is null || request.Items.Count == 0)
            {
                var bad = req.CreateResponse(HttpStatusCode.BadRequest);
                await bad.WriteStringAsync("Invalid payload. Expected { orderId, items[{itemId, quantity}] }.");
                return bad;
            }

            var minimal = new
            {
                orderId = request.OrderId,
                items = request.Items.Select(i => new { itemId = i.ItemId, quantity = i.Quantity })
            };

            var bytes = JsonSerializer.SerializeToUtf8Bytes(minimal, new JsonSerializerOptions { WriteIndented = true });
            var fileName = $"order-{request.OrderId}-{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}.json";

            var container = _blobServiceClient.GetBlobContainerClient(_options.Value.ContainerName);
            await container.CreateIfNotExistsAsync(PublicAccessType.None);

            // Retry policy: up to 3 attempts with exponential backoff
            var attempts = 0;
            var lastException = default(Exception);
            while (attempts < 3)
            {
                attempts++;
                try
                {
                    using var ms = new MemoryStream(bytes);
                    await container.UploadBlobAsync(fileName, ms);

                    var ok = req.CreateResponse(HttpStatusCode.Created);
                    await ok.WriteStringAsync(fileName);
                    return ok;
                }
                catch (RequestFailedException ex) when (IsTransient(ex))
                {
                    lastException = ex;
                    var delay = TimeSpan.FromMilliseconds(Math.Pow(2, attempts) * 200); // 200ms, 400ms, 800ms
                    _logger.LogWarning(ex, "Transient blob upload failure (attempt {Attempt}/3). Retrying in {Delay}...", attempts, delay);
                    await Task.Delay(delay);
                }
                catch (Exception ex)
                {
                    lastException = ex;
                    _logger.LogError(ex, "Blob upload failed (attempt {Attempt}/3).", attempts);
                    // Only retry on transient errors; for other exceptions, break and go to fallback
                    break;
                }
            }

            // Fallback: send to Logic App/email webhook if configured
            await TriggerFallbackAsync(request, lastException);

            var err = req.CreateResponse(HttpStatusCode.InternalServerError);
            await err.WriteStringAsync("Failed to process order.");
            return err;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to reserve items.");
            // Try fallback as well if we parsed the request
            if (request != null)
            {
                await TriggerFallbackAsync(request, ex);
            }
            var err = req.CreateResponse(HttpStatusCode.InternalServerError);
            await err.WriteStringAsync("Failed to process order.");
            return err;
        }
    }

    private static bool IsTransient(RequestFailedException ex)
    {
        // Consider 5xx and some 408/429 as transient
        if (ex.Status >= 500) return true;
        return ex.Status is 408 or 429;
    }

    private async Task TriggerFallbackAsync(OrderRequest request, Exception? lastError)
    {
        try
        {
            var webhook = _options.Value.FallbackWebhookUrl;
            if (string.IsNullOrWhiteSpace(webhook))
            {
                _logger.LogWarning("Fallback webhook URL is not configured. Skipping fallback notification for order {OrderId}.", request.OrderId);
                return;
            }

            var client = _httpClientFactory.CreateClient();
            var payload = new
            {
                orderId = request.OrderId,
                items = request.Items.Select(i => new { itemId = i.ItemId, quantity = i.Quantity }),
                error = lastError?.ToString()
            };

            using var message = new HttpRequestMessage(HttpMethod.Post, webhook)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };

            using var response = await client.SendAsync(message);
            if (!response.IsSuccessStatusCode)
            {
                var respText = await response.Content.ReadAsStringAsync();
                _logger.LogError("Fallback webhook failed: {Status} {Body}", (int)response.StatusCode, respText);
            }
            else
            {
                _logger.LogInformation("Fallback webhook triggered for order {OrderId}.", request.OrderId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Fallback webhook invocation threw an exception for order {OrderId}.", request.OrderId);
        }
    }
}
