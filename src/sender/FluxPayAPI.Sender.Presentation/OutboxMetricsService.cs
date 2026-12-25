using FluxPayAPI.Sender.Persistence;
using FluxPayAPI.Shared.Application.Logging;
using MassTransit.EntityFrameworkCoreIntegration;
using Microsoft.EntityFrameworkCore;
using Prometheus;

namespace FluxPayAPI.Sender.Presentation;

internal sealed class OutboxMetricsService(
    IServiceScopeFactory scopes,
    ILogger<OutboxMetricsService> logger) : BackgroundService
{
    internal static readonly Gauge OldestPendingAge = Metrics.CreateGauge(
        "fluxpay_outbox_oldest_pending_age_seconds",
        "Age in seconds of the oldest eligible message awaiting delivery from Sender's bus outbox.",
        new GaugeConfiguration { SuppressInitialValue = true });

    internal static readonly Gauge QueryUp = Metrics.CreateGauge(
        "fluxpay_outbox_metrics_up", "Whether Sender's last outbox metrics query succeeded.");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        do
        {
            await CollectAsync(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    internal async Task CollectAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<DatabaseContext>();
            db.Database.SetCommandTimeout(TimeSpan.FromSeconds(5));
            var now = DateTime.UtcNow;
            var pending =
                from message in db.Set<OutboxMessage>()
                join state in db.Set<OutboxState>() on message.OutboxId equals (Guid?)state.OutboxId
                where state.Delivered == null
                    && message.SequenceNumber > (state.LastSequenceNumber ?? 0)
                    && (message.EnqueueTime == null || message.EnqueueTime <= now)
                    && (message.ExpirationTime == null || message.ExpirationTime > now)
                select (DateTime?)message.SentTime;
            var oldest = await pending.MinAsync(stoppingToken);
            OldestPendingAge.Set(oldest is null ? 0 : Math.Max(0, (now - oldest.Value).TotalSeconds));
            QueryUp.Set(1);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            OldestPendingAge.Unpublish();
            QueryUp.Set(0);
            logger.LogWarning(LogEvent.OutboxMetricsFailed.ToEventId(),
                "Outbox metrics collection returned {Outcome} with {ErrorType}", "failure", exception.GetType().Name);
        }
    }
}
