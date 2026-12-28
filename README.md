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

Flux uses `dependsOn` to wait for platform dependencies before deploying workloads. The application overlay defines separate Helm releases for Authorization, Sender, and Consumer, with dev settings and version pins. [Platform guide](https://github.com/FluxPayProject/fluxcd-repository/blob/master/docs/AKS-PLATFORM.md) · [Application deployment guide](https://github.com/FluxPayProject/fluxcd-repository/blob/master/docs/APPLICATIONS.md)

**Secrets.** SOPS encrypts selected Kubernetes Secret values with age before they are committed. The Ansible Vault supplies the private age key at bootstrap. Flux reads it from the `sops-age` Secret and decrypts manifests during reconciliation. PostgreSQL and RabbitMQ credential Secrets are supplied separately. [SOPS + age setup](https://github.com/FluxPayProject/fluxcd-repository/blob/master/SOPS_AGE.md)

## One-click deployment

Run **Infrastructure → One-click provision** on `develop` in Azure DevOps. The pipeline runs Azure Plan, Azure Apply, FluxCD Ansible, Cloudflare Plan and Cloudflare Apply in sequence. Terraform apply stages honor the checks configured for the `dev` environment.

![Azure DevOps deployment flow from Azure Terraform plan and apply through Flux bootstrap, Traefik readiness, and Cloudflare DNS](img/one-click-deployment-detailed.drawio.svg)

1. **Azure Plan and Apply** plan and apply Azure infrastructure, including AKS.
2. **FluxCD Ansible** connects to AKS, bootstraps Flux, and waits for Traefik's public IPv4.
3. **Cloudflare Plan and Apply** query AKS independently for the current Traefik IPv4 and pass it to Terraform to update Cloudflare DNS records. The pipeline fails if the address is unavailable.

Run **Infrastructure → One-click delete** on `develop` to remove the dev environment. It deletes managed Cloudflare DNS records before destroying AKS.

[Prerequisites, verification, deletion and retry instructions](docs/ONE_CLICK_DEPLOYMENT.md)

## Continuous integration

GitHub Actions uses a shared reusable workflow for Authorization, Sender, and Consumer.
Build CI runs on `develop`, `main`, and `v*` tags. Pull requests targeting
`develop` or `main` run build and test checks. Angular and Docker Compose checks
also run in GitHub Actions.

```mermaid
flowchart LR
    Change["Commit or pull request"] --> Test["Restore cached NuGet packages<br/>and run service tests"]
    Test -->|"main, develop, v* tags"| Build["Build and publish image<br/>Docker Hub"]
    Build --> Metadata["Release metadata<br/>Version and image digest"]
    Metadata --> Chart["Lint and publish OCI chart<br/>GHCR"]
    Chart -->|"develop"| Pins["Update dev GitOps pins"]
    Pins --> Apply["Flux reconciles AKS"]
```

- **Build once, use many.** CI assigns a shared release version from GitVersion and the GitHub Actions run ID. The Helm chart and Docker image use that version. GitOps records the image digest and versioned chart so operators can redeploy or roll back.
- **Cache-friendly builds.** GitHub Actions caches NuGet packages. Docker Buildx imports registry cache layers and publishes release cache layers separately for `main` and release tags.
- **Deployment rules.** Successful `develop` builds update dev GitOps pins. Pull requests run tests and Helm lint without publishing artifacts.

The Azure DevOps Configure pipeline manages the GitHub Actions repository
secrets `DOCKER_HUB_USERNAME`, `DOCKER_HUB_TOKEN`, `GHCR_USER`,
`GHCR_TOKEN`, and `GITOPS_TOKEN` through Terraform.
The Docker Hub and GHCR credentials need publication access to the existing
image and OCI chart repositories. The GitOps token needs contents write access
to `FluxPayProject/fluxcd-repository`.

[GitHub Actions workflows](.github/workflows/) · [Shared microservice workflow](.github/workflows/microservice-build-template.yml) · [Azure DevOps configuration](terraform/azure-devops/README.md)

## Security

The separate Azure DevOps **Security** pipeline runs SonarCloud, Trivy and Snyk
on commits to `main` using Microsoft-hosted agents.
[Security pipeline](.azdo/security/security.yml)

- **SonarCloud** analyzes the .NET solution and imports Sender and Consumer unit-test coverage. View code findings and the Quality Gate in the [SonarCloud dashboard](https://sonarcloud.io/dashboard?id=FluxPayProject_FluxPayAPI).
- **Trivy** scans repository dependencies, Dockerfiles, Helm charts, Kubernetes manifests, and Terraform. It skips `.deprecated`, logs findings as a warning, and publishes the full JSON as the `trivy-report` pipeline artifact. [Trivy setup and scope](terraform/azure-devops/README.md#trivy)
- **Snyk Open Source** scans NuGet dependencies in `FluxPayAPI.sln` and npm dependencies in `FluxPay.Client`, including npm dev dependencies. View findings in the run's **Snyk Report** tab. [Setup and local scans](terraform/azure-devops/README.md#snyk-open-source)

## Technical debt management

- **SonarCloud Quality Gate** requires A ratings for reliability, security, and maintainability on new code, at most 3% duplicated lines, and review of every new security hotspot. Terraform defines and assigns the gate. [Terraform setup](terraform/sonarcloud/README.md) · [Quality gate](terraform/sonarcloud/quality-gate.tf)
- **Renovate** opens dependency upgrade PRs against `develop`, including GitHub Actions updates. Related Angular and UI packages are grouped so they can be tested together. [Repository configuration](renovate.json) · [Renovate dashboard](https://developer.mend.io/github/FluxPayProject)

## Monitoring and observability

See [Grafana sign-in with Microsoft Entra ID](docs/entra-id/README.md#8-grafana-sign-in) for the Web redirects, AKS federated credential, security group and administrator assignments.

The [dev AKS metrics design](docs/monitoring/METRICS.md) covers Prometheus discovery and storage, FluxPay and Kubernetes metrics, SLOs, Grafana dashboards, and Alertmanager.

- [Logging](docs/monitoring/LOGGING.md) — Centralized logging with Alloy and Loki, structured .NET logs and Grafana searches.
- [Tracing](docs/monitoring/TRACING.md) — OpenTelemetry and Tempo for HTTP/gRPC calls, the transactional outbox and RabbitMQ.

For dev monitoring, open [Grafana](https://fluxpay-grafana.razumovsky.me), [Prometheus Targets](https://fluxpay-prometheus.razumovsky.me/targets), [Prometheus Rules](https://fluxpay-prometheus.razumovsky.me/rules), or [Alertmanager](https://fluxpay-alertmanager.razumovsky.me/#/alerts). The [FluxCD metrics guide](https://github.com/FluxPayProject/fluxcd-repository/blob/master/docs/monitoring/METRICS.md) contains dashboard links, Grafana sign-in instructions, deployment verification and troubleshooting.

## Technology stack

Versions below reflect repository configuration.

- **Application:** .NET 10, ASP.NET Core, C#, EF Core, SignalR, gRPC, OpenAPI, and Microsoft Entra ID.
- **Frontend:** Angular 22.3.x, TypeScript, Node.js 24.16.0, and npm 11.16.0.
- **Data and messaging:** PostgreSQL 18.7, RabbitMQ 4.4.1, and Valkey 9.1.4. AKS uses CloudNativePG chart 0.29.2 and RabbitMQ Cluster Operator 2.22.5.
- **Infrastructure:** Azure Kubernetes Service 1.35, Terraform 1.16.0 in the deployment pipeline, Cloudflare DNS, Traefik chart 42.4.3, and cert-manager v1.21.3.
- **Delivery:** Azure DevOps, GitHub Actions, Docker Buildx, Docker Hub, GHCR, Ansible, Flux Operator 0.64.0 (chart), FluxCD 2.10.1, Helm, Kustomize, SOPS, and age.
- **Testing and maintenance:** xUnit v3, SonarCloud, and Renovate.

For a local manual happy-path check, follow the [smoke testing guide](docs/SMOKE_TESTING.md).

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
- RabbitMQ: https://fluxpay-rabbitmq.razumovsky.me/
- PgAdmin: https://fluxpay-pgadmin.razumovsky.me/login?next=/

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
