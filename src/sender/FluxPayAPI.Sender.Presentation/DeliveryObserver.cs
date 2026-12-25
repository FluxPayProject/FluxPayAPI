using FluxPayAPI.Shared.Application.Logging;
using MassTransit;

namespace FluxPayAPI.Sender.Presentation;

// Observe transport sends separately from the database transaction that enqueues a message.
internal sealed class DeliveryObserver(ILogger<DeliveryObserver> logger) : ISendObserver
{
    public Task PreSend<T>(SendContext<T> context) where T : class
    {
        logger.LogInformation(LogEvent.DeliveryAttempt.ToEventId(),
            "Sending {MessageType} {MessageId} with {Outcome}", typeof(T).Name, context.MessageId, "started");
        return Task.CompletedTask;
    }

    public Task PostSend<T>(SendContext<T> context) where T : class
    {
        logger.LogInformation(LogEvent.DeliverySucceeded.ToEventId(),
            "Send {MessageType} {MessageId} returned {Outcome}", typeof(T).Name, context.MessageId, "success");
        return Task.CompletedTask;
    }

    public Task SendFault<T>(SendContext<T> context, Exception exception) where T : class
    {
        logger.LogWarning(LogEvent.DeliveryFailed.ToEventId(),
            "Send {MessageType} {MessageId} returned {Outcome} with {ErrorType}",
            typeof(T).Name, context.MessageId, "failure", exception.GetType().Name);
        return Task.CompletedTask;
    }
}
