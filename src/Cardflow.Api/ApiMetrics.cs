using Prometheus;

namespace Cardflow.Api;

public static class ApiMetrics
{
    private static readonly Counter Received = Metrics.CreateCounter(
        "cardflow_transactions_received_total",
        "Payments sent to the API, by what happened to them.",
        "result");

    /// <summary>
    /// Call once at startup. Prometheus needs to see a counter at 0 first:
    /// a counter that appears with the value 1 looks like no change.
    /// </summary>
    public static void StartAtZero()
    {
        foreach (var result in (string[])["accepted", "replayed", "rejected", "publish_failed"])
        {
            Received.WithLabels(result);
        }
    }

    public static void CountReceived(string result) => Received.WithLabels(result).Inc();
}
