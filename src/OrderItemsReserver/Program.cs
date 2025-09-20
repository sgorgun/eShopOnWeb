using Azure.Storage.Blobs;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using OrderItemsReserver.Models;

var host = new HostBuilder()
    .ConfigureFunctionsWebApplication()
    .ConfigureServices((ctx, services) =>
    {
        // BlobServiceClient from configuration
        var blobCs = ctx.Configuration["Blob:ConnectionString"]
                     ?? throw new InvalidOperationException("Blob:ConnectionString is missing");
        services.AddSingleton(new BlobServiceClient(blobCs));

        // Bind OrdersOptions from configuration (Orders:ContainerName)
        services.Configure<OrdersOptions>(ctx.Configuration.GetSection("Orders"));
    })
    .Build();

await host.RunAsync();
