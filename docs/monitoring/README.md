# FluxPay metrics on dev AKS

## Contents

| Design and collection | Queries and operations |
| --- | --- |
| [Start here](#start-here) · [Architecture and deployment decision](#architecture-and-deployment-decision) | [RED, USE, and the Four Golden Signals](#red-use-and-the-four-golden-signals) |
| [Prometheus configuration](#prometheus-configuration) | [SLI, SLO, and SLA](#sli-slo-and-sla) · [Do we need an SLA?](#what-an-sla-would-mean-here) |
| [Scrape targets and service discovery](#scrape-targets-and-service-discovery) | [Grafana dashboards](#grafana-dashboards) |
| [Target labels and cardinality](#target-labels-and-cardinality) | [Alerting rules](#alerting-rules) |
| [Metrics inventory and application contract](#metrics-inventory-and-application-contract) | [Alertmanager and notifications](#alertmanager-and-notifications) |
| [Implementation and acceptance](#implementation-and-acceptance) | |

## Start here

**Observability** is the ability to tell what's happening in a system from the signals it produces. A **metric** is a number that lets us see a trend, such as requests per second or how many messages are waiting. A **log** is a record of an event. A **trace** shows the path of an individual operation through services.

Here is what happens when Authorization finishes a request in 140 ms.

1. **Authorization** adds one observation to its request duration histogram. Its internal `/metrics` endpoint exposes the current totals.
2. **Prometheus** reads those totals over HTTP every 30 seconds. Reading the endpoint is called a **scrape**. Prometheus stores values with timestamps, so it can work out how much the totals changed between scrapes.
3. **Grafana** asks Prometheus for numbers using **PromQL**, Prometheus's query language, and plots the results. **Prometheus Operator** configures discovery and rules from Kubernetes resources such as `ServiceMonitor`.
4. **Prometheus** checks alert conditions, such as repeated failures. **Alertmanager** groups notifications and sends them to the right dev channel.

If people report slowness, start in Grafana with API latency and errors. Then look at how many messages are queued, how long the oldest unsent record in Sender’s database outbox has waited, and whether tasks are waiting for node resources. [Prometheus concepts](https://prometheus.io/docs/introduction/overview/)

## Architecture and deployment decision

![Flux provisions the metrics stack on AKS. Prometheus pulls from application and platform targets, Grafana queries its time-series database, and Alertmanager routes notifications.](metrics-architecture.drawio.svg)

| Option | Benefits | Operational trade-offs |
| --- | --- | --- |
| **Prometheus in AKS through FluxCD · chosen for dev** | We learn to set up the whole path ourselves, from an app exposing metrics to an alert arriving in the dev channel. Flux applies the config and the disk stays in Azure. | We look after updates, disk space, and recovery. An AKS or disk outage can also take down our monitoring. |
| **Azure Monitor managed service for Prometheus** | Azure operates the metrics backend and offers access to supported managed AKS control-plane metrics through its own integration. Useful if monitoring must survive loss of the AKS data plane or the team needs managed control-plane signals. | Uses an Azure Monitor workspace and Azure's managed collection and rule configuration. Verify ingestion and querying charges, retention, and Grafana integration before choosing it. |

The existing Azure DevOps flow is **Terraform Create → FluxCD Ansible → Cloudflare DNS**. Terraform creates AKS and any Azure-side prerequisites. Ansible bootstraps Flux, which reconciles the pinned `kube-prometheus-stack` Helm release and monitoring configuration. The PVC is part of the Helm release and the AKS Azure Disk CSI driver provisions its disk. Keep the application release free of a monitoring dependency so an observability failure cannot block application startup. If the pipeline should attest to monitoring readiness, add a separate verification step after bootstrap that waits for the monitoring Flux Kustomizations and checks the private readiness endpoints.

| Repository | Proposed changes during implementation |
| --- | --- |
| `FluxPayAPI` | Instrument .NET services and publish versioned app charts with dedicated internal metrics Services. Keep the design in this README. |
| `fluxcd-repository` | Add the `monitoring` namespace and Flux Kustomizations under `clusters/aks`. Add the pinned Helm release, values, and encrypted notification Secrets under `overlays/aks/monitoring/stack`. Put custom monitors, rules, and dashboard JSON under `overlays/aks/monitoring/config`. |
| Azure infrastructure | Use the existing dev AKS node pool and Azure Disk CSI. Add Terraform configuration only for additional Azure resources required by the agreed design. |

Create the namespace before the stack. Give the stack Kustomization a health check for the HelmRelease in `monitoring`. Give the configuration Kustomization a `dependsOn` on the healthy stack so its `ServiceMonitor`, `PodMonitor`, and `PrometheusRule` CRDs are available. Grafana, Prometheus, Alertmanager, and all metrics ports remain on private Services. Use port forwarding for the pilot. The diagrams are editable in Draw.io through their embedded SVG source. [Current GitOps layout](https://github.com/FluxPayProject/fluxcd-repository/tree/master/clusters/aks) · [Flux Kustomization dependencies](https://fluxcd.io/flux/components/kustomize/kustomizations/#dependencies) · [AKS control-plane metrics](https://learn.microsoft.com/en-us/azure/aks/control-plane-metrics-monitor)

## Prometheus configuration

The dev Terraform defaults and the Azure control plane both show three `Standard_D4s_v5` nodes, totaling 12 vCPU and 48 GiB of VM memory before Kubernetes reservations. On **12 December 2026**, the Mitra subscription in **North Europe** showed **20 regional vCPU** and **20 DSv5-family vCPU** as separate quotas. Three running workers use 12 vCPU and leave up to 8 for other resources and upgrade surge, subject to actual usage in both quotas. AKS was stopped during this check, so the table is a starting budget pending a live measurement against per-node allocatable resources and workload requests. [Dev Terraform defaults](../../terraform/infrastructure/environments/dev/variables.tf) · [Azure VM sizes](https://learn.microsoft.com/en-us/azure/virtual-machines/sizes/general-purpose/dsv5-series) · [Azure VM vCPU quotas](https://learn.microsoft.com/en-us/azure/virtual-machines/quotas)

| Component | Initial CPU request | Initial memory request | Footprint |
| --- | ---: | ---: | --- |
| Prometheus | 250m | 768 MiB | 1 replica |
| Grafana | 100m | 256 MiB | 1 replica, dashboards and datasource provisioned from Git |
| Alertmanager | 50m | 128 MiB | 1 replica, small PVC for notification state and silences |
| Prometheus Operator | 100m | 192 MiB | 1 replica |
| kube-state-metrics | 50m | 128 MiB | 1 replica |
| Node Exporter | 25m | 64 MiB | per eligible Linux node |
| **Subtotal on three nodes** | **625m** | **1,664 MiB** | Add rendered sidecars and other enabled containers to the actual total |

Prometheus stores its time series in its own database, the **TSDB**, on a **20 GiB Azure Disk PVC**. Keep up to **14 days** of data and set a **16 GB** retention threshold by size. If that threshold is reached first, Prometheus frees space by deleting old blocks. The PVC is larger so there is room for incoming writes and temporary files when data is merged. After seven days, check that at least seven days are actually queryable before relying on the weekly SLO. If the pod moves, the disk needs to attach to a worker in a compatible zone. [Prometheus storage](https://prometheus.io/docs/prometheus/latest/storage/) · [AKS Azure Disk CSI](https://learn.microsoft.com/en-us/azure/aks/azure-csi-disk-storage-provision)

**Helm values excerpt** · Release name `monitoring`, target namespace `monitoring`. The examples render with chart version `96.2.1`. Pin the reviewed version in the HelmRelease and audit its bundled rules and jobs before deploying.

<details>
<summary>Helm values for Prometheus</summary>

```yaml
kubeEtcd:
  enabled: false
kubeControllerManager:
  enabled: false
kubeScheduler:
  enabled: false
kubeProxy:
  enabled: false

prometheus:
  prometheusSpec:
    replicas: 1
    serviceDiscoveryRole: EndpointSlice
    scrapeInterval: 30s
    scrapeTimeout: 10s
    evaluationInterval: 30s
    retention: 14d
    retentionSize: 16GB
    overrideHonorLabels: true
    resources:
      requests:
        cpu: 250m
        memory: 768Mi
    storageSpec:
      volumeClaimTemplate:
        spec:
          storageClassName: managed-csi
          accessModes: [ReadWriteOnce]
          resources:
            requests:
              storage: 20Gi
    serviceMonitorNamespaceSelector:
      matchLabels:
        kubernetes.io/metadata.name: monitoring
    serviceMonitorSelector:
      matchLabels:
        release: monitoring
    podMonitorNamespaceSelector:
      matchLabels:
        kubernetes.io/metadata.name: monitoring
    podMonitorSelector:
      matchLabels:
        release: monitoring
    ruleNamespaceSelector:
      matchLabels:
        kubernetes.io/metadata.name: monitoring
    ruleSelector:
      matchLabels:
        release: monitoring
```

</details>

Verify that the chart's monitors and rules have the release label and live in the expected namespace. Keep checks for kubelet, nodes, workloads, and Prometheus itself. Review the bundled AKS control-plane checks against the sources we can actually scrape. Start with 30-second scrapes for apps and node health, and 60 seconds for secondary dependencies where that delay is fine. After a busy day and again after a week, check CPU, memory, the space used on the PVC, how many new samples we ingest per second, and the number of active series in `prometheus_tsdb_head_series`. That tells us whether to resize or collect fewer series. Set per-target sample or label limits after measuring normal output. A scrape that exceeds a limit can fail entirely. [Helm chart values](https://github.com/prometheus-community/helm-charts/blob/main/charts/kube-prometheus-stack/values.yaml) · [Operator API](https://prometheus-operator.dev/docs/api-reference/api/)

## Scrape targets and service discovery

A **scrape target** is one concrete address Prometheus reads, for example `http://10.244.1.18:9464/metrics` on a Sender pod. A **job** groups targets scraped with the same settings. With two Sender replicas, Prometheus reads both pod IPs and records `up` separately for each one. One healthy pod can keep serving requests while the other fails to expose metrics.

**Service discovery** means Prometheus gets the current list of targets from Kubernetes automatically. When a rollout replaces a pod and its IP changes, Prometheus learns the new address. We configure what to look for once.

![A labelled ServiceMonitor selects the Sender metrics Service and its named port. Kubernetes discovers a separate scrape target per pod, including pods added after a rollout.](scrape-discovery.drawio.svg)

Use a **ServiceMonitor** for FluxPay and for exporters with a stable Service. Its `namespaceSelector` identifies namespaces to search for Services. Its `selector` matches **Service metadata labels** and its `endpoints[].port` names a **Service port**. The Service selector separately matches the application Pods. With `serviceDiscoveryRole: EndpointSlice`, Kubernetes discovery follows the backing EndpointSlices. New pod addresses appear automatically after scaling or a rollout.

Use a **PodMonitor** for an exporter or controller with no metrics Service. Its `selector` matches **Pod metadata labels**, and `podMetricsEndpoints[].port` names the **pod container port**. The Prometheus CR selects the monitors in `monitoring` for both patterns. Use one collection path per endpoint to avoid duplicate series and double-counting. Inspect the rendered ClusterRole for EndpointSlice access and confirm the Prometheus ServiceAccount can list and watch endpoints in the intended namespaces.

Example for Authorization, Sender, and Consumer. Each app chart adds a dedicated ClusterIP metrics Service with the required metadata labels and the opt-in label from the selector. Each pod exposes a separate named `metrics` port bound to its metrics listener. Keep that port outside Ingress and apply the cluster's network policy conventions when restricting access. The values in the diagram are illustrative.

<details>
<summary>ServiceMonitor YAML for FluxPay</summary>

```yaml
apiVersion: monitoring.coreos.com/v1
kind: ServiceMonitor
metadata:
  name: fluxpay-apps
  namespace: monitoring
  labels:
    release: monitoring
spec:
  namespaceSelector:
    matchNames: [fluxpay-dev]
  selector:
    matchLabels:
      monitoring.fluxpay.io/scrape: "true"
  targetLabels:
    - app.kubernetes.io/name
  endpoints:
    - port: metrics
      path: /metrics
      interval: 30s
      scrapeTimeout: 10s
      relabelings:
        - targetLabel: environment
          replacement: dev
        - targetLabel: cluster
          replacement: fluxpay-dev-aks
        - sourceLabels: [__meta_kubernetes_service_label_app_kubernetes_io_component]
          targetLabel: service
          action: replace
```

</details>

Set the Service label `app.kubernetes.io/component` to the stable logical name `authorization`, `sender`, or `consumer` and verify it on every selected Service. Set `app.kubernetes.io/name` to the chart's workload name such as `fluxpay-auth`. The three current application Services use `http` and, for Sender, `grpc`. Dedicated metrics listeners and Services are sprint work. For a PodMonitor that emits the same application metrics, map the equivalent pod metadata into the same label contract. [Application charts](../../charts) · [Prometheus Operator discovery guide](https://prometheus-operator.dev/docs/getting-started/design/)

| What you see | Meaning and next check |
| --- | --- |
| Two Sender replicas, two healthy targets | Expect `up{namespace="fluxpay-dev",service="sender"}` to return two series with distinct instances. Check that the count changes after a scale operation. |
| Target exists with `up == 0` | Check its error in **Status → Targets**, then the port, listener, path, and access from Prometheus. Inspect `scrape_duration_seconds` and `scrape_samples_post_metric_relabeling`. |
| No target appears | Check monitor selection, Service metadata, named port, EndpointSlices, discovery RBAC, and dropped targets. Evaluate `absent(up{namespace="fluxpay-dev",service="sender"})` and compare target count with the expected replica count to catch partial discovery. |
| `up == 1` but an expected metric is missing | Check the raw exposition and metric relabeling. Check application coverage and public reachability separately. |

[Back to contents](#contents)

## Target labels and cardinality

**Labels** are key-value pairs such as `service="sender"` or `instance="10.244.1.18:9464"`. A metric name and one exact set of labels identify a **time series**, which is a list of timestamped values. A **sample** is one value at one time. Filter on `service="sender"` to see Sender, and keep `instance` when you need to compare its replicas. Kubernetes labels can become Prometheus labels if we copy or map them in the monitor.

| Label | Source | Use |
| --- | --- | --- |
| `environment`, `cluster` | Stable target relabeling on app monitors | Scope app queries and distinguish clusters. For outgoing platform alerts, also set matching Prometheus `externalLabels` when adding multi-cluster routing. External labels alone do not label local query results. |
| `namespace`, `service` | Kubernetes discovery and explicit mapping | Group a service across replicas and identify the owning namespace. App queries use the logical service name. |
| `job`, `instance`, `pod` | Operator discovery and target configuration | Find the collection job, endpoint, and replica. Keep per-replica detail for debugging and aggregate it away in overview panels. |
| `node` | Workload state or a deliberate label added to a node job | Correlate node pressure with workloads. Node Exporter examples group by `instance`; map node identity explicitly for cross-source joins. |
| `route`, `outcome`, `queue` | App instrumentation or a selected exporter | Split RED by a registered route template, bounded outcome, or an allowlisted queue. |

**Cardinality** is how many distinct series a metric creates. With two replicas and three possible outcomes there can be up to six series for a plain counter. If we use an exact URL with a different transaction ID for every request, the number can keep growing. Use a stable route template instead. A histogram with ten finite bucket limits creates 13 series per label combination: 11 buckets including `+Inf`, plus `_sum` and `_count`. With 20 routes, three outcomes, and six replicas that is up to 4,680 series for one histogram.

**Relabeling** applies rules to labels. Use `relabelings` before the scrape to select or tag targets and `metricRelabelings` after the scrape to drop samples we do not need, such as metrics for other queues. Keep `le` (the bucket's upper bound) and any labels used by queries. With `overrideHonorLabels: true`, target labels win if a target's own metrics use the same label name. Track the active series count by job as the stack grows. [Prometheus naming and labels](https://prometheus.io/docs/practices/naming/) · [Prometheus relabeling](https://prometheus.io/docs/prometheus/latest/configuration/#relabel_config)

## Metrics inventory and application contract

An **exporter** exposes metrics for an existing system in a format Prometheus can read. For example, Node Exporter reads CPU and memory information from each worker and exposes it over HTTP. Our .NET services will expose their own request and message metrics.

| Source | First signals | Why collect them |
| --- | --- | --- |
| **Authorization** · public ASP.NET Core and YARP entry point | Completed requests/s, server error rate, p95, and successful responses within 200 ms for selected API routes | Shows the outcome seen at the API boundary and exposes dependency latency through the user-facing path. |
| **Sender** · HTTP/gRPC and transactional outbox | HTTP RED, gRPC status and latency for critical calls, oldest pending outbox age | A healthy HTTP response can still leave work waiting in PostgreSQL. |
| **Consumer** · MassTransit and SignalR | Processed/s, terminal failures, handler p95, and queue backlog | A consumer can look healthy to Kubernetes while message processing stalls. |
| **Traefik** · public ingress | Requests, 5xx, latency per router or service where enabled | Shows failures that may occur before a request reaches Authorization. Keep frontend assets and unrelated routers out of the application SLO. |
| **RabbitMQ** · `rabbitmq-dev` | Ready and unacknowledged messages, consumer count, broker resource alarms | Distinguishes slow consumption from a stalled or absent consumer. Scrape per-queue metrics from the detailed endpoint for the two known queues. |
| **PostgreSQL / CloudNativePG** · `pgsql-dev` | Instance availability, connections versus capacity, and storage usage | Connection and storage pressure can slow or block both Sender and Consumer. Verify the CNPG metrics and labels on the installed version. |
| **Valkey** · `valkey-dev` | Availability, connection errors, and memory pressure | Authorization depends on it for Data Protection keys. Add an exporter after the initial collection set if availability or memory is a meaningful blind spot. |
| **Node Exporter** · one DaemonSet pod per eligible Linux worker | Node CPU, available memory, filesystem space, CPU pressure where available | Covers machine-level resource utilization and saturation. Verify scheduling and host metric access on every intended AKS worker. |
| **Kubelet / cAdvisor** | Container CPU and working set memory | Shows which workloads consume node resources. |
| **kube-state-metrics** | Node conditions, desired and available replicas, pod state, resource requests and restarts | Exposes Kubernetes object state to compare desired capacity with observed usage. |
| **Flux and the monitoring stack** | Reconciliation readiness, scrape health, TSDB series growth and disk usage, rule and notification failures | Detects broken rollouts and failures in the monitoring chain itself. Use Flux's documented kube-state-metrics resource configuration or confirm the Flux Operator metric schema before writing a readiness rule. |

Enable Traefik's Prometheus endpoint and verify router or service label settings before building edge panels. Use RabbitMQ port `15692`, the `/metrics/detailed` path, and the `queue_coarse_metrics` and `queue_consumer_count` metric families. Filter to the application vhost and two queues. Scrape through one broker discovery path and confirm queue ownership semantics before aggregating across brokers. Use the CNPG built-in instance metrics endpoint with the existing operator if the installed release supports the desired metrics. [Traefik Prometheus metrics](https://doc.traefik.io/traefik/observability/metrics/prometheus/) · [RabbitMQ Prometheus monitoring](https://www.rabbitmq.com/docs/prometheus) · [CloudNativePG monitoring](https://cloudnative-pg.io/docs/devel/monitoring/) · [Flux metrics](https://fluxcd.io/flux/monitoring/metrics/)

**Application metric contract.** Agree on each metric's name, unit, and labels so app code, dashboards, and alerts use the same definition. The .NET services record the values and expose them at the internal `/metrics` endpoint. Check the actual output before building panels. Record HTTP observations against route templates and skip health checks, metrics requests, static files, and WebSocket upgrades. Use a fixed value such as `unmatched` for an unknown route. [ASP.NET Core metrics](https://learn.microsoft.com/en-us/aspnet/core/log-mon/metrics/built-in) · [Prometheus instrumentation practices](https://prometheus.io/docs/practices/instrumentation/)

- A **counter** adds up events, such as terminal message failures. It can reset when a process restarts.
- A **gauge** shows the current value, such as the age of the oldest outbox item. It can go up or down.
- A **histogram** counts observations by threshold. For request latency it can answer both “How many took at most 200 ms?” and “Roughly how slow were the slowest requests?” Prometheus exposes bucket counts as `_bucket`, the total number of observations as `_count`, and their total duration as `_sum`. [Prometheus metric types](https://prometheus.io/docs/concepts/metric_types/)

| Metric | Type | Labels and semantics |
| --- | --- | --- |
| `fluxpay_http_request_duration_seconds` | Classic histogram | `route`, `outcome` from `success` (2xx/3xx), `client_error` (4xx), `server_error` (5xx or configured server-side failure). Observe once per completed request. Use finite bounds such as `0.025, 0.05, 0.1, 0.15, 0.2, 0.3, 0.5, 1, 2, 5` seconds. |
| `fluxpay_message_processing_duration_seconds` | Classic histogram | `queue`, `outcome` from `success`, `error`. Observe each finished handler attempt, including retries. |
| `fluxpay_message_terminal_failures_total` | Counter | `queue`. Increment once when the configured failure policy stops retrying and the message is faulted. |
| `fluxpay_outbox_oldest_pending_age_seconds` | Gauge | Export the age in seconds of the oldest undelivered Sender outbox entry and export zero for an empty outbox. Cache the database query at a fixed interval and surface collection failures explicitly. |

Run the first scrape against each new instrument and verify units, bucket boundaries, low-volume exposure, and consistent labels on every replica. Check whether a cancelled request appears as a server or client cancellation in the actual middleware ordering. Record the policy before including it in the SLO. If the public mutating endpoint returns an accepted response before asynchronous work completes, track outbox and consumer health now and design a separate end-to-end completion SLI once the product team defines the completion event.

## RED, USE, and the Four Golden Signals

Use the three approaches to read the same system from different angles.

| Approach | Question it answers | FluxPay example |
| --- | --- | --- |
| **RED** · Rate, Errors, Duration | How much work is the service doing? How often does it fail? How long does it take? | Authorization handles 20 requests/s, 2% return server errors, and its p95 is 180 ms. |
| **USE** · Utilization, Saturation, Errors | How busy is a resource? Is work waiting for it? Is the resource failing? | CPU is 80% busy, runnable work sometimes waits for CPU, and a filesystem reports errors. |
| **Four Golden Signals** · traffic, latency, errors, saturation | What do users experience, and is something running out of room? | Traffic rises, API latency increases, errors appear, and the RabbitMQ queue grows. |

**Utilization** is how much of a resource is busy. **Saturation** is work piling up or waiting for that resource. A busy CPU with no work waiting can be fine. A queue that keeps growing or a rise in CPU wait time tells us work is spending more time waiting. **p95** is the value at or below which roughly 95% of observations fall. A p95 of 180 ms means about 95 out of 100 observed requests finished within 180 ms.

To read a PromQL query, start from the inside. In Q1, `{namespace="fluxpay-dev"}` selects the dev series. The `[5m]` window gives `rate` the last five minutes, and `rate` estimates how fast each counter grew per second. `sum by (service)` then adds the rates of all replicas for each service. Do the rate calculation first so independent restarts do not distort the service total. Q1–Q3 depend on the proposed app metrics. Match the platform queries to the actual labels after deployment. [PromQL functions](https://prometheus.io/docs/prometheus/latest/querying/functions/)

### Service queries

<details>
<summary>PromQL examples · Q1–Q3</summary>

```promql
# Q1 · RED rate / Golden Signals traffic · completed requests per second
sum by (service) (
  rate(fluxpay_http_request_duration_seconds_count{namespace="fluxpay-dev"}[5m])
)

# Q2 · RED errors / Golden Signals errors · fraction of observed HTTP requests
(
  sum by (service) (
    rate(fluxpay_http_request_duration_seconds_count{namespace="fluxpay-dev",outcome="server_error"}[5m])
  )
  or on (service)
  0 * sum by (service) (
    rate(fluxpay_http_request_duration_seconds_count{namespace="fluxpay-dev"}[5m])
  )
)
/
sum by (service) (
  rate(fluxpay_http_request_duration_seconds_count{namespace="fluxpay-dev"}[5m])
)

# Q3 · RED duration / Golden Signals latency · p95 in seconds
histogram_quantile(0.95,
  sum by (service, le) (
    rate(fluxpay_http_request_duration_seconds_bucket{namespace="fluxpay-dev",outcome="success"}[5m])
  )
)
```

</details>

Q2 divides server errors by all completed requests. The `or` branch supplies zero errors if there is traffic but the error series has never appeared. With no traffic, an error percentage has no meaning. Q3 estimates p95 from the histogram. Fast errors can make an all-request latency graph look healthy, so the first graph uses successful responses and failed-request latency can sit beside it. For a route view, group by `service, route` in all parts of the query. Keep `le` in the histogram grouping so Prometheus can still see the bucket limits.

### Resource and asynchronous queries

<details>
<summary>PromQL examples · Q4–Q13</summary>

```promql
# Q4 · USE utilization · non-idle CPU fraction per worker
1 - avg by (instance) (rate(node_cpu_seconds_total{mode="idle"}[5m]))

# Q5 · USE utilization · memory in use as a fraction of total
1 - node_memory_MemAvailable_bytes / node_memory_MemTotal_bytes

# Q6 · USE saturation · fraction of wall time with CPU pressure (Linux PSI)
rate(node_pressure_cpu_waiting_seconds_total[5m])

# Q7 · USE errors · filesystem stat errors on device mounts
node_filesystem_device_error{device=~"/dev/.*"} > 0

# Q8 · Golden Signals saturation · ready messages in each application queue
max by (vhost, queue) (
  rabbitmq_detailed_queue_messages_ready{queue=~"event-queue|notification-queue"}
)

# Q9 · Golden Signals saturation · oldest pending Sender outbox item (seconds)
max by (service) (
  fluxpay_outbox_oldest_pending_age_seconds{namespace="fluxpay-dev",service="sender"}
)

# Q10 · Container usage · CPU cores per application pod
sum by (namespace, pod) (
  rate(container_cpu_usage_seconds_total{namespace="fluxpay-dev",container!="",container!="POD",image!=""}[5m])
)

# Q11 · Workload errors · Kubernetes restarts over 15 minutes
sum by (pod) (
  increase(kube_pod_container_status_restarts_total{namespace="fluxpay-dev"}[15m])
)

# Q12 · Async processing duration · p95 seconds for successful attempts
histogram_quantile(0.95,
  sum by (queue, le) (
    rate(fluxpay_message_processing_duration_seconds_bucket{namespace="fluxpay-dev",outcome="success"}[5m])
  )
)

# Q13 · Async processing rate and attempt errors · attempts/s, split by outcome
sum by (queue, outcome) (
  rate(fluxpay_message_processing_duration_seconds_count{namespace="fluxpay-dev"}[5m])
)
```

</details>

Q6 uses Linux **PSI** (Pressure Stall Information), which measures time lost waiting for resources. For CPU, it shows how often at least one runnable task had to wait. Verify that the Node Exporter collector is enabled. If PSI is unavailable, `node_load1` divided by the CPU count is a rough signal. It can include tasks waiting on I/O, so label it as load per CPU. Memory pressure, pending pods, and low disk space each tell a different story.

For the message path, Q8 asks **how many messages are waiting**, while Q9 asks **how long the oldest unsent outbox record has been waiting**. A queue can have only a few messages and still be stuck. For Q8, the dev query takes the highest reported depth for each logical queue. Check queue ownership before changing the aggregation if the broker topology changes. Use `increase(fluxpay_message_terminal_failures_total{namespace="fluxpay-dev"}[15m])` to see how many messages gave up retrying in the last 15 minutes. [Google SRE monitoring principles](https://sre.google/sre-book/monitoring-distributed-systems/) · [USE method](https://www.brendangregg.com/usemethod.html)

[Back to contents](#contents)

## SLI, SLO, and SLA

| Term | FluxPay dev meaning |
| --- | --- |
| **SLI · service level indicator** | The measured fraction of eligible Authorization requests that complete successfully within 200 ms. |
| **SLO · service level objective** | A proposed target of **95% or higher over a rolling seven-day window** for that SLI. The dev owner approves the route list and target before reporting it. |
| **SLA · service level agreement** | A promise the service provider makes to its users or another team, with a way to tell if it was kept and what happens if it was missed. |

### What an SLA would mean here

Imagine a team agrees to **99.9% successful requests per calendar month**, measured at the public API entry point. With 10,000 counted requests that month, up to 10 can fail and the promise is still met. If 11 fail, the agreed response kicks in. For an internal SLA, that might be an incident review with the dependent team and a deadline for a fix plan. The agreement also says which requests count, how planned maintenance is handled, who owns the measurement, and how the result is reported.

For FluxPay dev, start with an **SLO** so we can measure and improve reliability during the pilot. Turning that target into an SLA is extra work when nobody depends on dev for a promised level of service. Show **Not applicable** on the dashboard for now. If another team later relies on dev, agree on an internal SLA with them and choose a target and consequence they actually need. Use the agreed measurement point. Authorization's internal metrics alone cannot measure an SLA for the public API if requests never reach Authorization. [Google SRE on SLI, SLO, and SLA](https://sre.google/sre-book/service-level-objectives/)

### How we calculate the dev SLI

**Decide which requests count.** The examples use the public YARP route template `/sender/{**catch-all}` as a proposed starting point, pending team approval. Use the same `route` filter in the good count and the total count. Count 2xx and 3xx as successes and 5xx as failures. The pilot excludes expected 4xx. Review which 4xx matter to users, for example throttling. Authorization can only count requests that reach it. To check that the API is reachable from outside, use an ingress metric or a probe that makes its own requests from outside the cluster. [Authorization routes on AKS](../../src/authorization/FluxPayAPI.Authorization.Presentation/appsettings.Kubernetes.json)

**Read the buckets.** Think of them as counters for thresholds. A 140 ms request adds one to the buckets for 150 ms, 200 ms, and every higher threshold. It does not add to the 100 ms bucket. In this classic histogram, the counts are **cumulative**, so `le="0.2"` already includes every request at or under 200 ms. Take that bucket for successful requests and divide it by `_count` for all eligible requests.

If 950 out of 1,000 eligible requests succeeded within 200 ms, the SLI is **950 ÷ 1,000 = 95%**. That meets the SLO exactly. With 949, it falls to 94.9%. Both a 5xx and a success above 200 ms use one slot in the error budget. The p95 panel estimates a latency value, while the SLI query counts the share that met a fixed threshold. `increase(...[7d])` estimates the change in a counter over the last seven days and accounts for resets. It can show fractional counts because it estimates at the window edges. [Prometheus histograms](https://prometheus.io/docs/practices/histograms/) · [PromQL counter increase](https://prometheus.io/docs/prometheus/latest/querying/functions/#increase)

```promql
# S1 · seven-day SLI as a fraction. For a percent unit, Grafana formats 0.95 as 95%.
(
  sum by (service) (
    increase(fluxpay_http_request_duration_seconds_bucket{
      namespace="fluxpay-dev",service="authorization",route="/sender/{**catch-all}",outcome="success",le="0.2"
    }[7d])
  )
  or on (service)
  0 * sum by (service) (
    increase(fluxpay_http_request_duration_seconds_count{
      namespace="fluxpay-dev",service="authorization",route="/sender/{**catch-all}",outcome=~"success|server_error"
    }[7d])
  )
)
/
sum by (service) (
  increase(fluxpay_http_request_duration_seconds_count{
    namespace="fluxpay-dev",service="authorization",route="/sender/{**catch-all}",outcome=~"success|server_error"
  }[7d])
)

# S2 · seven-day eligible request count for the SLI
sum by (service) (
  increase(fluxpay_http_request_duration_seconds_count{
    namespace="fluxpay-dev",service="authorization",route="/sender/{**catch-all}",outcome=~"success|server_error"
  }[7d])
)
```

A **recording rule** runs a query regularly and saves its result as a new series so Grafana and alert rules can reuse it. Save S1 as `fluxpay:slo_good_ratio:7d` every five minutes and show S2 beside it. Use the same good/total calculation for the 1h and 5m rules, evaluated every 30 seconds. If a future SLA uses the same measurement, set the agreed reporting boundaries. A calendar month has a fixed start and end. A rolling `[30d]` query answers a different question.

```promql
# S3 · fraction of the seven-day error budget remaining (can go negative)
1 - (1 - fluxpay:slo_good_ratio:7d) / 0.05

# S4 · burn rate relative to the seven-day SLO target, observed over one hour
(1 - fluxpay:slo_good_ratio:1h) / 0.05
```

**Error budget** is how much can go wrong while still meeting the target. With a 95% SLO, the budget is 5% of eligible requests. **Burn rate** compares the current bad-request share to that 5%. If 10% are bad over the last hour, the burn rate is `10% ÷ 5% = 2×`. That tells us we are spending the budget twice as fast as the target allows at a steady request rate.

Show **No traffic** when the eligible count is zero, **No data** when required metrics are missing, and **Incomplete window** when there is not yet a full seven days of collection or known gaps make the result unreliable. Keep a collection status panel beside the score. A stopped cluster or missing target can leave holes even when some data remains.

[Back to contents](#contents)

## Grafana dashboards

Use the service dashboard first when somebody reports a problem. Open the AKS dashboard if a queue is backing up or workers may be under pressure. Use the SLO dashboard to check the seven-day target. Start each dashboard with the few numbers that tell you where to look next. The default time range is six hours for service and platform health and seven days for SLO.

| Dashboard | First row | Drill-down |
| --- | --- | --- |
| **FluxPay · Service health** | Requests/s (Q1), server error % (Q2), successful p95 (Q3), and active incident links | RED by service and route, failed-request latency, Traefik boundary traffic and 5xx, queue depth (Q8), outbox age (Q9), and processing rates/duration (Q12–Q13). This dashboard covers all Four Golden Signals. |
| **FluxPay · AKS and dependencies** | Ready workers, unavailable app replicas, CPU and memory utilization (Q4–Q5), and pressure (Q6) | USE by node, filesystem errors (Q7) and free space, container CPU (Q10), restart changes (Q11), Kubernetes resource requests versus allocatable, queue consumers, CNPG connections, and monitoring disk growth. Link to the affected workload. |
| **FluxPay · Authorization SLO** | SLI versus 95% (S1), eligible requests (S2), error budget remaining (S3), and coverage state | Seven-day trend and short-window burn rate (S4), breakdown of slow successful responses and server errors, and objective details including its boundary and eligibility. Show SLA as **Not applicable** until a commitment exists. |

Format seconds as milliseconds for request latency, ratios on a 0–1 scale as percentages, counts as messages or requests, CPU in cores or percent, and memory or disk in bytes. Use `service` and `route` on the service dashboard, and node and namespace on the platform dashboard. Populate variables from the inventory or matching Prometheus series. Only offer a cluster filter if the underlying metrics carry a consistent cluster label. Keep one selected service by default on detail panels and allow all services on the overview.

**Provisioning through Flux.** Commit the three dashboard JSON files and the ConfigMap generator together. Reference a stable datasource UID in each JSON and use stable dashboard UIDs for links in alerts. Keep each dashboard's stable `uid` and remove the environment-specific numeric `id` from the JSON. Limit dashboard discovery to `monitoring` and keep provisioned dashboards editable through Git. Use a dedicated Grafana folder provider for FluxPay when organising dashboards and include the folder configuration in the same release. [Grafana provisioning](https://grafana.com/docs/grafana/latest/administration/provisioning/) · [Stack Grafana values](https://github.com/prometheus-community/helm-charts/blob/main/charts/kube-prometheus-stack/values.yaml)

```text
overlays/aks/monitoring/config/
├── kustomization.yaml
├── monitors/
├── rules/
└── dashboards/
    ├── fluxpay-service-health.json
    ├── fluxpay-aks-dependencies.json
    └── fluxpay-authorization-slo.json
```

```yaml
# In the stack Helm values. Use this UID in each JSON panel datasource reference.
grafana:
  sidecar:
    dashboards:
      enabled: true
      searchNamespace: monitoring
      label: grafana_dashboard
      labelValue: "1"
      provider:
        allowUiUpdates: false
    datasources:
      enabled: true
      uid: fluxpay-dev-prometheus
```

```yaml
# Excerpt from config/kustomization.yaml
apiVersion: kustomize.config.k8s.io/v1beta1
kind: Kustomization
namespace: monitoring
configMapGenerator:
  - name: fluxpay-grafana-dashboards
    files:
      - dashboards/fluxpay-service-health.json
      - dashboards/fluxpay-aks-dependencies.json
      - dashboards/fluxpay-authorization-slo.json
    options:
      disableNameSuffixHash: true
      labels:
        grafana_dashboard: "1"
```

Use separate ConfigMaps if the combined JSON approaches the ConfigMap size limit. Recreate Grafana during acceptance and confirm the dashboards reappear with their intended folder, datasource, and stable URLs. Mark delayed or missing samples visibly. Users should be able to distinguish missing data, zero traffic, and genuinely healthy results.

## Alerting rules

An **alert** is a condition that should get someone's attention. It needs a clear action. High CPU can be something to look at on a dashboard. With no Authorization replicas able to serve users for five minutes, someone should investigate now. In our examples `for: 5m` means the condition must stay true for five minutes of rule evaluations before it fires. Send `critical` to the urgent dev channel and `warning` to the normal dev channel. Agree who follows up during the pilot.

| Priority | Alert | First response |
| --- | --- | --- |
| Critical | Authorization has zero available replicas for 5m while desired replicas exceed zero | Check workload events, pods, and ingress before restarting or rolling back. |
| Critical | Authorization burns more than 6× budget in both 1h and 5m, with enough traffic in both windows | Open the service and SLO views, identify recent deploys, failing routes, or slow dependencies. |
| Critical | Prometheus PVC has less than 10% remaining for 10m | Inspect TSDB ingestion and actual filesystem usage. Free capacity by reducing collection or expand storage if supported. |
| Warning | A FluxPay scrape target is down for 5m, or an expected app has no discovered targets for 5m | Check the target error, Services, EndpointSlices, and replica count. |
| Warning | The oldest pending Sender outbox record is more than 120s old for 10m | Check broker reachability, publish retries, and connection health. |
| Warning | A known RabbitMQ queue has messages waiting and no consumers for 10m | Check Consumer readiness, connectivity, and queue bindings. |
| Warning | Monitoring rules or Alertmanager notifications keep failing | Start with the stack's bundled rules and check their actual names and labels in the pinned chart. |

In the example, an SLO alert requires more than 6× burn in both the 1h and 5m windows. With a 5% error budget, that means more than 30% of counted requests are bad in each window. The hour captures budget impact over a longer period. The last five minutes checks that the bad share is still high. The rule also requires at least 20 eligible requests in the hour and at least five in the short window so it does not fire on a couple of test calls. Tune those thresholds with real dev traffic. For the seven-day scorecard, add S1 as a recording rule with a five-minute group interval. [Google SRE multi-window burn-rate alerts](https://sre.google/workbook/alerting-on-slos/) · [Prometheus alerting rules](https://prometheus.io/docs/prometheus/latest/configuration/alerting_rules/)

<details>
<summary>PrometheusRule YAML · recording rules and alerts</summary>

```yaml
apiVersion: monitoring.coreos.com/v1
kind: PrometheusRule
metadata:
  name: fluxpay-dev-metrics
  namespace: monitoring
  labels:
    release: monitoring
spec:
  groups:
    - name: fluxpay.dev.slo
      interval: 30s
      rules:
        - record: fluxpay:slo_eligible_requests:1h
          expr: |
            sum by (service) (increase(fluxpay_http_request_duration_seconds_count{
              namespace="fluxpay-dev",service="authorization",route="/sender/{**catch-all}",outcome=~"success|server_error"
            }[1h]))
        - record: fluxpay:slo_eligible_requests:5m
          expr: |
            sum by (service) (increase(fluxpay_http_request_duration_seconds_count{
              namespace="fluxpay-dev",service="authorization",route="/sender/{**catch-all}",outcome=~"success|server_error"
            }[5m]))
        - record: fluxpay:slo_good_ratio:1h
          expr: |
            (
              sum by (service) (increase(fluxpay_http_request_duration_seconds_bucket{
                namespace="fluxpay-dev",service="authorization",route="/sender/{**catch-all}",outcome="success",le="0.2"
              }[1h]))
              or on (service) 0 * fluxpay:slo_eligible_requests:1h
            )
            / fluxpay:slo_eligible_requests:1h
        - record: fluxpay:slo_good_ratio:5m
          expr: |
            (
              sum by (service) (increase(fluxpay_http_request_duration_seconds_bucket{
                namespace="fluxpay-dev",service="authorization",route="/sender/{**catch-all}",outcome="success",le="0.2"
              }[5m]))
              or on (service) 0 * fluxpay:slo_eligible_requests:5m
            )
            / fluxpay:slo_eligible_requests:5m
        - alert: FluxPayAuthorizationBudgetBurn
          expr: |
            ((1 - fluxpay:slo_good_ratio:1h) / 0.05 > 6)
            and on (service) ((1 - fluxpay:slo_good_ratio:5m) / 0.05 > 6)
            and on (service) (fluxpay:slo_eligible_requests:1h >= 20)
            and on (service) (fluxpay:slo_eligible_requests:5m >= 5)
          for: 2m
          labels:
            severity: critical
            team: fluxpay
          annotations:
            summary: "Authorization is rapidly consuming its latency error budget"
            description: "The 5-minute and 1-hour burn rates are both above 6x."
    - name: fluxpay.dev.health
      rules:
        - alert: FluxPayAuthorizationUnavailable
          expr: |
            (kube_deployment_status_replicas_available{namespace="fluxpay-dev",deployment="fluxpay-auth"} == 0)
            and on (namespace, deployment)
            (kube_deployment_spec_replicas{namespace="fluxpay-dev",deployment="fluxpay-auth"} > 0)
          for: 5m
          labels:
            severity: critical
            team: fluxpay
            service: authorization
          annotations:
            summary: "Authorization has no available replicas"
            description: "Check deployment events and the backing pods in fluxpay-dev."
        - alert: FluxPayScrapeTargetDown
          expr: up{namespace="fluxpay-dev",service=~"authorization|sender|consumer"} == 0
          for: 5m
          labels:
            severity: warning
            team: fluxpay
          annotations:
            summary: "Cannot scrape {{ $labels.service }} at {{ $labels.instance }}"
            description: "Inspect the target error in Prometheus."
        - alert: FluxPayScrapeTargetsMissing
          expr: |
            absent(up{namespace="fluxpay-dev",service="authorization"})
            or absent(up{namespace="fluxpay-dev",service="sender"})
            or absent(up{namespace="fluxpay-dev",service="consumer"})
          for: 5m
          labels:
            severity: warning
            team: fluxpay
          annotations:
            summary: "No scrape targets discovered for {{ $labels.service }}"
            description: "Check monitor selection, the named metrics port, and EndpointSlices."
        - alert: FluxPaySenderOutboxStalled
          expr: |
            max by (service) (
              fluxpay_outbox_oldest_pending_age_seconds{namespace="fluxpay-dev",service="sender"}
            ) > 120
          for: 10m
          labels:
            severity: warning
            team: fluxpay
          annotations:
            summary: "Sender outbox has been waiting to publish"
            description: "Check RabbitMQ connectivity and Sender publish retries."
        - alert: FluxPayQueueWithoutConsumers
          expr: |
            (max by (vhost, queue) (
              rabbitmq_detailed_queue_messages_ready{queue=~"event-queue|notification-queue"}
            ) > 0)
            and on (vhost, queue)
            (max by (vhost, queue) (
              rabbitmq_detailed_queue_consumers{queue=~"event-queue|notification-queue"}
            ) == 0)
          for: 10m
          labels:
            severity: warning
            team: fluxpay
          annotations:
            summary: "Queue {{ $labels.queue }} has work waiting and no consumers"
            description: "Check Consumer readiness, RabbitMQ connectivity, and queue bindings."
        - alert: FluxPayPrometheusDiskPressure
          expr: |
            kubelet_volume_stats_available_bytes{namespace="monitoring",persistentvolumeclaim=~"prometheus-.*"}
            /
            kubelet_volume_stats_capacity_bytes{namespace="monitoring",persistentvolumeclaim=~"prometheus-.*"}
            < 0.10
          for: 10m
          labels:
            severity: critical
            team: fluxpay
          annotations:
            summary: "Prometheus has less than 10% free space"
            description: "Check the PVC and TSDB growth before the next compaction."
```

</details>

The available-replica alert detects an existing Deployment with zero available pods. During acceptance, also check what happens if the Deployment disappears and if a rollout has fewer healthy targets than expected. Add a comparison to the desired workload inventory if that requires a notification. Verify the rendered PVC name and the kubelet PVC metric availability and avoid duplicating any selected bundled rule that covers the same failure.

[Back to contents](#contents)

## Alertmanager and notifications

**Prometheus** decides whether a rule is firing. **Alertmanager** decides how to deliver the message. For example, if two Sender scrapes fail, their alerts can go in one grouped notification. Set a short wait so related alerts arrive together, route `critical` to the urgent dev channel, and enable a recovery message when the alert resolves. The example uses a webhook, an HTTP endpoint that accepts Alertmanager's notification payload. If the chosen service has a native receiver, use it directly. [Alertmanager configuration](https://prometheus.io/docs/alerting/latest/configuration/)

Keep this configuration with the Flux-managed Helm values. Supply the two URL files through a SOPS-encrypted Kubernetes Secret named `monitoring-notification-urls` in the `monitoring` namespace. Use keys `warning-url` and `critical-url` and deploy the encrypted Secret with the stack so it exists before the pods start. Do not commit real receiver URLs in Helm values. Give Alertmanager a small 2 GiB PVC using `managed-csi` for state and silences during restarts.

<details>
<summary>Alertmanager Helm values and routes</summary>

```yaml
alertmanager:
  alertmanagerSpec:
    replicas: 1
    resources:
      requests:
        cpu: 50m
        memory: 128Mi
    secrets:
      - monitoring-notification-urls
    storage:
      volumeClaimTemplate:
        spec:
          storageClassName: managed-csi
          accessModes: [ReadWriteOnce]
          resources:
            requests:
              storage: 2Gi
  config:
    inhibit_rules: []
    route:
      receiver: dev-warning
      group_by: [alertname, namespace, service]
      group_wait: 30s
      group_interval: 5m
      repeat_interval: 4h
      routes:
        - receiver: dev-discard
          matchers:
            - alertname="Watchdog"
        - receiver: dev-critical
          matchers:
            - severity="critical"
          repeat_interval: 1h
    receivers:
      - name: dev-discard
      - name: dev-warning
        webhook_configs:
          - url_file: /etc/alertmanager/secrets/monitoring-notification-urls/warning-url
            send_resolved: true
      - name: dev-critical
        webhook_configs:
          - url_file: /etc/alertmanager/secrets/monitoring-notification-urls/critical-url
            send_resolved: true
```

</details>

`Watchdog` is a built-in alert that fires all the time, like a regular “still alive” message. Keep it out of dev chat. To use it as a heartbeat, send it to an external checker and have that checker report when the messages stop. A full AKS outage can take down Prometheus and Alertmanager together, so the check must run elsewhere. A **silence** temporarily mutes matching alerts, for example during maintenance. **Inhibition** mutes related symptoms while a known cause is already firing. Add it once real incidents show which alerts belong together.

## Implementation and acceptance

Take a small vertical slice first. In dev, deploy the stack, scrape one Authorization replica, plot Q1 and Q3, and make one test alert reach the dev channel. That shows the whole path works before we add every dependency and panel. Then use the checklist below.

1. **Review the design.** Agree the Authorization SLO boundary and route list, define expected failure cases, agree delivery channels, and confirm the namespace and label conventions. Keep the design in FluxPayAPI for review.
2. **Install the platform on dev.** Pin the chart and chart dependencies, render values, and check the generated Prometheus selectors, Kubernetes RBAC, resources, service names, and CRDs. Reconcile the stack before the config and verify both Flux Kustomizations report Ready. Confirm private access and PVC binding. Check Kubernetes allocatable headroom against existing requests. Recheck current usage in both Azure quotas before reserving headroom.
3. **Instrument and verify discovery.** Publish the updated application charts. Check the raw `/metrics` exposition, then verify one target per intended replica, automatic replacement on rollout, and correct target and series labels. Verify all eligible Azure worker nodes have an exporter target. Test a failed scrape and a missing target separately.
4. **Verify queries and SLO math.** Use `promtool check rules` on the rule groups and `promtool test rules` with synthetic cases for successful requests within and above 200 ms, all-server-error traffic, zero traffic, and counter resets. Confirm Q1–Q13 and S1–S4 return the expected units and identity. Compare the seven-day SLI with known test traffic, and wait for a complete data window before using it as a scorecard.
5. **Verify dashboards and notifications.** Commit dashboard JSON, verify a newly provisioned Grafana instance loads it, and check the difference between zero, no data, and enough samples. Validate Alertmanager configuration with `amtool check-config`, trigger one test warning and critical alert in dev, and verify grouping, recovery messages, and route selection. Add dashboard and runbook links to alert annotations before the pilot handover.
6. **Check cost and capacity after real traffic.** Compare CPU, memory, disk, ingestion, and available retention with the proposed dev budget. Review maintenance and loss-of-cluster visibility before reusing the design in a higher environment.

[Back to contents](#contents) · [FluxPayAPI README](../../README.md)
