using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;

namespace FluxPayAPI.Shared.Application.Logging;

public static class OperationalLogging
{
    public static void AddFluxPayLogging(this WebApplicationBuilder builder)
    {
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(options => options.FormatterName = OperationalFormatter.FormatName)
            .AddConsoleFormatter<OperationalFormatter, ConsoleFormatterOptions>();
    }

    // MassTransit creates send and consume activities only when its source has a listener.
    public static ActivityListener ListenToMessageActivities()
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == MassTransit.Logging.DiagnosticHeaders.DefaultListenerName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.PropagationData,
            SampleUsingParentId = (ref ActivityCreationOptions<string> _) => ActivitySamplingResult.PropagationData
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    public static void UseFluxPayRequestLogging(this WebApplication app)
    {
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("FluxPayAPI.Http");
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/metrics") ||
                context.Request.Path.StartsWithSegments("/health"))
            {
                await next(context);
                return;
            }

            try
            {
                await next(context);
                var status = context.Response.StatusCode;
                logger.Log(status >= 500 ? LogLevel.Error : LogLevel.Information,
                    LogEvent.HttpCompleted.ToEventId(), "HTTP {StatusCode} {Outcome}",
                    status, status >= 400 ? "failure" : "success");
            }
            catch (Exception exception)
            {
                logger.LogError(LogEvent.HttpFailed.ToEventId(),
                    "HTTP {Outcome} with {ErrorType}", "failure", exception.GetType().Name);
                throw;
            }
        });
    }
}

// Framework scopes and exception text can contain query strings, identity claims and payloads.
// Only export operational fields. Never invoke an arbitrary message formatter.
public sealed class OperationalFormatter() : ConsoleFormatter(FormatName)
{
    public const string FormatName = "fluxpay-json";

    public override void Write<TState>(in LogEntry<TState> entry, IExternalScopeProvider scopes, TextWriter writer)
    {
        var fields = new Dictionary<string, object>();
        if (entry.Category.StartsWith("FluxPayAPI.", StringComparison.Ordinal) &&
            entry.State is IEnumerable<KeyValuePair<string, object>> state)
        {
            foreach (var (key, value) in state)
            {
                if (key is "Outcome" or "TransportOutcome" or "ErrorType" or "Attempt" or "MessageId" or "Queue"
                    or "StatusCode" or "MessageType" or "DurationMs")
                {
                    fields[key] = value;
                }
            }
        }

        if (entry.Exception != null)
        {
            fields["ErrorType"] = entry.Exception.GetType().Name;
        }

        var activity = Activity.Current;
        writer.WriteLine(JsonSerializer.Serialize(new
        {
            Timestamp = DateTimeOffset.UtcNow,
            LogLevel = entry.LogLevel.ToString(),
            entry.Category,
            EventId = entry.EventId.Id,
            EventName = entry.EventId.Name,
            State = fields,
            TraceId = activity?.TraceId.ToString(),
            SpanId = activity?.SpanId.ToString()
        }));
    }
}
