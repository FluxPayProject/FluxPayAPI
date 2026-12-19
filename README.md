## Table of contents

1. [Project overview](#project-overview)
2. [Infrastructure architecture](#infrastructure-architecture)
3. [GitOps with FluxCD](#gitops-with-fluxcd)
4. [One-click deployment](#one-click-deployment)
5. [Continuous integration](#continuous-integration)
6. [Security](#security)
7. [Technical debt management](#technical-debt-management)
8. [Monitoring and observability](#monitoring-and-observability)
9. [Technology stack](#technology-stack)
10. [Useful links](#useful-links)
11. [Screenshots](#screenshots)

[Local development](#local-development)

<p align="center">
  <img src="./img/fluxpay-logo.svg" width="120" height="120" alt="FluxPay logo">
</p>

<h1 align="center">FluxPayAPI</h1>
<p align="center">From source commit to a running payment application on Azure Kubernetes Service.</p>

## Project overview

FluxPay is an event-sourced application for recording and tracking currency transactions. Its .NET services retain a transaction history, and the Angular client receives real-time updates through SignalR.

The application demonstrates a complete DevOps workflow. Azure DevOps runs the build and deployment pipelines, Terraform provisions Azure infrastructure and Cloudflare DNS, and Ansible bootstraps FluxCD on AKS. Flux then applies the desired platform and application state from a dedicated GitOps repository. That separation lets a team recreate the dev environment, trace a running release back to a source commit, and roll back by restoring earlier artifact pins in Git.

## Infrastructure architecture

![FluxPay infrastructure on AKS, from public ingress and identity to application services and data stores](img/infrastructure-architecture.drawio.svg)

- **Terraform and Azure DevOps** keep Azure resources, pipeline configuration, and Cloudflare DNS reproducible. Separate Terraform state for Azure and DNS lets each pipeline plan and apply its own changes. [Azure infrastructure](terraform/infrastructure/README.md) · [Azure DevOps setup](terraform/azure-devops/README.md) · [Cloudflare setup](terraform/cloudflare/README.md)
- **Ansible, FluxCD, Helm, and Kustomize** cover bootstrap, ongoing reconciliation, versioned releases, and environment-specific configuration. AKS supplies the Kubernetes runtime and public LoadBalancer for Traefik.
- **PostgreSQL and RabbitMQ** support persistent application data and asynchronous messaging. Kubernetes operators manage both services. Valkey stores Authorization's Data Protection keys, with Sentinel handling failover and HAProxy providing the write endpoint.

## GitOps with FluxCD

The [`fluxify` Ansible role](https://github.com/FluxPayProject/fluxcd-operator-install-ansible/tree/HEAD/roles/fluxify) installs Flux Operator, creates the SSH authentication and decryption Secrets in `flux-system`, and creates a `FluxInstance`. Flux watches `master` in the [GitOps repository](https://github.com/FluxPayProject/fluxcd-repository) and starts reconciliation at `clusters/aks`.

```text
fluxcd-repository/
├── clusters/aks/         # Flux entry point, namespaces, and component Kustomizations
├── overlays/aks/         # AKS values and patches, plus pinned FluxPay Helm releases
├── base/                 # Shared platform resources and chart definitions
└── .sops.yaml            # Encryption rules and the public age recipient
```

Flux uses `dependsOn` to wait for platform dependencies before deploying workloads. The application overlay defines separate Helm releases for Authorization, Sender, and Consumer, with dev settings and version pins. [Platform guide](https://github.com/FluxPayProject/fluxcd-repository/blob/master/docs/aks-platform.md) · [Application deployment guide](https://github.com/FluxPayProject/fluxcd-repository/blob/master/docs/applications.md)

**Secrets.** SOPS encrypts selected Kubernetes Secret values with age before they are committed. The Ansible Vault supplies the private age key at bootstrap. Flux reads it from the `sops-age` Secret and decrypts manifests during reconciliation. PostgreSQL and RabbitMQ credential Secrets are supplied separately. [SOPS + age setup](https://github.com/FluxPayProject/fluxcd-repository/blob/master/SOPS-AGE.md)

## One-click deployment

Run **Infrastructure → Terraform Create** on `develop` in Azure DevOps. Once the pipeline prerequisites are in place, completion triggers run the two downstream pipelines automatically. Terraform apply stages honor the checks configured for the `dev` environment.

![Azure DevOps deployment flow from Azure Terraform plan and apply through Flux bootstrap, Traefik readiness, and Cloudflare DNS](img/one-click-deployment-detailed.drawio.svg)

1. **Terraform Create** plans and applies Azure infrastructure, including AKS.
2. **FluxCD Ansible** connects to AKS, bootstraps Flux, and waits for Traefik's public IPv4.
3. **Cloudflare DNS** queries AKS independently for the current Traefik IPv4 and passes it to Terraform to update Cloudflare DNS records. The pipeline fails if the address is unavailable.

[Prerequisites, verification, and retry instructions](terraform/one-click-deployment.md)

## Continuous integration

Azure Pipelines uses a shared template for Authorization, Sender, and Consumer builds. Build CI runs on `develop`, `main`, and `v*` tags. The separate PR pipelines validate changes targeting `develop` or `main`. GitHub Actions also runs service, Angular, and Docker Compose checks.

```mermaid
flowchart LR
    Change["Commit or pull request"] --> Test["Restore cached NuGet packages<br/>and run service tests"]
    Test --> Build["Build and publish image<br/>Docker Hub"]
    Build --> Metadata["Release metadata<br/>Version and image digest"]
    Metadata --> Chart["Lint and publish OCI chart<br/>GHCR"]
    Chart -->|"develop"| Pins["Update dev GitOps pins"]
    Chart -->|"Eligible PR"| Preview["Update GitOps preview branch"]
    Pins --> Apply["Flux reconciles AKS"]
```

- **Build once, use many.** CI assigns a version from GitVersion and the Azure run ID, such as `1.0.1-104-run.1666`. The Helm stage reuses the release version. The GitOps update records the published artifacts so Flux can deploy them and operators can redeploy them during rollback without rebuilding.
- **Cache-friendly builds.** Azure Pipelines caches NuGet packages. Docker Buildx imports registry cache layers across hosted agents. Build CI and PR validation export to separate cache tags, `buildcache-v2-release` and `buildcache-v2-pr`, and can import the shared `buildcache-v2` cache.
- **Deployment rules.** Successful `develop` builds update dev GitOps pins. Eligible same-repository PRs publish versioned artifacts and update preview pins. Fork PRs skip publishing.

[Build pipelines](.azdo/build/) · [PR validation](.azdo/pr-validation/) · [Shared pipeline templates](.azdo/templates/) · [GitHub Actions workflows](.github/workflows/)

## Security

The Build Auth **Security** stage is off by default. Select **Run security scans**
(`runSecurity`) when manually queuing Build Auth to run the three independent jobs.
[Pipeline template](.azdo/templates/security-stage.yml)

- **SonarCloud** analyzes the .NET solution and imports Sender and Consumer unit-test coverage. View code findings and the Quality Gate in the [SonarCloud dashboard](https://sonarcloud.io/dashboard?id=FluxPayProject_FluxPayAPI).
- **Trivy** scans repository dependencies, Dockerfiles, Helm charts, Kubernetes manifests, and Terraform. It skips `.deprecated`, logs findings as a warning, and publishes the full JSON as the `trivy-report` pipeline artifact. [Trivy setup and scope](terraform/azure-devops/README.md#trivy)
- **Snyk Open Source** scans NuGet dependencies in `FluxPayAPI.sln` and npm dependencies in `FluxPay.Client`, including npm dev dependencies. View findings in the run's **Snyk Report** tab. [Setup and local scans](terraform/azure-devops/README.md#snyk-open-source)

## Technical debt management

- **SonarCloud Quality Gate** requires A ratings for reliability, security, and maintainability on new code, at most 3% duplicated lines, and review of every new security hotspot. Terraform defines and assigns the gate. [Terraform setup](terraform/sonarcloud/README.md) · [Quality gate](terraform/sonarcloud/quality-gate.tf)
- **Renovate** opens dependency upgrade PRs against `develop`, including GitHub Actions updates. Related Angular and UI packages are grouped so they can be tested together. [Repository configuration](renovate.json) · [Renovate dashboard](https://developer.mend.io/github/FluxPayProject)

## Monitoring and observability

The [dev AKS metrics design](docs/monitoring/README.md) covers Prometheus discovery and storage, FluxPay and Kubernetes metrics, SLOs, Grafana dashboards, and Alertmanager.

For dev monitoring, open [Grafana](https://fluxpay-grafana.razumovsky.me), [Prometheus Targets](https://fluxpay-prometheus.razumovsky.me/targets), [Prometheus Rules](https://fluxpay-prometheus.razumovsky.me/rules), or [Alertmanager](https://fluxpay-alertmanager.razumovsky.me/#/alerts). The [FluxCD monitoring guide](https://github.com/FluxPayProject/fluxcd-repository/blob/master/docs/monitoring.md) contains dashboard links, Grafana sign-in instructions, deployment verification and troubleshooting.

## Technology stack

Versions below reflect repository configuration.

- **Application:** .NET 10, ASP.NET Core, C#, EF Core, SignalR, gRPC, OpenAPI, and Microsoft Entra ID.
- **Frontend:** Angular 22.3.x, TypeScript, Node.js 24.16.0, and npm 11.16.0.
- **Data and messaging:** PostgreSQL 18.7, RabbitMQ 4.4.1, and Valkey 9.1.4. AKS uses CloudNativePG chart 0.29.2 and RabbitMQ Cluster Operator 2.22.5.
- **Infrastructure:** Azure Kubernetes Service 1.35, Terraform 1.16.0 in the deployment pipeline, Cloudflare DNS, Traefik chart 42.4.3, and cert-manager v1.21.3.
- **Delivery:** Azure DevOps, GitHub Actions, Docker Buildx, Docker Hub, GHCR, Ansible, Flux Operator 0.64.0 (chart), FluxCD 2.10.1, Helm, Kustomize, SOPS, and age.
- **Testing and maintenance:** xUnit v3, SonarCloud, and Renovate.

## Useful links

- Application: https://fluxpay.razumovsky.me/app/transactions
- Swagger: https://fluxpay.razumovsky.me/swagger/index.html
- Azure DevOps project: https://dev.azure.com/FluxPayProject/FluxPayAPI
- GitOps repository: https://github.com/FluxPayProject/fluxcd-repository

### Docker images / packages

- Authorization container image: https://hub.docker.com/r/petrokolosov/auth-service
- Sender container image: https://hub.docker.com/r/petrokolosov/sender-service
- Consumer container image: https://hub.docker.com/r/petrokolosov/consumer-service
- HELM charts: https://github.com/orgs/FluxPayProject/packages

### Code quality
- SonarCloud dashboard: https://sonarcloud.io/dashboard?id=FluxPayProject_FluxPayAPI
- Renovate dashboard: https://developer.mend.io/github/FluxPayProject
- Snyk dashboard: https://app.snyk.io/

### Observability

- Grafana: https://fluxpay-grafana.razumovsky.me/login
- Prometheus: https://fluxpay-prometheus.razumovsky.me/query
- AlertManager: https://fluxpay-alertmanager.razumovsky.me/#/alerts

### Video Demo

- Video walkthrough: https://www.youtube.com/watch?v=9Deyui0g1RY

## Screenshots

Desktop views of the FluxPay application.

### Transactions

![FluxPay desktop — Transactions](./img/transactions.png)

---

### Credit Cards

![FluxPay desktop — Credit Cards](./img/cards.png)

---

### Deposit

![FluxPay desktop — Deposit](./img/deposit.png)

---

### Contacts

![FluxPay desktop — Contacts](./img/contacts.png)

---

### Support

![FluxPay desktop — Support](./img/support.png)

---

### Tickets

![FluxPay desktop — Tickets](./img/tickets.png)

---

### Users

![FluxPay desktop — Users](./img/users.png)

## Local development

### Prerequisites

- **.NET SDK 10:** https://dotnet.microsoft.com/en-us/download
- **NVM for windows:** https://github.com/coreybutler/nvm-windows
- **Angular CLI:** `22.3.x` (installed with the client dependencies)
- **Node.js:** `24.16.0`
- **npm:** `11.16.0`
- **Docker:** https://docs.docker.com/get-docker/
- **IDE**: Visual Studio or JetBrains Rider

### Microsoft Entra ID

[Set up the FluxPay Entra app registration](docs/entra-id/README.md) before running
with a new tenant or changing the public authorization URL. The guide includes
redirect URIs, Microsoft Graph permissions and consent, scopes, roles, and
client secret wiring for local and AKS deployments.

### Run in debug mode

#### Build the Angular client

- Install Node.js `24.16.0` with your version manager.
- Install npm `11.16.0` with `npm install --global npm@11.16.0`.
- From `src/authorization/FluxPay.Client`, run `npm ci`.
- Run `npm run build` to build the client or `npm start` to start the development server.

#### Start the dependencies

- `docker run --name "event-auth-pgsql-db" -e POSTGRES_USER=postgres -e POSTGRES_PASSWORD=postgres -p 5432:5432 -d postgres:18.7-alpine`
- `docker run --name=rabbit1 -p 5672:5672 -p 15672:15672 -e RABBITMQ_DEFAULT_USER=guest -e RABBITMQ_DEFAULT_PASS=guest -d rabbitmq:4.4.1-management`

#### Start the .NET services in order

1. `Authorization service`
2. `Sender service`
3. `Consumer service`

### Run with Docker Compose

Compose uses PostgreSQL `18.7` and RabbitMQ `4.4.1`.

#### Windows

- `setx FLUXPAY_AD_CLIENT_SECRET <YOUR_AD_SECRET>`
- `docker-compose up`

#### Linux

- `export FLUXPAY_AD_CLIENT_SECRET=<YOUR_AD_SECRET>`
- `docker compose up`

### Build and publish images manually

Requires Docker with Buildx and a Docker Hub token with write access to
`petrokolosov`. Set `DOCKERHUB_TOKEN` in your environment and run from the
repository root, using a unique version tag:

```bash
printf '%s' "$DOCKERHUB_TOKEN" | docker login docker.io --username petrokolosov --password-stdin
bash scripts/dockerhub/build-auth.sh 1.0.0-example
bash scripts/dockerhub/build-sender.sh 1.0.0-example
bash scripts/dockerhub/build-consumer.sh 1.0.0-example
docker logout docker.io
```

The scripts publish `auth-service`, `sender-service` and `consumer-service`
under `docker.io/petrokolosov` using the shared `scripts/docker-build.sh`. Each publishes
its version tag and `latest`, and exports intermediate build layers to the
`buildcache-v2` registry cache. Run application tests before publishing locally.
The original `scripts/build-*.sh` scripts publish to ACR.
