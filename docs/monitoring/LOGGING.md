# FluxPay logging on dev AKS

## Contents

- [Why we need logs](#why-we-need-logs)
- [Architecture](#architecture)
- [Current .NET implementation](#current-net-implementation)
- [Log entry format](#log-entry-format)
- [Log levels and events](#log-levels-and-events)
- [Security and reliability](#security-and-reliability)
- [Resources and storage](#resources-and-storage)
- [Finding logs in Grafana](#finding-logs-in-grafana)
- [Implementation and acceptance](#implementation-and-acceptance)

## Why we need logs

The [metrics guide](METRICS.md) defines RED, USE, Golden Signals, SLOs and alerts. Metrics reveal rising error rates and latency. A log entry records a single event, its timestamp, severity and context. It can tell us why an operation failed, which service handled it and whether the failure followed a deployment. [Distributed tracing](TRACING.md) will let us follow the operation from a log entry through the calls it triggered.

Suppose the oldest pending entry in Sender’s outbox keeps getting older. Prometheus shows how long the backlog has been growing. In Loki we can look for background delivery errors. In Tempo we can follow an individual operation from message creation to processing in Consumer.

## Architecture

![Alloy collects FluxPay and Flux controller logs from AKS nodes and sends them to Loki. Grafana queries Loki with LogQL. Prometheus scrapes Alloy and Loki metrics.](logging-architecture.drawio.svg)

The kubelet and container runtime capture container output in CRI log files. Alloy reads these files on each node, adds Kubernetes metadata, parses the CRI envelope and sends batches of entries to Loki. Loki indexes stream labels, compresses entries into chunks and stores them. Grafana runs LogQL queries through the Loki HTTP API. Once Alloy delivers the entries, they remain searchable after the original Pod is deleted as long as Loki storage is available.

| Option | When to use it |
| --- | --- |
| `kubectl logs` | Inspect the current container or its previous instance while the local log is available. |
| Alloy and Loki on AKS | Our choice for dev. We can search across services and time ranges in the existing Grafana instance and operate the stack ourselves. |
| Azure Monitor / Container Insights | A managed option with Log Analytics. Azure handles more of the backend operations and charges for ingestion and storage. Revisit this option if durability or operational requirements change. |

Initially, collect both output streams from all containers in `fluxpay-dev` and `flux-system`, including init containers and Flux operators. Before adding PostgreSQL, RabbitMQ, Traefik, Valkey, Kubernetes Events, audit logs or Azure control plane logs, assess the volume and sensitivity of each source. Prometheus already collects metrics from some of these components. [Collect Kubernetes logs with Alloy](https://grafana.com/docs/alloy/latest/collect/logs-in-kubernetes/) · [Loki storage](https://grafana.com/docs/loki/latest/configure/storage/).

## Current .NET implementation

| Service | Current code | Changes to make |
| --- | --- | --- |
| Authorization | [`Program.cs`](../../src/authorization/FluxPayAPI.Authorization.Presentation/Program.cs), `TicketStore`, YARP, HTTP/Entra ID and the Sender gRPC client | Log HTTP outcomes, sign-in and token refresh failures, and failed calls to Sender. Omit request contents. |
| Sender | [`Program.cs`](../../src/sender/FluxPayAPI.Sender.Presentation/Program.cs), `UserGrpcService`, `CreateUserCommandHandler`, `OutboxMetricsService`, MassTransit | Record the CreateUser gRPC outcome, whether the business event and outbox entry committed together, delivery failures and retries. |
| Consumer | [`Program.cs`](../../src/consumer/FluxPayAPI.Consumer.Presentation/Program.cs), `EventConsumer`, `NotificationConsumer`, `MessageMetricsObserver` | Record processing start and outcome where useful, error type, attempt number, queue and terminal failures. |
| Shared code | [`Shared.Application`](../../src/shared/FluxPayAPI.Shared.Application), existing `AddFluxPayMetrics()` | Centralize logging configuration, event IDs and exception handling conventions across all three services. |

The .NET 10 services already use `ILogger<T>` and standard `Logging:LogLevel` settings. Authorization and Sender force Debug logging for the `Grpc` category in `Program.cs`. Sender and Consumer enable `IdentityModelEventSource.ShowPII = true`. Before centralizing logs, remove the Debug override and disable ShowPII in Kubernetes. Review Consumer error logs that currently include `error.Message` and `exception.Message`. Check EF Core, Entra ID, YARP and HTTP logging as well. Prefer error codes, route templates and durations to full URLs, SQL, headers or request bodies.

## Log entry format

Use Microsoft’s built-in JSON console logger. Services keep using `ILogger<T>`, with changes concentrated in shared configuration and at the points where events occur. A single JSON line gives us fields to filter on, and Kubernetes already captures console output. Consider a library such as Serilog if we need features beyond the built-in formatter.

Each service should call the proposed shared registration method before `builder.Build()`.

```csharp
using Microsoft.Extensions.Logging;

builder.Logging.AddJsonConsole(options =>
{
    options.IncludeScopes = true;
    options.UseUtcTimestamp = true;
    options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    options.JsonWriterOptions = new() { Indented = false };
});
builder.Logging.Configure(options =>
{
    options.ActivityTrackingOptions = ActivityTrackingOptions.TraceId
        | ActivityTrackingOptions.SpanId;
});
```

Configure one console provider with the JSON formatter and verify that each entry appears exactly once in stdout. Developers can choose a local format through configuration. When an `Activity` is active, `ActivityTrackingOptions` adds identifiers to the logging scope. The JSON formatter puts them in the `Scopes` array. Entries outside an operation do not need synthetic `TraceId` or `SpanId` values. Verify the fields and their format with OpenTelemetry on .NET 10. [JSON console logger](https://learn.microsoft.com/en-us/dotnet/core/extensions/logging/console-log-formatter) · [Activity context](https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.logging.activitytrackingoptions).

Sender can log this event after the transaction commits successfully.

```csharp
logger.LogInformation(
    new EventId(1101, "OutboxCommitted"),
    "Saved {MessageType} to the outbox with outcome {Outcome}",
    "UserCreated", "success");
```

After enabling tracing, expect an entry like this one. The values are fictional and some optional fields are omitted.

```json
{"Timestamp":"2026-12-23T09:30:01.120Z","EventId":1101,"LogLevel":"Information","Category":"FluxPayAPI.Sender.BusinessLogic.CommandHandlers.CreateUserCommandHandler","Message":"Saved UserCreated to the outbox with outcome success","State":{"MessageType":"UserCreated","Outcome":"success"},"Scopes":[{"TraceId":"a8ad1ca9daab4a5b9a2199e3bc2f0e11","SpanId":"8d77dcafca6d1eb2"}]}
```

`Message` is the human-readable description. `State` holds the template arguments. Use `ILogger` message templates so LogQL can filter on fields independently of the wording. The team can standardize messages and error codes in English.

| Field | Purpose |
| --- | --- |
| `Timestamp` | UTC time. Loki also has the timestamp from the CRI record. |
| `LogLevel`, `Category`, `EventId` | Severity, event source and stable numeric identifier. |
| `Message`, `State` | Text and structured parameters that are safe to log. |
| `Exception` | Exception type and diagnostic details reviewed for sensitive data. |
| `TraceId`, `SpanId` in `Scopes` | Links to the trace and the individual span, when available. |
| `cluster`, `namespace`, `service_name`, `container` | A small set of Loki labels that Alloy derives from Kubernetes metadata. |
| `pod`, `node` | Source metadata for investigating restarts. |

In `fluxpay-dev`, map `app.kubernetes.io/name=fluxpay-auth`, `fluxpay-sender` and `fluxpay-consumer` to `service_name=authorization`, `sender` and `consumer` respectively. Use the same names in OpenTelemetry. For Flux, use the stable controller name. Store high-cardinality values such as `TraceId`, `SpanId`, `MessageId`, usernames, IPs and arbitrary URIs in the log body or structured metadata only when safe and necessary. Reserve indexed labels for the stream source. [Loki labels and cardinality](https://grafana.com/docs/loki/latest/get-started/labels/).

## Log levels and events

| Level | Use in FluxPay |
| --- | --- |
| Trace / Debug | Local debugging or a temporary increase in verbosity for a specific category. |
| Information | Service startup, business outcomes and key transitions between gRPC, the outbox and Consumer. Include an HTTP summary with a safe route template when useful. |
| Warning | Recoverable dependency failures, transient delivery errors, retries and unusual outcomes. |
| Error | System failures, exhausted retries and unhandled exceptions in a handler. |
| Critical | Failures that prevent the service from handling requests, such as a startup failure or a fatal background worker error. |

Use this baseline in `appsettings.Kubernetes.json` in each Presentation project.

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft.AspNetCore": "Warning",
      "Microsoft.EntityFrameworkCore.Database.Command": "Warning",
      "System.Net.Http.HttpClient": "Warning",
      "Grpc": "Information",
      "MassTransit": "Information"
    }
  }
}
```

Tune levels to actual log volume. Suppress routine readiness checks and scrapes of `/metrics`. If HTTP summaries help investigations, emit one per request from shared middleware. Log 5xx responses and unexpected failures where both context and outcome are available. Use Information or Warning for expected validation failures and 4xx responses, depending on the cause. Log each exception once across the layers. For temporary diagnostics, override a category in the affected service, for example with `Logging__LogLevel__Grpc`, then restore its normal level.

| Event | Where to log it | Useful fields |
| --- | --- | --- |
| HTTP request completed | Presentation middleware / exception filter | Route template, method, status, duration and outcome. |
| CreateUser completed | `UserGrpcService` | RPC name, duration, `CreateUserReply.IsSuccess` and a safe reason code. The catch block currently returns `false` and hides the exception from the caller. |
| Outbox transaction committed | `CreateUserCommandHandler` and other Sender handlers | Message type, safe technical ID and transaction outcome after `SaveChangesAsync`. |
| Outbox delivery | MassTransit delivery service / observer | Message type, delivery outcome, retry and technical ID. Record the outbox commit and successful delivery to RabbitMQ as separate events. |
| Message processing | `EventConsumer`, `NotificationConsumer` | Event type, queue, attempt number, outcome, duration and technical failure reason. |
| Terminal failure | MassTransit fault/error path | Reason, queue, attempt count and technical ID. Test both deserialization and handler failures. |
| Background outbox poll failed | `OutboxMetricsService` | Failure code and collection status. The service already logs a warning. |

Use the existing counters and histograms in [METRICS.md](METRICS.md) for alerts on failure rates. Use Loki to inspect individual events and identify causes.

## Security and reliability

- Exclude passwords, connection strings, JWTs, refresh tokens, cookies, email addresses, Entra ID claims, card and account details, transaction data and full message bodies. CreateUser accepts an email address, so logging the entire payload or DTO would expose it.
- Keep business identifiers out of Loki labels. Use technical identifiers such as `MessageId` and `TraceId` to correlate messages, subject to access and retention requirements.
- Disable IdentityModel PII output and EF Core sensitive data logging. Review library exceptions and HTTP filters, including SignalR tokens in query strings. Filter in the application before writing to stdout. Alloy masking rules can provide an additional safeguard.
- If Loki is unavailable, the application continues to process operations and write to stdout. Alloy retries delivery within its configured buffer capacity. A prolonged outage, file rotation or loss of local logs can cause gaps.
- Financial audit records require a separate mechanism with guarantees for completeness, immutability and access control. Use Loki’s limited retention for operational diagnostics.

## Resources and storage

The initial estimate assumes three `Standard_D4s_v5` dev nodes (12 vCPUs and 48 GiB before Kubernetes reservations) and seven days of Loki retention. Measure actual usage after deployment.

| Component | Replicas | CPU request | Memory request | Storage |
| --- | ---: | ---: | ---: | --- |
| Alloy for logs | 3, one per Linux node | 100m × 3 | 128 MiB × 3 | Local read positions and bounded queues |
| Monolithic Loki | 1 | 250m | 512 MiB | 20 GiB `managed-csi` PVC |
| **Total** | **4** | **550m** | **896 MiB** | **20 GiB PVC** |

Including three Alloy config reloaders, logging requests total 580m CPU and 1046 MiB RAM. The estimate excludes kubelet log storage and changes in application resource use. Grafana and Prometheus are already deployed. See [GitOps logging](https://github.com/FluxPayProject/fluxcd-repository/blob/master/docs/monitoring/LOGGING.md) and [GitOps tracing](https://github.com/FluxPayProject/fluxcd-repository/blob/master/docs/monitoring/TRACING.md) for combined resource requirements, storage models by ingestion rate and disk usage thresholds.

## Finding logs in Grafana

Open [Grafana Explore](https://fluxpay-grafana.razumovsky.me/explore), select the planned `Loki` data source, choose a time range and filter by indexed labels first. The following examples assume the proposed log format.

```logql
{namespace="fluxpay-dev", service_name="sender"}
```

```logql
{namespace="fluxpay-dev", service_name=~"authorization|sender|consumer"}
| json level="LogLevel" | __error__="" | level=~"Error|Critical"
```

```logql
{namespace="flux-system"} |= "reconciliation"
```

```logql
{namespace="fluxpay-dev"} |= "a8ad1ca9daab4a5b9a2199e3bc2f0e11"
```

The last query searches all three services for a shared TraceId. Grafana will also link log entries containing a TraceId to Tempo. To filter by event type, use `| json event_id="EventId" | event_id="1101"`. To estimate the number of errors per service over time, run the following query.

```logql
sum by (service_name) (count_over_time(
  {namespace="fluxpay-dev"}
  | json level="LogLevel" | __error__="" | level=~"Error|Critical" [5m]
))
```

Flux logs may use a different JSON schema or plain text. A raw string search works in either case. [LogQL](https://grafana.com/docs/loki/latest/query/) · [Link logs and traces](https://grafana.com/docs/grafana/latest/datasources/tempo/configure-tempo-data-source/configure-trace-to-logs/).

## Implementation and acceptance

1. Deploy Loki, Alloy and the Grafana data source through GitOps. Limit collection to `fluxpay-dev` and `flux-system`. Confirm that Explore already shows the existing text logs.
2. Configure JSON console logging in `Shared.Application`, apply it in all three `Program.cs` files, review levels and PII settings and add missing operational events. Preserve the existing metrics.
3. Update Helm settings in `charts/{authorization,sender,consumer}` and the AKS values as needed. Publish image and chart versions through the existing CI pipeline and update GitOps pins with the standard release process.
4. Verify JSON, log levels, redaction and duplicate handling locally. In dev, run a normal synthetic operation and a safe failure scenario. Check logs by service, namespace and time range, including Flux reconciliation.
5. Recreate an application Pod and confirm that previously delivered entries remain available. Check Alloy and Loki recovery, visibility of dropped entries, PVC utilization and retention.
6. Compare CPU, memory, local disk growth and Loki storage under normal and test loads. Record results, versions, retention settings and findings in the GitOps guide.

Once tracing is in place, verify TraceId values and Grafana links in both directions. Acceptance also requires resource measurements and a check for sensitive data in logs and span attributes.
