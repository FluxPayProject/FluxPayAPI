#nullable enable

using MassTransit;
using Prometheus;

namespace FluxPayAPI.Consumer.Presentation;

internal sealed class MessageMetricsObserver : IReceiveObserver
{
    private static readonly Histogram ProcessingDuration = Metrics.CreateHistogram(
        "fluxpay_message_processing_duration_seconds",
        "Duration of Consumer handler attempts by queue and outcome.",
        new HistogramConfiguration
        {
            LabelNames = ["queue", "outcome"],
            Buckets = [0.005, 0.01, 0.025, 0.05, 0.1, 0.2, 0.5, 1, 2.5, 5, 10, 30]
        });

    private static readonly Counter TerminalFailures = Metrics.CreateCounter(
        "fluxpay_message_terminal_failures_total",
        "Receive failures after the retry pipeline by queue.",
        new CounterConfiguration { LabelNames = ["queue"] });

    public Task PreReceive(ReceiveContext context) => Task.CompletedTask;

    public Task PostReceive(ReceiveContext context) => Task.CompletedTask;

    public Task PostConsume<T>(ConsumeContext<T> context, TimeSpan duration, string consumerType) where T : class
    {
        if (GetQueue(context.ReceiveContext) is { } queue)
        {
            ProcessingDuration.WithLabels(queue, "success").Observe(duration.TotalSeconds);
        }

        return Task.CompletedTask;
    }

    public Task ConsumeFault<T>(ConsumeContext<T> context, TimeSpan duration, string consumerType, Exception exception)
        where T : class
    {
        if (GetQueue(context.ReceiveContext) is { } queue)
        {
            ProcessingDuration.WithLabels(queue, "failure").Observe(duration.TotalSeconds);
        }

        return Task.CompletedTask;
    }

    public Task ReceiveFault(ReceiveContext context, Exception exception)
    {
        if (GetQueue(context) is { } queue)
        {
            TerminalFailures.WithLabels(queue).Inc();
        }

        return Task.CompletedTask;
    }

    private static string? GetQueue(ReceiveContext context)
    {
        var path = context.InputAddress.AbsolutePath.TrimEnd('/');
        var name = path[(path.LastIndexOf('/') + 1)..];
        return name is "event-queue" or "notification-queue" ? name : null;
    }
}
