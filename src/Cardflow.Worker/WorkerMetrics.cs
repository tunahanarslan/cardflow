using System.Globalization;
using Cardflow.Core.Rules;
using Cardflow.Data;
using Prometheus;

namespace Cardflow.Worker;

public static class WorkerMetrics
{
    private static readonly Counter Decisions = Metrics.CreateCounter(
        "cardflow_decisions_total",
        "Decisions written to the database.",
        "outcome", "reason");

    private static readonly Counter Messages = Metrics.CreateCounter(
        "cardflow_messages_total",
        "Messages read from Kafka, by what happened to them.",
        "result");

    private static readonly Histogram ProcessingTime = Metrics.CreateHistogram(
        "cardflow_processing_seconds",
        "Time the worker spent on one message, including the database.",
        new HistogramConfiguration { Buckets = Histogram.ExponentialBuckets(0.001, 2, 12) });

    private static readonly Histogram DecisionDelay = Metrics.CreateHistogram(
        "cardflow_decision_delay_seconds",
        "Time between the API accepting a payment and the decision.",
        new HistogramConfiguration { Buckets = Histogram.ExponentialBuckets(0.005, 2, 14) });

    private static readonly Gauge Lag = Metrics.CreateGauge(
        "cardflow_consumer_lag",
        "Messages in the partition that this worker has not processed yet.",
        "partition");

    /// <summary>
    /// Call once at startup. Prometheus needs to see a counter at 0 first:
    /// a counter that appears with the value 1 looks like no change.
    /// </summary>
    public static void StartAtZero()
    {
        Decisions.WithLabels("approved", "none");
        foreach (var reason in DeclineReasons.All)
        {
            Decisions.WithLabels("declined", reason);
        }

        foreach (var result in (string[])["decided", "already_decided", "dead_lettered", "retried"])
        {
            Messages.WithLabels(result);
        }
    }

    public static IDisposable MeasureProcessing() => ProcessingTime.NewTimer();

    public static void CountMessage(string result) => Messages.WithLabels(result).Inc();

    public static void CountDecision(TransactionDecision decision, DateTimeOffset createdAt)
    {
        Decisions.WithLabels(decision.Approved ? "approved" : "declined", decision.Reason ?? "none").Inc();
        DecisionDelay.Observe((decision.DecidedAt - createdAt).TotalSeconds);
    }

    public static void SetLag(int partition, long messages) => Lag.WithLabels(Label(partition)).Set(messages);

    public static void ForgetLag(int partition) => Lag.RemoveLabelled(Label(partition));

    private static string Label(int partition) => partition.ToString(CultureInfo.InvariantCulture);
}
