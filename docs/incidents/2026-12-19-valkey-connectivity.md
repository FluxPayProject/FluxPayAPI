# Valkey connectivity incident

## Summary

Authorization requests failed while ASP.NET Data Protection tried to read its
key ring from Redis. The inner exception was a StackExchange.Redis connection
timeout followed by `SocketClosed (ReadEndOfStream)` for
`valkey-haproxy.valkey-dev.svc.cluster.local:6379`.

The Authorization pod was configured to use the HAProxy Service. During
troubleshooting, a Redis CLI pod in `valkey-dev` received `I/O error` and
`Server closed the connection` through that HAProxy address. With the same
password, the CLI received `PONG` through the direct `valkey` Service. This
isolated the observed connectivity failure to the HAProxy path (HAProxy itself
or its routing to Valkey), rather than DNS or basic direct connectivity to
Valkey. The password is intentionally omitted from this record.

## Service difference

- `valkey-haproxy.valkey-dev.svc.cluster.local:6379` is the HAProxy frontend.
  HAProxy uses Sentinel's elected primary so clients reach the writable Valkey
  node through failover. This is the intended application endpoint in the
  platform configuration.
- `valkey.valkey-dev.svc.cluster.local:6379` is the direct Kubernetes Service.
  It forwards connections to the Valkey pod endpoints registered in Kubernetes.
  At investigation time, `kubectl get endpoints` showed two Valkey endpoints.
  Kubernetes Service routing does not itself select the Sentinel primary, so a
  successful `PING` through this Service only proves basic reachability. It does
  not prove that writes (such as Data Protection key updates) will always reach
  the primary.

The direct Service was useful as a diagnostic comparison. Do not treat its
successful `PING` as proof that it is a safe permanent application endpoint;
repair or validate the HAProxy/Sentinel path for primary-aware routing.

## Evidence collected

- DNS lookup from Authorization resolved
  `valkey-haproxy.valkey-dev.svc.cluster.local` to `10.0.55.127`.
- Valkey, HAProxy, and Sentinel pods were Running/Ready with no restarts in the
  supplied output.
- Kubernetes listed two endpoints for `valkey` and three for `valkey-haproxy`.
- Redis CLI through HAProxy returned I/O errors and `Server closed the
  connection`.
- Redis CLI through the direct `valkey` Service returned `PONG`.
- HAProxy logs repeatedly showed `valkey_write valkey_master/<NOSRV>` with
  termination state `SC`. `<NOSRV>` means the log has no selected server;
  `SC` indicates the session ended during server connection establishment.
  Together these point to HAProxy having no usable server for this backend at
  those timestamps, rather than a .NET-specific Redis client failure.
- Sentinel logs later showed an election and failover attempt for master
  `fluxpay` at `valkey-1.valkey-headless.valkey-dev.svc.cluster.local`, followed
  by `-failover-abort-no-good-slave`. The election itself is expected during
  failover; the abort means Sentinel found no replica eligible to promote at
  that time. The later `Sentinel new configuration saved on disk` line alone
  does not confirm a successful failover. Look for `+switch-master` or
  `+failover-end` and verify Sentinel's current master view.
- A later authenticated `SENTINEL REPLICAS fluxpay` query returned an empty
  array. `INFO replication` on both Valkey nodes reported `role:slave`, with
  `valkey-0` following `valkey-1` and `valkey-1` following `valkey-0`; both
  reported `master_link_status:down`. Neither node reported itself as primary.
  This crossed, disconnected replication topology explains why Sentinel had
  no promotable replica and HAProxy had no usable primary. The output does not
  establish which node, if either, has the latest durable application data.
- A direct query to Sentinel 0 with `SENTINEL MASTER fluxpay` reported
  `valkey-1` with flags `s_down,o_down,master`, `role-reported: slave`, and
  `num-slaves: 0`. This confirms that Sentinel considers the configured master
  objectively down and sees no replicas. Running `SENTINEL MASTER` or `MASTER`
  against a Valkey data node on port 6379 correctly returns `ERR unknown
  command`; Sentinel administrative commands must be sent to a Sentinel on
  port 26379, while data-node role details come from `INFO replication`.
- The Authorization pod environment was inspected. Do not include or publish
  `RedisPassword` values in incident notes or terminal output.

## Troubleshooting procedure

Run the commands one at a time. Use the actual pod names from the current
cluster; pod names can change after a rollout.

1. **Check pod readiness, Services, and registered endpoints.** This confirms
   Kubernetes sees the Valkey, HAProxy, and Sentinel workloads and shows which
   pod IPs each Service routes to.

   ```bash
   kubectl -n valkey-dev get pods,svc,endpoints
   ```

2. **Check recent namespace events.** Look for scheduling, probe, mount, or
   restart-related issues around the incident time.

   ```bash
   kubectl -n valkey-dev get events --sort-by=.lastTimestamp
   ```

3. **Inspect each HAProxy pod's recent logs.** Look for backend health-check
   failures, connection refusals, or Sentinel discovery errors.

   ```bash
   kubectl -n valkey-dev logs <haproxy-pod> --since=30m
   ```

4. **Inspect each Valkey pod's recent logs.** Look for restarts, rejected
   connections, authentication errors, or replication/failover events.

   ```bash
   kubectl -n valkey-dev logs <valkey-pod> --since=30m
   ```

5. **Inspect Sentinel logs.** Look for primary elections, quorum problems, or
   repeated master discovery around the time of the error.

   ```bash
   kubectl -n valkey-dev logs <sentinel-pod> --since=30m
   ```

6. **Inspect HAProxy's deployed configuration reference.** This shows which
   ConfigMap and arguments the Deployment supplies to HAProxy. Review the
   referenced configuration for the `valkey_master` backend, Sentinel master
   name, health checks, and server discovery. Redact any credentials before
   sharing output.

   ```bash
   kubectl -n valkey-dev get deployment valkey-haproxy -o yaml
   ```

7. **Start a temporary Redis CLI pod.** This gives a client inside the cluster
   without installing tools in the application container. The interactive
   session may be recorded; do not type a password into a command or paste
   credential-bearing output into tickets or chat.

   ```bash
   kubectl run redis-cli --rm -it \
     -n valkey-dev \
     --image=redis:7-alpine \
     --restart=Never \
     --command -- sh
   ```

8. **Query Sentinel's current master view** from the CLI pod. If Sentinel
   requires authentication, use its Sentinel-specific username and
   credential with a prompt; do not put them in the command line. For this
   deployment, the Sentinel username is `sentinel` and its password is the
   `sentinel-password` key, distinct from Valkey's `password` key. Substitute
   the master name found in the HAProxy configuration.

   ```sh
   redis-cli -h valkey-sentinel.valkey-dev.svc.cluster.local \
     -p 26379 --user sentinel --askpass \
     SENTINEL get-master-addr-by-name <master-name>
   ```

   A returned address and port show Sentinel currently knows a primary. An
   empty response or error needs investigation in Sentinel logs and its quorum
   and authentication configuration.

   ```sh
   redis-cli -h valkey-sentinel.valkey-dev.svc.cluster.local \
     -p 26379 --user sentinel --askpass SENTINEL REPLICAS fluxpay
   ```

   Check whether the replica has `flags` indicating it is healthy, a
   `master-link-status` of `ok`, and a nonzero `slave-priority`. Sentinel will
   not promote a replica it considers unavailable or ineligible.

9. **Check each Valkey node's replication role and link.** Connect directly to
   each pod's stable headless-Service address. `role:master` identifies the
   primary; `role:slave` (or `role:replica`) should show a working link to it.

   ```sh
   redis-cli -h valkey-0.valkey-headless.valkey-dev.svc.cluster.local \
     -p 6379 --askpass INFO replication
   ```

   ```sh
   redis-cli -h valkey-1.valkey-headless.valkey-dev.svc.cluster.local \
     -p 6379 --askpass INFO replication
   ```

10. **Inspect each Sentinel's view separately.** The Sentinel Service load
    balances across pods, so querying the Service repeatedly may hit different
    Sentinels. This checks Sentinel 0 directly; repeat for Sentinel 1 and 2.

    ```sh
    redis-cli -h valkey-sentinel-0.valkey-sentinel-hl.valkey-dev.svc.cluster.local \
      -p 26379 --user sentinel --askpass SENTINEL MASTER fluxpay
    ```

    Compare `ip`, `port`, `flags`, `num-slaves`, and `num-other-sentinels` from
    each result. Also compare Sentinel logs and the `SENTINEL MASTER fluxpay`
    output across all three pods for a consistent view.

11. **Test HAProxy from the CLI pod.** `--askpass` prompts for the password
   instead of putting it in the command line. A `PONG` shows the Redis protocol
   request succeeded through HAProxy at that moment.

   ```sh
   redis-cli -h valkey-haproxy.valkey-dev.svc.cluster.local \
     -p 6379 --askpass PING
   ```

12. **Test the direct Service from the same CLI pod.** Comparing this result
   with the HAProxy result helps isolate the path. A `PONG` here does not verify
   primary-aware writes.

   ```sh
   redis-cli -h valkey.valkey-dev.svc.cluster.local \
     -p 6379 --askpass PING
   ```

13. **Check the Authorization pod's non-secret endpoint setting.** Do not run
   `printenv` without a filter: that prints `RedisPassword` and other secrets.

   ```bash
   kubectl -n fluxpay-dev exec <auth-pod> -- printenv RedisUrl
   ```

   If confirming which Secret is wired to `RedisPassword`, inspect the pod
   specification or chart configuration for the Secret name and key; do not
   decode or print the Secret value.

14. **Exit the CLI shell.** The `--rm` option removes the temporary pod when
    the session ends.

    ```sh
    exit
    ```

## Recovery decision before intervention

Current evidence shows no writable primary: both Valkey nodes report themselves
as replicas, each with a down link to the other, while Sentinel marks the
configured `valkey-1` primary `s_down,o_down` and reports zero replicas. Do not
run `REPLICAOF NO ONE`, `SENTINEL FAILOVER`, or `SENTINEL RESET` until the
authoritative persisted dataset has been identified. A manual promotion can
create divergent histories or discard newer writes.

Before a controlled recovery, collect read-only `INFO keyspace` and
`INFO persistence` from both nodes, inspect both Valkey pods' logs and PVCs, and
compare all three Sentinels' `SENTINEL MASTER fluxpay` results. Then select the
node with the authoritative data, promote only that node, configure the other
node to replicate from it, and verify Sentinel and HAProxy see the same primary.

## Recovery performed (2026-12-20)

The topology was recovered after the above checks were repeated against the live
cluster. Before promotion, both nodes still reported `role:slave` and
`master_link_status:down`, with crossed replication targets. All three
Sentinels agreed that `valkey-1` was the configured master, but reported it as
`s_down,o_down`, `role-reported: slave`, and `num-slaves: 0`.

The data comparison found one key in DB 0 on each node. It was the
`DataProtection-Keys` list; each list contained one entry. The entry bytes were
identical on both nodes, verified by matching byte count and SHA-256 digest.
Its nonsecret key ID and creation, activation, and expiration timestamps also
matched. The key contents and digest are intentionally not recorded. Both PVCs
were still bound to their original Valkey StatefulSet claims. This showed the
two nodes had the same observed dataset at recovery time; Sentinel's
consistently configured `valkey-1` address provided the tie-breaker for which
node to promote.

Only `valkey-1` was promoted, using an authenticated `redis-cli` session with
the password supplied through stdin rather than a command-line argument:

```sh
redis-cli -h valkey-1.valkey-headless.valkey-dev.svc.cluster.local \
  REPLICAOF NO ONE
```

The command returned `OK`. `valkey-0` was left following its configured
`valkey-1` address; it reconnected without a manual reconfiguration. Follow-up
`INFO replication` showed `valkey-1` as `role:master` with one connected replica
and `valkey-0` as `role:slave` with `master_link_status:up`. A direct
`SENTINEL GET-MASTER-ADDR-BY-NAME fluxpay` query to each of the three Sentinel
pods returned
`valkey-1.valkey-headless.valkey-dev.svc.cluster.local:6379`.

HAProxy then returned `PONG`. A temporary unique key was set, read back, and
deleted through `valkey-haproxy`; the write succeeded. No application data was
changed by this probe.

The Git-managed Authorization endpoint had meanwhile been set to the direct
`valkey` Service as a troubleshooting workaround. Because that Service
balances across both pods and does not select the writable primary, it was
changed back to `valkey-haproxy.valkey-dev.svc.cluster.local:6379` in
`overlays/aks/fluxpay/values-authorization.yaml`. Commit `4cc3870` was pushed to
`master`, and Flux applied revision `4cc38704746c966ca914f450d52e5241b8b0d27d`.
The Authorization HelmRelease became Ready, its pod rolled out Ready, and the
deployed `RedisUrl` was verified as the HAProxy Service address.

No Sentinel reset or manual reconfiguration of `valkey-0` was needed. Recovery
relied on promoting the Sentinel-configured node after confirming the current
data on both nodes matched, then verifying replication, Sentinel agreement,
HAProxy writes, and the reconciled application endpoint.

### Commands used during recovery

These commands show the recovery sequence. They assume the temporary `redis-cli`
pod is running in `valkey-dev`; use its current name if it differs. The Secret
is piped into `kubectl exec -i` and read inside the pod, so the password is not
part of the command arguments or terminal output. Run each comparison against
both node hostnames.

Check the Data Protection key-ring entry type and list length:

```sh
kubectl -n valkey-dev get secret valkey-auth \
  -o jsonpath='{.data.password}' | base64 -d |
  kubectl exec -i -n valkey-dev redis-cli -- sh -c '
    IFS= read -r pw
    export REDISCLI_AUTH="$pw"
    redis-cli --no-auth-warning -h valkey-0.valkey-headless.valkey-dev.svc.cluster.local \
      TYPE DataProtection-Keys
    redis-cli --no-auth-warning -h valkey-0.valkey-headless.valkey-dev.svc.cluster.local \
      LLEN DataProtection-Keys
  '
```

Compare the list contents without printing them. Repeat with `valkey-1` and
confirm the SHA-256 digests match:

```sh
kubectl -n valkey-dev get secret valkey-auth \
  -o jsonpath='{.data.password}' | base64 -d |
  kubectl exec -i -n valkey-dev redis-cli -- sh -c '
    IFS= read -r pw
    export REDISCLI_AUTH="$pw"
    redis-cli --no-auth-warning --raw \
      -h valkey-0.valkey-headless.valkey-dev.svc.cluster.local \
      LRANGE DataProtection-Keys 0 -1
  ' | sha256sum
```

Promote only the node selected after comparing the persisted data and Sentinel
views. For this recovery, that node was `valkey-1`:

```sh
kubectl -n valkey-dev get secret valkey-auth \
  -o jsonpath='{.data.password}' | base64 -d |
  kubectl exec -i -n valkey-dev redis-cli -- sh -c '
    IFS= read -r pw
    REDISCLI_AUTH="$pw" redis-cli --no-auth-warning \
      -h valkey-1.valkey-headless.valkey-dev.svc.cluster.local \
      REPLICAOF NO ONE
  '
```

Verify each data node's role and replication link:

```sh
kubectl -n valkey-dev get secret valkey-auth \
  -o jsonpath='{.data.password}' | base64 -d |
  kubectl exec -i -n valkey-dev redis-cli -- sh -c '
    IFS= read -r pw
    export REDISCLI_AUTH="$pw"
    redis-cli --no-auth-warning \
      -h valkey-1.valkey-headless.valkey-dev.svc.cluster.local INFO replication
    redis-cli --no-auth-warning \
      -h valkey-0.valkey-headless.valkey-dev.svc.cluster.local INFO replication
  '
```

Query each Sentinel directly. Repeat this command for Sentinel pods 0, 1, and
2, changing the hostname in both places as shown by the pod index:

```sh
kubectl -n valkey-dev get secret valkey-auth \
  -o jsonpath='{.data.sentinel-password}' | base64 -d |
  kubectl exec -i -n valkey-dev redis-cli -- sh -c '
    IFS= read -r pw
    REDISCLI_AUTH="$pw" redis-cli --no-auth-warning --user sentinel \
      -h valkey-sentinel-0.valkey-sentinel-hl.valkey-dev.svc.cluster.local \
      -p 26379 --raw SENTINEL GET-MASTER-ADDR-BY-NAME fluxpay
  '
```

Check HAProxy connectivity, then perform a temporary set/get/delete probe.
Choose a unique key and first confirm it does not already exist:

```sh
kubectl -n valkey-dev get secret valkey-auth \
  -o jsonpath='{.data.password}' | base64 -d |
  kubectl exec -i -n valkey-dev redis-cli -- sh -c '
    IFS= read -r pw
    export REDISCLI_AUTH="$pw"
    host=valkey-haproxy.valkey-dev.svc.cluster.local
    key=__valkey_topology_recovery_probe_20261220
    redis-cli --no-auth-warning -h "$host" PING
    test "$(redis-cli --no-auth-warning -h "$host" EXISTS "$key")" = 0 || exit 12
    redis-cli --no-auth-warning -h "$host" SET "$key" recovery-ok EX 120
    redis-cli --no-auth-warning -h "$host" GET "$key"
    redis-cli --no-auth-warning -h "$host" DEL "$key"
  '
```

The GitOps endpoint change was reconciled with:

```sh
flux reconcile kustomization fluxpay -n flux-system --with-source
flux get kustomization fluxpay -n flux-system
flux get helmrelease authorization -n fluxpay-dev
kubectl -n fluxpay-dev get deployment fluxpay-auth \
  -o jsonpath='{range .spec.template.spec.containers[*].env[?(@.name=="RedisUrl")]}{.name}={.value}{"\n"}{end}'
```

Expected results are a Ready Flux Kustomization and Authorization HelmRelease,
and `RedisUrl=valkey-haproxy.valkey-dev.svc.cluster.local:6379`.

## Credential handling

Valkey and Sentinel passwords were included in the troubleshooting
conversation. They are redacted here. Rotate both if they are live credentials,
using the normal secret-management process, and update the dependent workloads.
Avoid printing all pod environment variables or passing passwords as
command-line arguments; use an interactive password prompt and keep captured
output redacted.
