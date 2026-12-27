using Cardflow.Worker;
using Prometheus;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddDecisionWorker(builder.Configuration);
builder.Services.AddMetricServer(options => options.Port = 8081);

// Only this project's metrics and the basic process metrics, not everything .NET can measure.
Metrics.SuppressDefaultMetrics(new SuppressDefaultMetricOptions { SuppressEventCounters = true, SuppressMeters = true });
WorkerMetrics.StartAtZero();

await builder.Build().RunAsync();
