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
- [Operational checks](#operational-checks)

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

Authorization, Sender and Consumer call [AddFluxPayLogging](../../src/shared/FluxPayAPI.Shared.Application/Logging/OperationalLogging.cs) at startup. A single console provider emits newline-delimited JSON. Authorization records HTTP outcomes, failed Sender calls and token refresh failures. Sender reports gRPC outcomes, database commits and transport sends. Consumer records message processing attempts and terminal receive failures.

## Log entry format

```json
{"Timestamp":"2026-12-23T09:30:01Z","LogLevel":"Information","Category":"FluxPayAPI.Sender.BusinessLogic.CommandHandlers.CreateUserCommandHandler","EventId":2101,"EventName":"OutboxCommitted","State":{"Outcome":"success","MessageId":"d7307f0f-6382-4b2e-9733-f120a68be570"},"TraceId":"a8ad1ca9daab4a5b9a2199e3bc2f0e11","SpanId":"8d77dcafca6d1eb2"}
```

The console formatter writes the numeric event ID, event name, category and severity. It reads `TraceId` and `SpanId` from the current Activity. Both fields are null outside an active operation. The formatter omits free text, exception messages and scopes. Only approved technical fields from application categories enter `State`. Framework entries retain their category, event identity, level and exception type when available.

Use `State.MessageId` to correlate an outbox commit, transport send and Consumer attempt. A successful database commit establishes that the event was queued. A successful send records transport completion. Consumer processing has its own outcome and attempt count.

## Log levels and events

[LogEvent](../../src/shared/FluxPayAPI.Shared.Application/Logging/LogEvent.cs) defines the numeric IDs and names used by Grafana. Keep both stable across releases.

| Event ID | Event name | Source | Meaning |
| --- | --- | --- | --- |
| 1101 | `HttpCompleted` | Authorization middleware | The HTTP request completed. StatusCode and Outcome include handled errors. |
| 1102 | `HttpFailed` | Authorization middleware | An exception escaped the HTTP request pipeline. |
| 1201 | `SenderCallFailed` | TicketStore | The Sender CreateUser call failed with a gRPC status code. |
| 1202 | `SenderRejected` | TicketStore | Sender returned an unsuccessful CreateUser reply. |
| 1203 | `TokenRefreshFailed` | TicketStore | The token endpoint returned a refresh error. |
| 2101 | `OutboxCommitted` | Sender | The UserCreated event and its outbox entry were saved together. |
| 2102 | `OutboxMetricsFailed` | Sender | The background query for outbox metrics failed. |
| 2103 | `CreateUserFailed` | Sender | The CreateUser gRPC handler caught an exception. |
| 2104 | `CreateUserCompleted` | Sender | The CreateUser gRPC handler returned success. |
| 2201 | `DeliveryAttempt` | Sender | The transport started a send attempt. |
| 2202 | `DeliverySucceeded` | Sender | The transport completed a send attempt. |
| 2203 | `DeliveryFailed` | Sender | The transport reported a failed send attempt. |
| 3101 | `ConsumerRejected` | Consumer | The handler returned a business error. State.Outcome is rejected. |
| 3201 | `Consumed` | Consumer | The consumer attempt completed normally. State.TransportOutcome is success even when the business operation was rejected. |
| 3202 | `ConsumeAttemptFailed` | Consumer | The consumer raised an exception during a handling attempt. |
| 3203 | `ReceiveFailed` | Consumer | The receive pipeline failed. State.MessageId is null when the transport provides no ID. |

Correlate `ConsumerRejected` and `Consumed` by `State.MessageId` and `State.MessageType`. A business rejection followed by a completed attempt means the handler handled the rejection without throwing. The observer logs attempts even when metrics are disabled.

The notification queue allows three retries after the initial attempt. Filter on `State.MessageId` to see each `ConsumeAttemptFailed` and the final `Consumed` or `ReceiveFailed`. The successful delivery of a retry carries its actual attempt number. PostgreSQL outbox delivery can run after the originating request finishes. Sender and Consumer listen to MassTransit activities to propagate trace context through this boundary.

## Security and reliability

- Exclude passwords, connection strings, JWTs, refresh tokens, cookies, email addresses, Entra ID claims, card and account details, transaction data and full message bodies. CreateUser accepts an email address, so logging the entire payload or DTO would expose it.
- Keep business identifiers out of Loki labels. Use technical identifiers such as `MessageId` and `TraceId` to correlate messages, subject to access and retention requirements.
- Sender and Consumer explicitly disable IdentityModel PII output. Keep EF Core sensitive data logging disabled. Review library exceptions and HTTP filters, including SignalR tokens in query strings. Filter in the application before writing to stdout. Alloy masking rules can provide an additional safeguard.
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

Open [Grafana Explore](https://fluxpay-grafana.razumovsky.me/explore), select the `Loki` data source, choose a time range and filter by indexed labels first. The following examples assume the proposed log format.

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

The last query searches all three services for a shared TraceId. To filter by event type, use `| json event_id="EventId" | event_id="1101"`. To estimate the number of errors per service over time, run the following query.

```logql
sum by (service_name) (count_over_time(
  {namespace="fluxpay-dev"}
  | json level="LogLevel" | __error__="" | level=~"Error|Critical" [5m]
))
```

Flux logs may use a different JSON schema or plain text. A raw string search works in either case. [LogQL](https://grafana.com/docs/loki/latest/query/) · [Link logs and traces](https://grafana.com/docs/grafana/latest/datasources/tempo/configure-tempo-data-source/configure-trace-to-logs/).

## Operational checks

In Grafana Explore, query `{namespace="fluxpay-dev"} | json outcome="State.Outcome", transport="State.TransportOutcome", event="EventName", message_id="State.MessageId"`. The time range applies to the CRI timestamps. Use `{namespace="flux-system"}` for Flux reconciliation. The GitOps repository owns agent positions, storage and alert rules in `docs/monitoring/LOGGING.md`.
