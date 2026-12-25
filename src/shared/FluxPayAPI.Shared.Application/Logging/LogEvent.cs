using Microsoft.Extensions.Logging;

namespace FluxPayAPI.Shared.Application.Logging;

// Event numbers and names are part of the Grafana query contract.
public enum LogEvent
{
    HttpCompleted = 1101,
    HttpFailed = 1102,

    SenderCallFailed = 1201,
    SenderRejected = 1202,
    TokenRefreshFailed = 1203,

    OutboxCommitted = 2101,
    OutboxMetricsFailed = 2102,
    CreateUserFailed = 2103,
    CreateUserCompleted = 2104,

    DeliveryAttempt = 2201,
    DeliverySucceeded = 2202,
    DeliveryFailed = 2203,

    ConsumerRejected = 3101,

    Consumed = 3201,
    ConsumeAttemptFailed = 3202,
    ReceiveFailed = 3203
}

public static class LogEventExtensions
{
    public static EventId ToEventId(this LogEvent logEvent) => new((int)logEvent, logEvent.ToString());
}
