using FluentValidation;
using Marketplace.Services.Orders.Data.Contexts;
using Marketplace.Services.Orders.Endpoints;
using Marketplace.Services.Orders.Messaging;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Serilog;
using System.Diagnostics;

//logging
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

var builder = WebApplication.CreateBuilder(args);


// open telemetry
AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);

var serviceName = "orders-service";
var otlp = "http://localhost:4317";

builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService(serviceName: serviceName, serviceVersion: "1.0.0")
        .AddAttributes(new[]
        {
            new KeyValuePair<string, object>("service.namespace","marketplace"),
            new KeyValuePair<string, object>("deployment.environment", builder.Environment.EnvironmentName),
        }))
    .WithTracing(t => t
        .AddAspNetCoreInstrumentation(o => o.RecordException = true)
        .AddHttpClientInstrumentation(o => o.RecordException = true)
        .AddSource("Payments.Messaging", "Orders.Messaging")
        .AddOtlpExporter(o =>
        {
            o.Endpoint = new Uri(otlp);          // http://localhost:4317
            o.Protocol = OtlpExportProtocol.Grpc; // <-- HTTP yox, gRPC
        })
        .AddConsoleExporter()
    );
//.WithMetrics(m => m
//   .AddAspNetCoreInstrumentation()
//   .AddHttpClientInstrumentation()
//   .AddRuntimeInstrumentation()
//   .AddProcessInstrumentation()
//   .AddPrometheusExporter()); 
Console.WriteLine($"[OTEL] service.name={serviceName}");
Console.WriteLine($"[OTEL] otlp={otlp}");

//var serviceName = Environment.GetEnvironmentVariable("SERVICE_NAME") ?? "orders-service";
//var otlp = Environment.GetEnvironmentVariable("OTEL_EXPORTER_OTLP_ENDPOINT") ?? "http://localhost:4318";

//builder.Services.AddOpenTelemetry()
//    .ConfigureResource(r => r
//        .AddService(serviceName: serviceName, serviceVersion: "1.0.0")
//        .AddAttributes(new[]
//        {
//            new KeyValuePair<string, object>("service.namespace", "marketplace"),
//            new KeyValuePair<string, object>("deployment.environment", builder.Environment.EnvironmentName)
//        }))
//    .WithTracing(t => t
//        .AddAspNetCoreInstrumentation(o =>
//        {
//            o.RecordException = true;
//            o.EnrichWithHttpRequest = (activity, req) =>
//            {
//                if (req.Headers.TryGetValue("X-Correlation-Id", out var c))
//                    Activity.Current?.SetBaggage("correlation.id", c!);
//            };
//        })
//        .AddHttpClientInstrumentation(opt => opt.RecordException = true)
//        .AddSource("Payments.Messaging", "Orders.Messaging")
//        .AddOtlpExporter(o =>
//        {
//            o.Endpoint = new Uri(otlp);
//            o.Protocol = OpenTelemetry.Exporter.OtlpExportProtocol.HttpProtobuf;
//        })
//        .AddConsoleExporter());  // <-- diaqnostika


builder.Host.UseSerilog();

// swagger
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Rabbit options + publisher
builder.Services.Configure<RabbitOptions>(builder.Configuration.GetSection("Rabbit"));
builder.Services.AddSingleton<IRabbitPublisher, RabbitPublisher>();

//ef
builder.Services.AddDbContext<OrdersDbContext>(opt =>
    opt.UseNpgsql(builder.Configuration.GetConnectionString("Default")));

//validators
builder.Services.AddValidatorsFromAssemblyContaining<
    Marketplace.Services.Orders.Application.Validation.CreateOrderRequestValidator>();

//problem details
builder.Services.AddProblemDetails();

// Dispatcher
builder.Services.AddHostedService<OutboxDispatcher>();

//payment consumer
builder.Services.Configure<PaymentsConsumerOptions>(builder.Configuration.GetSection("PaymentsConsumer"));
builder.Services.AddHostedService<PaymentsConsumer>();

var app = builder.Build();
app.UseExceptionHandler();
app.UseSwagger();
app.UseSwaggerUI();

app.MapGet("/health", () => "ok");
app.MapOrderEndpoints();
//test
app.MapGet("/test-trace", async () =>
{
    using var a = new Activity("ManualSpan-Work").Start();
    await Task.Delay(250);
    a?.Stop();
    return Results.Ok(new { ok = true });
});


//for metric
app.MapGet("/health/live", () => Results.Text("OK"));

app.Use(async (ctx, next) =>
{
    var cid = ctx.Request.Headers["X-Correlation-Id"].FirstOrDefault()
              ?? Guid.NewGuid().ToString("N");

    Activity.Current?.SetBaggage("correlation.id", cid);
    System.Diagnostics.Activity.Current?.SetTag("correlation.id", cid);

    // Serilog varsa loglara düşəcək
    using (Serilog.Context.LogContext.PushProperty("correlation_id", cid))
    {
        ctx.Response.Headers["X-Correlation-Id"] = cid;
        await next();
    }
});


app.Run();
