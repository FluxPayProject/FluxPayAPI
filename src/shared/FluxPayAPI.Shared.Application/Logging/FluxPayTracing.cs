using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Prometheus;

namespace FluxPayAPI.Shared.Application.Logging;

public static class FluxPayTracing
{
    public static void SetFluxPayOutcome(this Activity operation, bool success)
    {
        operation.SetTag("fluxpay.outcome", success ? "success" : "failure");
        if (!success) operation.SetStatus(ActivityStatusCode.Error);
    }

    public static void AddFluxPayTracing(this WebApplicationBuilder builder, string service)
    {
        var config = builder.Configuration;
        if (string.IsNullOrWhiteSpace(config["OTEL_EXPORTER_OTLP_ENDPOINT"]) ||
            string.Equals(config["OTEL_TRACES_EXPORTER"], "none", StringComparison.OrdinalIgnoreCase))
            return;

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(
                config["OTEL_SERVICE_NAME"] ?? service, "fluxpay", config["FLUXPAY_BUILD_VERSION"] ?? "dev"))
            .WithTracing(traces =>
            {
                ConfigureInstrumentation(traces);
                traces.AddProcessor(CreateExportProcessor());
            });
    }

    public static void ConfigureInstrumentation(TracerProviderBuilder traces)
    {
        traces
            .AddAspNetCoreInstrumentation(options => options.Filter = context =>
                !context.Request.Path.StartsWithSegments("/metrics") &&
                !context.Request.Path.StartsWithSegments("/health") &&
                !context.Request.Path.StartsWithSegments("/ready") &&
                !Path.HasExtension(context.Request.Path.Value))
            .AddHttpClientInstrumentation()
            .AddGrpcClientInstrumentation(options => options.SuppressDownstreamInstrumentation = true)
            .AddSource(MassTransit.Logging.DiagnosticHeaders.DefaultListenerName, "Npgsql")
            .AddProcessor(new SafeSpanProcessor());
    }

    private static BatchActivityExportProcessor CreateExportProcessor()
    {
        var options = new OtlpExporterOptions();
        var batch = options.BatchExportProcessorOptions;
        return new BatchActivityExportProcessor(new TraceExporter(options), batch.MaxQueueSize,
            batch.ScheduledDelayMilliseconds, batch.ExporterTimeoutMilliseconds, batch.MaxExportBatchSize);
    }

    private sealed class TraceExporter(OtlpExporterOptions options) : OtlpTraceExporter(options)
    {
        private readonly Counter failed = Prometheus.Metrics.CreateCounter(
            "fluxpay_trace_export_failed_spans_total", "Spans in failed OTLP batches.");

        public override ExportResult Export(in Batch<Activity> batch)
        {
            var result = base.Export(batch);
            if (result == ExportResult.Failure) failed.Inc(batch.Count);
            return result;
        }
    }

    // Span events have a separate OTLP limit in the deployment values. They can carry raw exceptions.
    // Driver statements, URLs, broker addresses and exception descriptions may contain user data.
    private sealed class SafeSpanProcessor : BaseProcessor<Activity>
    {
        public override void OnEnd(Activity span)
        {
            if (!span.Recorded) return;

            if (span.Source.Name == "Npgsql")
            {
                // Skip background polling outside a request or message operation.
                if (span.ParentSpanId == default) span.ActivityTraceFlags &= ~ActivityTraceFlags.Recorded;
                span.DisplayName = "PostgreSQL";
            }

            foreach (var tag in span.TagObjects.ToArray())
            {
                if (tag.Key is not ("http.request.method" or "http.response.status_code" or "http.route"
                    or "rpc.system" or "rpc.service" or "rpc.method" or "rpc.grpc.status_code" or "rpc.response.status_code"
                    or "grpc.method" or "grpc.status_code" or "db.system" or "db.system.name"
                    or "db.operation.name" or "messaging.operation" or "messaging.operation.name"
                    or "messaging.system" or "fluxpay.outcome"))
                    span.SetTag(tag.Key, null);
            }

            if (span.StatusDescription != null) span.SetStatus(span.Status);
        }
    }
}
