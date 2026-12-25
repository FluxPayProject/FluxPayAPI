# Distributed tracing for FluxPay on dev AKS

Follow one FluxPay operation through HTTP, gRPC, PostgreSQL, the transactional outbox, RabbitMQ and Consumer. This guide covers application instrumentation. The [GitOps guide](https://github.com/FluxPayProject/fluxcd-repository/blob/master/docs/monitoring/TRACING.md) covers Alloy and Tempo deployment, storage and operations.

## Contents

- [How traces work](#how-traces-work)
- [Architecture](#architecture)
- [Example: creating a user](#example-creating-a-user)
- [Instrumenting .NET 10](#instrumenting-net-10)
- [Propagating context through the outbox and RabbitMQ](#propagating-context-through-the-outbox-and-rabbitmq)
- [Sampling and load](#sampling-and-load)
- [Resource budget](#resource-budget)
- [Metrics, traces and Grafana](#metrics-traces-and-grafana)
- [Security](#security)
- [Implementation and acceptance](#implementation-and-acceptance)

## How traces work

A **trace** is a collection of related spans for one distributed operation. A **span** represents a single action, such as an HTTP call, database query, publication or message handler invocation. It has a name, start and end times, status and attributes. All spans in a trace share a 128-bit `TraceId`. Each span has its own 64-bit `SpanId`. `ParentSpanId` gives the trace its tree structure. A `SpanLink` connects a span to another context, for example when a batch includes multiple messages.

OpenTelemetry (OTel) provides standards for instrumentation, context propagation and telemetry export. In .NET, `System.Diagnostics.Activity` represents a span. `ActivitySource` lets you create and observe these activities. The OTel SDK registers sources, makes sampling decisions, collects completed spans and sends them to Alloy over OTLP. Tempo stores spans and supports trace lookup by ID or attributes through TraceQL. Grafana displays the trace tree and timeline.

| Signal | Question it answers | Tool |
| --- | --- | --- |
| Metrics | How often do operations fail and how slow is the system? | Prometheus, PromQL, [METRICS.md](METRICS.md) |
| Logs | What happened and what was the outcome? | Loki, LogQL, [LOGGING.md](LOGGING.md) |
| Traces | Where did a particular operation spend time and which step failed? | Tempo, TraceQL |

## Architecture

![FluxPay services handle an operation and export spans asynchronously through Grafana Alloy to Tempo. Grafana queries traces, logs and metrics.](tracing-architecture.drawio.svg)

HTTP/gRPC and RabbitMQ traffic follows the existing routes. The SDK exports spans asynchronously to a dedicated in-cluster Alloy OTLP Service. Alloy centralizes processing, queues, retries and limits. Standard OTLP also gives us the option of switching to another compatible backend later. For the small dev cluster, we plan to run self-hosted Tempo in monolithic mode. The file log collector needs access to each node, while the OTLP receiver accepts data through a Service, so each gets its own Alloy release.

## Example: creating a user

In [`TicketStore`](../../src/authorization/FluxPayAPI.Authorization.BusinessLogic/Services/TicketStore.cs), Authorization calls `_userClient.CreateUserAsync()` if the user does not exist. Sender’s [`UserGrpcService`](../../src/sender/FluxPayAPI.Sender.BusinessLogic/GrpcServices/UserGrpcService.cs) handles the RPC. [`CreateUserCommandHandler`](../../src/sender/FluxPayAPI.Sender.BusinessLogic/CommandHandlers/CreateUserCommandHandler.cs) writes the business event and calls `IPublishEndpoint.Publish`. Then `SaveChangesAsync` commits the changes. With `UseBusOutbox()`, the message is part of the same transaction. The MassTransit background delivery service sends the stored message to RabbitMQ. [`EventConsumer`](../../src/consumer/FluxPayAPI.Consumer.BusinessLogic/Consumers/EventConsumer.cs) handles the event, calls its own user creation handler and persists the result.

![CreateUser from the gRPC call to the Consumer acknowledgement. MassTransit carries the trace context through the Sender outbox and RabbitMQ.](tracing-create-user.drawio.svg)

The diagram distinguishes two logical PostgreSQL connections. Sender stores the outbox in its database, and Consumer saves the result in its own database. We expect to see the Authorization HTTP server span for an HTTP request, the gRPC client and server spans, the outbox commit, publication, delivery and Consumer processing. The libraries and SDK version determine the exact names and nesting of automatic spans. Use the timeline to distinguish RPC latency, delivery delay and Consumer execution time. Delivery can happen long after the RPC returns, so the parent HTTP span alone cannot tell us when the asynchronous operation finished.

## Instrumenting .NET 10

[`Shared.Application`](../../src/shared/FluxPayAPI.Shared.Application) already contains the shared `AddFluxPayMetrics()` registration and references gRPC, MassTransit, Npgsql and prometheus-net. Add a shared `AddFluxPayTracing` method under `Tracing/` and call it from all Presentation projects. Keep `AddFluxPayMetrics()`, the internal HTTP listener on port 9464 and the ServiceMonitor as the existing path for business metrics.

| Span source | Instrumentation | Where to use it |
| --- | --- | --- |
| ASP.NET Core | `OpenTelemetry.Instrumentation.AspNetCore` for route, method, status and duration | All three Presentation projects, including Sender’s gRPC server. |
| Outgoing HTTP | `OpenTelemetry.Instrumentation.Http` | Authorization (Entra ID, YARP and HTTP clients) and any other service making HTTP requests. |
| gRPC | ASP.NET Core server and HttpClient transport, with `OpenTelemetry.Instrumentation.GrpcNetClient` if needed | Authorization → Sender. Check RPC name and status and watch for duplicate transport spans. |
| PostgreSQL / EF Core | `Npgsql.OpenTelemetry` with `AddNpgsql()` after verifying compatibility with Npgsql 10 | All three services. Capture duration and a safe operation name. Exclude SQL literals and parameters and review the driver attributes. |
| MassTransit | `AddSource(DiagnosticHeaders.DefaultListenerName)` from the installed library | Sender (publish, send, outbox) and Consumer (receive, consume). Verify propagation with version 8.5.9 and the existing outbox. |
| Business operations | A shared `ActivitySource` named `FluxPay` | Add spans where automatic instrumentation misses intent or outcome, such as an outbox commit, CreateUser, an event processing attempt or the final result. |
| Valkey / Redis | Separate StackExchange.Redis instrumentation after compatibility checks | Authorization uses Redis for Data Protection. Timing the application operation is enough for the first phase. |
| Angular, SignalR, Traefik | Add instrumentation for specific use cases | Start with the .NET backend. Browser spans will require CORS, a dedicated secure receiver and a data policy. Evaluate SignalR messages separately because the connection lifetime differs from the processing time of a single event. |

Add compatible stable releases of `OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Exporter.OpenTelemetryProtocol`, `OpenTelemetry.Instrumentation.AspNetCore` and `OpenTelemetry.Instrumentation.Http`. Review transitive versions before upgrading, including MassTransit RabbitMQ/EF Core 8.5.9 and older MassTransit.AspNetCore 7.3.1 references. Pin the versions that pass testing. Add Npgsql and gRPC in separate steps, inspecting attributes and checking for duplicate spans. [ASP.NET Core instrumentation](https://opentelemetry.io/docs/languages/dotnet/traces/getting-started-aspnetcore/) · [.NET libraries](https://opentelemetry.io/docs/languages/dotnet/libraries/) · [MassTransit observability](https://masstransit.massient.com/configuration/observability) · [Npgsql tracing](https://www.npgsql.org/doc/diagnostics/tracing.html).

The following example shows the proposed shared registration for implementation and testing.

```csharp
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

// serviceName: authorization, sender or consumer
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService(
        serviceName: serviceName,
        serviceNamespace: "fluxpay",
        serviceVersion: builder.Configuration["FLUXPAY_BUILD_VERSION"] ?? "dev"))
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation(options =>
        {
            options.Filter = context =>
                !context.Request.Path.StartsWithSegments("/metrics")
                && !context.Request.Path.StartsWithSegments("/health")
                && !context.Request.Path.StartsWithSegments("/ready");
        })
        .AddHttpClientInstrumentation()
        .AddSource("FluxPay")
        .AddSource(MassTransit.Logging.DiagnosticHeaders.DefaultListenerName)
        .AddOtlpExporter());
```

Check the actual liveness and readiness paths in the Helm charts. Filter static assets, the background scrape listener and periodic outbox polling as needed. The SDK reads sampling and OTLP settings from the environment. Register `AddOpenTelemetry()` once and subscribe to the `ActivitySource` instances used in that service. Gate tracing with an application setting such as `Tracing__Enabled`. When disabled, skip SDK and exporter registration. In Kubernetes use a batch exporter with bounded queues, export timeouts and graceful shutdown. An Alloy outage must allow business operations and readiness checks to continue. Keep telemetry export outside the business transaction.

### Resource attributes and Helm configuration

Verify these resource attributes on the spans received by Tempo.

| Attribute | Value or source |
| --- | --- |
| `service.name` | `authorization`, `sender` or `consumer`, matching `service_name` in Loki and the service name in existing metrics. |
| `service.namespace` | `fluxpay` groups the services logically. |
| `service.version` | `FLUXPAY_BUILD_VERSION`, already supplied by the chart. |
| `deployment.environment.name` | `dev`. |
| `k8s.namespace.name` | `fluxpay-dev`. |
| `k8s.pod.name` | Use the Downward API when needed to correlate an instance with Kubernetes logs. |
| `k8s.cluster.name` | `my-aks-cluster-d01`. |

In `charts/{authorization,sender,consumer}/values.yaml`, default trace export to disabled. GitOps can override `env` in the dev values using the existing `templates/deployment.yaml` template. Here is an example for Sender.

```yaml
env:
  Tracing__Enabled: "true"
  OTEL_SERVICE_NAME: sender
  OTEL_EXPORTER_OTLP_ENDPOINT: http://monitoring-alloy-traces.monitoring.svc.cluster.local:4317
  OTEL_EXPORTER_OTLP_PROTOCOL: grpc
  OTEL_TRACES_SAMPLER: parentbased_traceidratio
  OTEL_TRACES_SAMPLER_ARG: "1.0"
  OTEL_RESOURCE_ATTRIBUTES: deployment.environment.name=dev,k8s.namespace.name=fluxpay-dev,k8s.cluster.name=my-aks-cluster-d01
  OTEL_BSP_MAX_QUEUE_SIZE: "2048"
  OTEL_BSP_MAX_EXPORT_BATCH_SIZE: "256"
  OTEL_BSP_SCHEDULE_DELAY: "1000"
  OTEL_BSP_EXPORT_TIMEOUT: "5000"
```

`OTEL_EXPORTER_OTLP_ENDPOINT` points to the private Alloy receiver that GitOps will deploy. Match `OTEL_SERVICE_NAME` to the `serviceName` argument. Derive `service.version` from the existing build version. Treat the batch queue parameters as starting values. Check support in the selected .NET SDK and test how it handles an Alloy outage. For local development, enable a console exporter or point OTLP at a local Collector. Configure the AKS endpoint only in dev. [OTLP exporter settings](https://opentelemetry.io/docs/specs/otel/protocol/exporter/) · [.NET SDK configuration](https://opentelemetry.io/docs/languages/dotnet/).

### Manual spans and operation outcomes

Give activities stable, descriptive names. This example covers the commit of a business event and its outbox entry in Sender.

```csharp
using System.Diagnostics;

public static class FluxPayActivity
{
    public static readonly ActivitySource Source = new("FluxPay");
}
```

```csharp
using var activity = FluxPayActivity.Source.StartActivity("outbox.commit");
activity?.SetTag("fluxpay.message.type", "UserCreated");
try
{
    await _client.Publish(userCreatedEvent.CreateEventMessage());
    await _context.SaveChangesAsync();
    activity?.SetTag("fluxpay.outcome", "success");
}
catch
{
    activity?.SetTag("fluxpay.outcome", "failure");
    activity?.SetStatus(ActivityStatusCode.Error, "outbox_commit_failed");
    throw;
}
```

Preserve the existing operation, transaction boundary and return value. `ActivitySource.StartActivity` can return `null` when no listener is active, so the operation must work with or without a span.

In `UserGrpcService.CreateUser`, the catch block returns `CreateUserReply { IsSuccess = false }` even when the RPC transport reports OK. Mark this failure on the current or manual span with `fluxpay.outcome=failure` and `ActivityStatusCode.Error`, matching the existing histogram’s `outcome` classification. In Consumer, reflect the actual outcome of each attempt, including domain errors and retries. For expected business rejections, a result code alone may be appropriate under the shared error classification. [Manual .NET instrumentation](https://opentelemetry.io/docs/languages/dotnet/instrumentation/).

## Propagating context through the outbox and RabbitMQ

The W3C `traceparent` header carries the version, a 32-digit hexadecimal TraceId, the current span’s 16-digit hexadecimal ID and the trace flags, including the sampling decision. For example:

```text
traceparent: 00-a8ad1ca9daab4a5b9a2199e3bc2f0e11-8d77dcafca6d1eb2-01
```

`tracestate` can carry additional tracing information. `baggage` passes context between services and requires an explicit allowlist. Keep user and session IDs, tokens and financial data out of these fields.

For HTTP and gRPC, .NET injects trace context into outgoing headers. Server instrumentation extracts it when starting a span. Verify asynchronous delivery separately. The request’s `Activity.Current` ends when the RPC returns, while the outbox delivery worker may run later, even after a process restart. MassTransit’s `MessageId` identifies the message. Tempo uses TraceId to find the operation.

MassTransit 8.5.9, the version FluxPay uses, already instruments the outbox. `StartOutboxSendActivity` creates an `outbox send` producer span. The diagnostics code writes `Activity.Id` to `MT-Activity-Id` (`DiagnosticHeaders.ActivityId`). `StartOutboxDeliverActivity` extracts the parent context from the stored headers for `outbox process`. The receive activity extracts context from the transport headers. `MT-Activity-Propagation` supports the explicit modes Link and New and otherwise uses the parent context. We therefore expect built-in instrumentation to produce a single connected trace in this scenario. Check that the actual EF outbox preserves the required headers through a restart and subsequent processing. [DiagnosticHeaders 8.5.9](https://github.com/MassTransit/MassTransit/blob/v8.5.9/src/MassTransit/Logging/Diagnostics/DiagnosticHeaders.cs) · [LogContextActivityExtensions 8.5.9](https://github.com/MassTransit/MassTransit/blob/v8.5.9/src/MassTransit/Logging/Diagnostics/LogContextActivityExtensions.cs).

1. At `Publish`, verify that MassTransit puts the W3C-formatted Activity.Id into `MT-Activity-Id` in the publish/send context before the database commits.
2. Verify that the outbox serializes the headers with the message. Inspect only approved technical headers in the `OutboxMessage` table using test data.
3. Verify that the background delivery service restores the original headers and RabbitMQ passes them on to Consumer. Test after restarting Sender and deliberately delaying delivery.
4. In Consumer, verify that `Activity.Current.TraceId` comes from the incoming context. A consumer span can inherit that context or link to it, depending on messaging semantics. For a single user creation event, the full operation must be searchable by one TraceId, with the correct relationships and timeline.
5. If built-in propagation misses a case or another stack produces messages, consider a publish/send filter that injects W3C `traceparent` and `tracestate` before persistence and a consume filter that extracts `ActivityContext` on receipt. Define precedence between `MT-Activity-Id` and W3C headers. Use the OpenTelemetry W3C propagator and reuse the MassTransit span when its context is correct. Preserve original headers if the background worker has an unrelated activity. If the header is missing or invalid, start a new trace and continue processing.

Test the built-in behavior in the actual MassTransit configuration first. Add propagation code only for gaps the tests expose. Pay particular attention to Sender’s `UseBusOutbox()` and Consumer’s `UseEntityFrameworkOutbox<DatabaseContext>()` on `event-queue`. Test each attempt on `notification-queue`, which allows three retries at one-second intervals. Repeated processing produces separate spans with distinct SpanIds. The original context and technical MessageId connect the attempts. For batches with multiple parent contexts, use span links as described in the [OTel messaging conventions](https://opentelemetry.io/docs/specs/semconv/messaging/messaging-spans/). [W3C Trace Context](https://www.w3.org/TR/trace-context/) · [MassTransit Outbox](https://masstransit.massient.com/configuration/middleware/outbox).

## Sampling and load

A single HTTP request can produce eight or more spans across the stack. **Head sampling** decides at entry based on TraceId. `parentbased_traceidratio` honors the upstream decision and samples a configured fraction of new root traces. Start at `1.0` for functional tests and light dev traffic. As volume grows, evaluate 25% or 10% against storage use and diagnostic value. Preserve the sampling decision through the outbox. Use a known sampled context for the pilot. At public entry points, decide when to trust external trace context so clients cannot arbitrarily increase ingestion.

**Tail sampling** decides after a group of spans arrives. It can prioritize failed or slow operations, but requires trace buffering and a decision window. Outbox delivery may exceed that window, especially during a RabbitMQ outage. Start with parent-based head sampling. Before introducing tail sampling, route all relevant spans for a TraceId to the same sampler, size the buffer and measure real outbox delays. Head sampling may omit failed traces from Tempo, so use metrics and logs to investigate failures across all traffic. [OpenTelemetry sampling](https://opentelemetry.io/docs/concepts/sampling/).

## Resource budget

| Component | Replicas | CPU request | Memory request | Storage |
| --- | ---: | ---: | ---: | --- |
| Alloy OTLP | 1 | 100m | 256 MiB | Bounded in-memory queues |
| Monolithic Tempo | 1 | 250m | 768 MiB | 20 GiB `managed-csi` PVC |
| **Total** | **2** | **350m** | **1024 MiB** | **20 GiB PVC** |

Refine this estimate with load tests. Logging and tracing together, including four config reloaders, add requests of 940m CPU and 2120 MiB RAM plus 40 GiB of backend storage. This excludes application overhead. Measure memory allocations for the batch queue and Activity instances. The current charts request 100m CPU and 256 MiB RAM and limit each service to 1 CPU and 512 MiB RAM. Compare usage before and after instrumentation. Check that the receiver and Tempo fit within schedulable capacity on dev AKS. See [GitOps tracing](https://github.com/FluxPayProject/fluxcd-repository/blob/master/docs/monitoring/TRACING.md) for the spans-per-second model, volume estimates, retention and limits.

## Metrics, traces and Grafana

[`OutboxMetricsService`](../../src/sender/FluxPayAPI.Sender.Presentation/OutboxMetricsService.cs) already polls the database every 30 seconds. `fluxpay_outbox_oldest_pending_age_seconds` reports the age of the oldest entry awaiting delivery. `fluxpay_outbox_metrics_up` indicates whether the poll succeeded. [METRICS.md](METRICS.md) also covers HTTP/gRPC histograms, message processing times and RabbitMQ metrics. Check them alongside traces, particularly when deliberately delaying outbox delivery. RED metrics cover all traffic regardless of sampling.

After deployment, select `Tempo` in Grafana Explore. Use `Trace ID` to find a trace from a log entry, or use TraceQL to search by condition.

```traceql
{ resource.service.name = "sender" }
```

```traceql
{ resource.service.name = "consumer" && status = error }
```

```traceql
{ resource.service.name = "sender" && span:duration > 500ms }
```

```traceql
{ resource.service.name = "sender" } >> { resource.service.name = "consumer" }
```

The last query checks the ancestor–descendant relationship when the parent context survives. For span links, inspect the relationships in Grafana and follow links between traces. Limit the search window and filter by service first to reduce query cost. [TraceQL](https://grafana.com/docs/tempo/latest/traceql/).

Correlation uses a shared `TraceId` in logs, `service.name` in spans and `service_name` in Loki. The [GitOps tracing guide](https://github.com/FluxPayProject/fluxcd-repository/blob/master/docs/monitoring/TRACING.md) covers data source provisioning. In Grafana, click the TraceId in a Sender log, open the full trace and jump to logs for a selected Consumer span. If processing was delayed, include its actual execution time in the search window.

After the initial rollout, consider the following extensions.

- **Service graphs and span metrics**. Tempo’s metrics-generator can aggregate spans into rate, error and duration metrics and build dependency graphs from client/server and producer/consumer pairs. This requires remote write to a Prometheus-compatible backend, capacity for the new time series and coordination with the existing RED dashboards. Graphs from sampled spans are approximate. Verify asynchronous relationships and measure sampling effects. Keep metrics-generator disabled in the first phase.
- **Exemplars**. A Prometheus histogram observation can reference the TraceId of a representative request. Verify prometheus-net and OpenMetrics support, enable exemplar storage in Prometheus and configure the `prometheus` → `tempo` link in Grafana. A developer can then jump from a p95 spike to a specific trace while keeping TraceId out of time series labels.
- **Additional spans**. After reviewing the first end-to-end trace, cover key transactions, cards, deposits, external dependencies and SignalR handlers. Apply the same attribute policy to all operations.

[Tempo service graphs](https://grafana.com/docs/tempo/latest/metrics-from-traces/service_graphs/) · [Grafana exemplars](https://grafana.com/docs/grafana/latest/fundamentals/exemplars/).

## Security

Use stable span names such as a route template or operation name like `outbox.commit`. Exclude user IDs, email addresses, transaction amounts, card details, tokens, connection strings, message bodies and SQL with parameters. Instrumentation libraries may capture URLs, headers and database attributes automatically. Inspect the full set of spans from a test operation. Filter sensitive attributes in the SDK and enforce the same allowlist in Alloy where needed. Limit exception details to a safe error code and type. Allow applications to reach the OTLP receiver over the private network. Keep OTLP and Tempo internal to the cluster.

## Implementation and acceptance

1. Deploy Tempo and a dedicated Alloy OTLP receiver using the GitOps guide. Add a `tempo` data source to the existing Grafana instance and verify synthetic span delivery before instrumenting the application.
2. Add SDK configuration and instrumentation to `Shared.Application`, the three Presentation projects and the Helm environment values. Run `dotnet test` for affected projects and lint the charts with dev values. Test with the exporter disabled and with the receiver unavailable.
3. Verify a basic HTTP/gRPC trace, then instrument the outbox transaction, MassTransit and Consumer. Make only the propagation changes that tests show are necessary for the current MassTransit version.
4. Publish updated images and charts through the existing pipeline. Update the dev GitOps pins and verify the rollout and existing Prometheus targets.
5. Run a synthetic user creation operation with safe test data at 100% sampling. Find the spans for Authorization (if the call started there), Sender, the outbox, RabbitMQ publication and Consumer. Verify the shared TraceId and expected parent relationships.
6. Repeat with the broker unavailable in an isolated test environment or with a controlled delay for the test message. Wait for the outbox commit, recreate Sender and restore delivery. Verify trace continuity and `fluxpay_outbox_oldest_pending_age_seconds`. Test Consumer retries and terminal failure separately where the endpoint supports them. Keep synthetic data isolated from real data.
7. Check Grafana navigation between Loki and Tempo, error messages and redaction. Confirm that backend outages leave the application operational and that previously stored traces survive a Tempo restart.
8. Measure CPU, memory, spans per second and disk growth under normal and test loads. Compare application p95 latency and throughput. Document the final budget, sampling and retention settings after rollout.

Add test results after rollout. Outbox age and the existing application metrics already provide independent signals for alerting.
