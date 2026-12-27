using System.Text.Json.Serialization;
using Cardflow.Api;
using Cardflow.Data;
using Confluent.Kafka;
using Microsoft.EntityFrameworkCore;
using Prometheus;

// Only this project's metrics and the basic process metrics, not everything .NET can measure.
Metrics.SuppressDefaultMetrics(new SuppressDefaultMetricOptions { SuppressEventCounters = true, SuppressMeters = true });
ApiMetrics.StartAtZero();

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddValidation();
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull);

builder.Services.AddDbContext<CardflowDbContext>((services, options) =>
    options.UseNpgsql(services.GetRequiredService<IConfiguration>().GetConnectionString("Postgres")));

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IProducer<string, byte[]>>(services =>
    new ProducerBuilder<string, byte[]>(new ProducerConfig
    {
        BootstrapServers = services.GetRequiredService<IConfiguration>()["Kafka:BootstrapServers"],
        Acks = Acks.All,
        EnableIdempotence = true,
        // Give up quickly. The caller gets a 503 and can safely send the same request again.
        MessageTimeoutMs = 5000,
    }).Build());
builder.Services.AddSingleton<ITransactionPublisher, KafkaTransactionPublisher>();
builder.Services.AddScoped<TransactionIntake>();
builder.Services.AddTransient<StartupTasks>();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseHttpMetrics();

app.MapTransactionEndpoints();
app.MapGet("/healthz", () => "ok");
app.MapMetrics();

// The API owns the database schema and the topics. The worker starts after the API is healthy.
using (var scope = app.Services.CreateScope())
{
    await scope.ServiceProvider.GetRequiredService<StartupTasks>().RunAsync();
}

await app.RunAsync();
