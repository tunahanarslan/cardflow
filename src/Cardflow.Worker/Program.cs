using Cardflow.Worker;
using Prometheus;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddDecisionWorker(builder.Configuration);
builder.Services.AddMetricServer(options => options.Port = 8081);

await builder.Build().RunAsync();
