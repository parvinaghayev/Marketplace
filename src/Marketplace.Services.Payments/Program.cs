using Marketplace.Services.Payments.Data.Conetxts;
using Marketplace.Services.Payments.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using Serilog.Sinks.Elasticsearch;
using System.Diagnostics;

internal class Program
{
    public Program()
    {
    }

    private static void Main(string[] args)
    {

        ////loggin
        //var env = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") ?? "Development";
        //var serviceName = Environment.GetEnvironmentVariable("SERVICE_NAME") ?? "orders-service";

        //Log.Logger = new LoggerConfiguration()
        //    .MinimumLevel.Information()
        //    .Enrich.FromLogContext()
        //    .Enrich.WithEnvironmentName()
        //    .Enrich.WithThreadId()
        //    .Enrich.WithProperty("service.name", serviceName)
        //    .Enrich.WithProperty("deployment.environment", env)
        //    // trace-id/span-id enrich
        //    .Enrich.WithProperty("trace.id", Activity.Current?.TraceId.ToString())
        //    .Enrich.WithProperty("span.id", Activity.Current?.SpanId.ToString())
        //    .WriteTo.Console()
        //    .WriteTo.Elasticsearch(new ElasticsearchSinkOptions(new Uri(
        //        Environment.GetEnvironmentVariable("ELASTIC_URL") ?? "http://localhost:9200"))
        //    {
        //        AutoRegisterTemplate = true,
        //        IndexFormat = $"{serviceName}-logs-{DateTime.UtcNow:yyyy.MM.dd}"
        //    })
        //    .CreateLogger();

        var builder = Host.CreateApplicationBuilder(args);


        //open telemtery
        // gRPC (h2c) üçün
        AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);

        // ==== ENV ====
        var serviceName = Environment.GetEnvironmentVariable("SERVICE_NAME") ?? "payments-service";
        var otlp = Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT") ?? "http://localhost:4317";

        // ==== OpenTelemetry ====
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r
                .AddService(serviceName: serviceName, serviceVersion: "1.0.0")
                .AddAttributes(new[]
                {
            new KeyValuePair<string, object>("service.namespace", "marketplace"),
            new KeyValuePair<string, object>("deployment.environment", builder.Environment.EnvironmentName)
                }))
            .WithTracing(t => t
                .SetSampler(new AlwaysOnSampler())
                .AddAspNetCoreInstrumentation(o => o.RecordException = true)
                .AddHttpClientInstrumentation(o => o.RecordException = true)
                .AddOtlpExporter(o =>
                {
                    o.Endpoint = new Uri(otlp);               // Jaeger OTLP gRPC
                    o.Protocol = OtlpExportProtocol.Grpc;
                })
                .AddConsoleExporter()                         // DEV diaqnostika
            );


        Console.WriteLine($"[OTEL] service.name={serviceName}");
        Console.WriteLine($"[OTEL] otlp={otlp}");

        builder.Services.Configure<RabbitOptions>(builder.Configuration.GetSection("Rabbit"));
        builder.Services.AddHostedService<Worker>();

        builder.Services.AddDbContext<PaymentsDbContext>(o =>
            o.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(o => { o.SingleLine = true; o.TimestampFormat = "HH:mm:ss "; });
        builder.Logging.SetMinimumLevel(LogLevel.Information);

        //dispatcher for otubox table
        builder.Services.AddHostedService<PaymentsOutboxDispatcher>();
        var host = builder.Build();

        host.Run();
    }
}