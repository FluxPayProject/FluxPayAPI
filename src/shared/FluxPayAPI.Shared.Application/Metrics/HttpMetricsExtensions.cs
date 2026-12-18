using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Prometheus;

namespace FluxPayAPI.Shared.Application.Metrics;

public static class HttpMetricsExtensions
{
    private const string Success = "success";
    private const string ServerError = "server_error";

    private static readonly Histogram RequestDuration = Prometheus.Metrics.CreateHistogram(
        "fluxpay_http_request_duration_seconds",
        "Duration of completed HTTP requests by route template and outcome.",
        new HistogramConfiguration
        {
            LabelNames = ["route", "outcome"],
            Buckets = [0.005, 0.01, 0.025, 0.05, 0.1, 0.15, 0.2, 0.3, 0.5, 1, 2.5, 5, 10]
        });

    public static void AddFluxPayMetrics(this WebApplicationBuilder builder)
    {
        if (builder.Configuration.GetValue<bool>("Metrics:Enabled"))
        {
            builder.Services.AddMetricServer(options => options.Port = 9464);
        }
    }

    public static void UseFluxPayHttpMetrics(this WebApplication app, params string[] initialRoutes)
    {
        if (!app.Configuration.GetValue<bool>("Metrics:Enabled"))
        {
            return;
        }

        foreach (var route in initialRoutes)
        {
            RequestDuration.WithLabels(route, Success);
            RequestDuration.WithLabels(route, ServerError);
        }

        app.Use(async (context, next) =>
        {
            if (context.Request.ContentType?.StartsWith("application/grpc", StringComparison.OrdinalIgnoreCase) == true
                || string.Equals(context.Request.Headers.Upgrade.ToString(), "websocket", StringComparison.OrdinalIgnoreCase)
                || string.Equals(context.Features.Get<IHttpExtendedConnectFeature>()?.Protocol, "websocket", StringComparison.OrdinalIgnoreCase))
            {
                await next(context);
                return;
            }

            var template = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
            var route = template is null ? "unmatched" : "/" + template.TrimStart('/');
            var started = Stopwatch.GetTimestamp();
            try
            {
                await next(context);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                RequestDuration.WithLabels(route, ServerError).Observe(Stopwatch.GetElapsedTime(started).TotalSeconds);
                throw;
            }

            // Server-side failures such as a YARP timeout can also cancel the downstream request.
            var outcome = context.Response.StatusCode switch
            {
                >= 500 => ServerError,
                >= 400 => "client_error",
                >= 200 => Success,
                _ => "other"
            };

            if (outcome == ServerError || !context.RequestAborted.IsCancellationRequested)
            {
                RequestDuration.WithLabels(route, outcome).Observe(Stopwatch.GetElapsedTime(started).TotalSeconds);
            }
        });
    }
}
