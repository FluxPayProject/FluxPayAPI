#nullable enable

using FluxPayAPI.Shared.Application.Logging;
using MassTransit;
using Prometheus;

namespace FluxPayAPI.Consumer.Presentation;

internal sealed class MessageMetricsObserver(ILogger<MessageMetricsObserver> logger, IConfiguration configuration) : IReceiveObserver
{
    private readonly bool _metricsEnabled = configuration.GetValue<bool>("Metrics:Enabled");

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
            logger.LogInformation(LogEvent.Consumed.ToEventId(),
                "Queue {Queue} attempt {Attempt} returned {TransportOutcome} for {MessageId} ({MessageType}) in {DurationMs} ms",
                queue, GetAttempt(context.ReceiveContext), "success", context.MessageId, typeof(T).Name, duration.TotalMilliseconds);
            if (_metricsEnabled)
            {
                ProcessingDuration.WithLabels(queue, "success").Observe(duration.TotalSeconds);
            }
        }

        return Task.CompletedTask;
    }

    public Task ConsumeFault<T>(ConsumeContext<T> context, TimeSpan duration, string consumerType, Exception exception)
        where T : class
    {
        if (GetQueue(context.ReceiveContext) is { } queue)
        {
            logger.LogWarning(LogEvent.ConsumeAttemptFailed.ToEventId(),
                "Queue {Queue} attempt {Attempt} returned {Outcome} for {MessageId} ({MessageType}) in {DurationMs} ms with {ErrorType}",
                queue, GetAttempt(context.ReceiveContext), "failure", context.MessageId, typeof(T).Name, duration.TotalMilliseconds,
                exception.GetType().Name);
            if (_metricsEnabled)
            {
                ProcessingDuration.WithLabels(queue, "failure").Observe(duration.TotalSeconds);
            }
        }

        // MassTransit reports the consumer fault here after its retry policy is exhausted.
        return ReportTerminalFailure(context.ReceiveContext, context.MessageId, exception);
    }

    public Task ReceiveFault(ReceiveContext context, Exception exception)
    {
        return ReportTerminalFailure(context, context.GetMessageId(), exception);
    }

    private Task ReportTerminalFailure(ReceiveContext context, Guid? messageId, Exception exception)
    {
        if (GetQueue(context) is { } queue)
        {
            // A transport can report the same failure via both ConsumeFault and ReceiveFault.
            var state = context.GetOrAddPayload(() => new DeliveryState());
            if (Interlocked.Exchange(ref state.TerminalReported, 1) != 0)
                return Task.CompletedTask;

            logger.LogError(LogEvent.ReceiveFailed.ToEventId(),
                "Queue {Queue} returned {Outcome} for {MessageId} with {ErrorType}",
                queue, "terminal_failure", messageId, exception.GetType().Name);
            if (_metricsEnabled)
            {
                TerminalFailures.WithLabels(queue).Inc();
            }
        }

        return Task.CompletedTask;
    }

    private static int GetAttempt(ReceiveContext context) =>
        context.TryGetPayload<DeliveryState>(out var state) ? state.Attempt : 1;

    private sealed class DeliveryState
    {
        public int Attempt { get; set; } = 1;
        public int TerminalReported;
    }

    // Receive observers see only the final outcome. The retry pipeline reports each
    // intermediate failure and exposes the next attempt number on the shared receive context.
    internal sealed class RetryObserver(ILogger<MessageMetricsObserver> logger) : IRetryObserver
    {
        public Task PostFault<T>(RetryContext<T> retry) where T : class, PipeContext
        {
            if (retry.Context is ConsumeContext context && GetQueue(context.ReceiveContext) is { } queue)
            {
                var state = context.ReceiveContext.GetOrAddPayload(() => new DeliveryState());
                state.Attempt = retry.RetryAttempt + 1;
                logger.LogWarning(LogEvent.ConsumeAttemptFailed.ToEventId(),
                    "Queue {Queue} attempt {Attempt} returned {Outcome} for {MessageId} with {ErrorType}",
                    queue, retry.RetryAttempt, "failure", context.MessageId, retry.Exception.GetType().Name);
            }

            return Task.CompletedTask;
        }

        public Task PostCreate<T>(RetryPolicyContext<T> context) where T : class, PipeContext => Task.CompletedTask;
        public Task PreRetry<T>(RetryContext<T> context) where T : class, PipeContext => Task.CompletedTask;
        public Task RetryFault<T>(RetryContext<T> context) where T : class, PipeContext => Task.CompletedTask;
        public Task RetryComplete<T>(RetryContext<T> context) where T : class, PipeContext => Task.CompletedTask;
    }

    private static string? GetQueue(ReceiveContext context)
    {
        var path = context.InputAddress.AbsolutePath.TrimEnd('/');
        var name = path[(path.LastIndexOf('/') + 1)..];
        return name is "event-queue" or "notification-queue" ? name : null;
    }
}
