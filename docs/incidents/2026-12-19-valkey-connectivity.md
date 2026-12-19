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

6. **Start a temporary Redis CLI pod.** This gives a client inside the cluster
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

7. **Test HAProxy from the CLI pod.** `--askpass` prompts for the password
   instead of putting it in the command line. A `PONG` shows the Redis protocol
   request succeeded through HAProxy at that moment.

   ```sh
   redis-cli -h valkey-haproxy.valkey-dev.svc.cluster.local \
     -p 6379 --askpass PING
   ```

8. **Test the direct Service from the same CLI pod.** Comparing this result
   with the HAProxy result helps isolate the path. A `PONG` here does not verify
   primary-aware writes.

   ```sh
   redis-cli -h valkey.valkey-dev.svc.cluster.local \
     -p 6379 --askpass PING
   ```

9. **Check the Authorization pod's non-secret endpoint setting.** Do not run
   `printenv` without a filter: that prints `RedisPassword` and other secrets.

   ```bash
   kubectl -n fluxpay-dev exec <auth-pod> -- printenv RedisUrl
   ```

   If confirming which Secret is wired to `RedisPassword`, inspect the pod
   specification or chart configuration for the Secret name and key; do not
   decode or print the Secret value.

10. **Exit the CLI shell.** The `--rm` option removes the temporary pod when
    the session ends.

    ```sh
    exit
    ```

## Credential handling

A Redis password was included in the troubleshooting conversation. It is
redacted here. If that value is a live credential, rotate it using the normal
secret-management process and update the dependent workloads. Avoid printing
all pod environment variables or passing passwords as command-line arguments;
use an interactive password prompt and keep captured output redacted.
