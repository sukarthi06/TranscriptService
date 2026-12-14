using Azure.Storage.Blobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IO;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using RecordingGrpcService.Grpc.Protos;
using TranscriptService.Infrastructure.Grpc;
using TranscriptService.Infrastructure.Interfaces;
using TranscriptService.Infrastructure.Mappers;
using TranscriptService.Infrastructure.Services;

namespace TranscriptService.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)

    {
        #region RabbitMq

        services.AddSingleton<IMessageConsumer>(sp =>
            RabbitMqConsumer.CreateAsync(
                sp.GetRequiredService<IConfiguration>(),
                sp.GetRequiredService<ILogger<RabbitMqConsumer>>()
            ).GetAwaiter().GetResult());

        services.AddSingleton<IMessagePublisher>(sp =>
            RabbitMqPublisher.CreateAsync(
                sp.GetRequiredService<IConfiguration>(),
                sp.GetRequiredService<ILogger<RabbitMqPublisher>>()
            ).GetAwaiter().GetResult());

        #endregion

        services.AddSingleton<RecyclableMemoryStreamManager>(_ =>
            new RecyclableMemoryStreamManager(new RecyclableMemoryStreamManager.Options
            {                
                BlockSize = 1024 * 1024,          // 1MB pooled blocks
                LargeBufferMultiple = 1024 * 1024,
                MaximumBufferSize = 5 * 1024 * 1024,
                AggressiveBufferReturn = true
            }));

        #region "Grpc"

        services.AddOptions<GrpcAuthOptions>()
            .Bind(configuration.GetSection(GrpcAuthOptions.SectionName))
            .Validate(o => !string.IsNullOrWhiteSpace(o.Secret),
                "GrpcAuth:Secret is missing (Key Vault secret GrpcAuth--Secret).")
            .ValidateOnStart();
        services.AddTransient<GrpcSecretClientInterceptor>();

        services.AddGrpcClient<RecordingChunkService.RecordingChunkServiceClient>(o =>
        {
            o.Address = new Uri(configuration["RecordingGrpcService:Address"]!);
        })
        .AddInterceptor<GrpcSecretClientInterceptor>();

        services.AddGrpcClient<RecordingService.RecordingServiceClient>(o =>
        {
            o.Address = new Uri(configuration["RecordingGrpcService:Address"]!);
        })
        .AddInterceptor<GrpcSecretClientInterceptor>();

        services.AddSingleton<RecordingChunkMapper>();
        services.AddSingleton<RecordingMapper>();

        services.AddScoped<IRecordingChunkGrpcClient, RecordingChunkGrpcClient>();
        services.AddScoped<IRecordingSessionGrpcClient, RecordingSessionGrpcClient>();

        #endregion

        #region "Blob"

        services.Configure<AzureBlobStorageOptions>(
            configuration.GetSection(AzureBlobStorageOptions.SectionName));
        services.AddSingleton<BlobServiceClient>(sp =>
            new BlobServiceClient(configuration["Azure:StorageConnectionString"]));
        services.AddScoped<IAudioObjectStorage, AzureAudioObjectStorage>();

        #endregion

        return services;
    }

    public static IServiceCollection AddObservability(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var otlpEndpoint = configuration["Otlp:Endpoint"] ?? "http://localhost:4317";
        var otlpProtocol = configuration["Otlp:Protocol"] ?? "grpc";
        var otlpHeaders = configuration["Otlp:Headers"];
        var serviceName = configuration["Serilog:Properties:Application"] ?? "TranscriptService";
        var exportProtocol = otlpProtocol.Equals("http/protobuf", StringComparison.OrdinalIgnoreCase)
            ? OtlpExportProtocol.HttpProtobuf
            : OtlpExportProtocol.Grpc;

        var tracesEndpoint = new Uri(configuration["Otlp:TracesEndpoint"] ?? otlpEndpoint);
        var metricsEndpoint = new Uri(configuration["Otlp:MetricsEndpoint"] ?? otlpEndpoint);

        void ConfigureTraceExporter(OtlpExporterOptions otlp)
        {
            otlp.Endpoint = tracesEndpoint;
            otlp.Protocol = exportProtocol;
            if (!string.IsNullOrEmpty(otlpHeaders))
                otlp.Headers = otlpHeaders;
        }

        void ConfigureMetricExporter(OtlpExporterOptions otlp)
        {
            otlp.Endpoint = metricsEndpoint;
            otlp.Protocol = exportProtocol;
            if (!string.IsNullOrEmpty(otlpHeaders))
                otlp.Headers = otlpHeaders;
        }

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource
                .AddService(serviceName: serviceName))
            .WithTracing(tracing => tracing
                .AddHttpClientInstrumentation()
                .AddOtlpExporter(ConfigureTraceExporter))
            .WithMetrics(metrics => metrics
                .AddHttpClientInstrumentation()
                .AddRuntimeInstrumentation()
                .AddOtlpExporter(ConfigureMetricExporter));

        return services;
    }
}
