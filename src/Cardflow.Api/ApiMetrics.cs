using Prometheus;

namespace Cardflow.Api;

public static class ApiMetrics
{
    private static readonly Counter Received = Metrics.CreateCounter(
        "cardflow_transactions_received_total",
        "Payments sent to the API, by what happened to them.",
        "result");

    public static void CountReceived(string result) => Received.WithLabels(result).Inc();
}
