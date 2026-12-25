# Azure DevOps Terraform

Creates variable groups, YAML pipelines, service connections and the `dev`
environment in the existing FluxPay Azure DevOps project, and manages
GitHub Actions release secrets in the FluxPayAPI repository.

## Azure DevOps configuration pipeline

The **Azure DevOps Configure** pipeline applies this Terraform root to the existing
Azure DevOps state. It reads the original credentials from one manually managed
variable group and passes them to Terraform through `TF_VAR_*` environment variables.
Terraform creates or updates the existing variable groups and service connections,
which remain the inputs to the other pipelines. It also creates or updates the
GitHub Actions release secrets from the same manual variable group.

### Manual bootstrap

1. In Azure DevOps, open **Pipelines → Library → Variable group** and create
   `FluxPay-secrets-manual-only` manually and populate the variables listed below.
2. Use the local Terraform instructions below to create the **Azure DevOps Configure**
   pipeline from `.azdo/infrastructure/azure-devops-configure.yml` on `develop`.
3. In the manual group's **Pipeline permissions**, authorize **Azure DevOps Configure**.
   Other pipelines retain their existing Terraform-managed variable groups.

| Manual variable | Terraform input or provider credential |
| --- | --- |
| `lib-manual-azure-devops-pat` | `AZDO_PERSONAL_ACCESS_TOKEN` |
| `lib-manual-backend-sas-token` | `ARM_SAS_TOKEN` and `TF_VAR_backend_sas_token` |
| `lib-manual-github-pat` | `TF_VAR_github_pat` |
| `lib-manual-azure-client-secret` | `TF_VAR_azure_client_secret` |
| `lib-manual-cloudflare-api-key` | `TF_VAR_cloudflare_api_key` |
| `lib-manual-docker-hub-token` | `TF_VAR_docker_hub_token` |
| `lib-manual-azure-acr-password` | `TF_VAR_azure_acr_password` |
| `lib-manual-fluxcd-ansible-github-pat` | `TF_VAR_fluxcd_ansible_github_pat` |
| `lib-manual-ansible-vault-password` | `TF_VAR_ansible_vault_password` |
| `lib-manual-fluxpay-ghcr-user` | `TF_VAR_fluxpay_ghcr_user` |
| `lib-manual-fluxpay-ghcr-token` | `TF_VAR_fluxpay_ghcr_token` |
| `lib-manual-fluxpay-gitops-token` | `TF_VAR_fluxpay_gitops_token` |
| `lib-manual-sonarcloud-token` | `TF_VAR_sonarcloud_token` |
| `lib-manual-snyk-token` | `TF_VAR_snyk_token` |

### Run the pipeline

Run **Infrastructure → Azure DevOps Configure** manually on `develop`.
The **Azure DevOps Plan** stage always validates and plans changes. Select
**Apply Terraform changes** to enable the **Azure DevOps Apply** stage, which
runs after a successful Plan. Apply refreshes the plan against the current
state on its own agent and applies that saved plan locally. Both stages use
`fluxpay.azdo.libraries.tfstate`. It fails before planning if a required value
is missing.

Terraform manages the GitHub Actions repository secrets for the microservice
builds using the existing manual credentials:

| GitHub Actions secret | Terraform input |
| --- | --- |
| `DOCKER_HUB_USERNAME` | `docker_hub_username` |
| `DOCKER_HUB_TOKEN` | `docker_hub_token` |
| `GHCR_USER` | `fluxpay_ghcr_user` |
| `GHCR_TOKEN` | `fluxpay_ghcr_token` |
| `GITOPS_TOKEN` | `fluxpay_gitops_token` |

The GitHub PAT must have repository Secrets read and write permission.
The protected Azure DevOps Terraform state and saved plans contain sensitive
credential values, so access must remain restricted.

When rotating a credential, update its manual source value and run the pipeline
with Apply enabled. For example, changing `lib-manual-azure-client-secret`
updates both `Azure_Connection` and `Terraform_Azure_Credentials`. The manual
source group remains outside Terraform management.

## Run locally

Requires Terraform 1.16+, an Azure DevOps PAT with access to manage these
resources, backend storage access and the service credentials below.

From the repository root:

```bash
cd terraform/azure-devops
```

Create the ignored `backend.hcl` locally:

```hcl
storage_account_name = "tfstatestorage011"
container_name       = "tfstatecontainer01"
key                  = "fluxpay.azdo.libraries.tfstate"
sas_token            = "<backend SAS token>"
```

The backend key points to the existing state blob and must match its name.

Supply secrets through protected environment variables:

```bash
export AZDO_ORG_SERVICE_URL="https://dev.azure.com/FluxPayProject"
export AZDO_PERSONAL_ACCESS_TOKEN="<Azure DevOps PAT>"
export TF_VAR_github_pat="<fine-grained GitHub PAT>"
export TF_VAR_backend_sas_token="<backend SAS token>"
export TF_VAR_azure_client_secret="<Azure service-principal secret>"
export TF_VAR_cloudflare_api_key="<Cloudflare API key>"
export TF_VAR_docker_hub_token="<Docker Hub token>"
export TF_VAR_azure_acr_password="<ACR password>"
export TF_VAR_fluxcd_ansible_github_pat="<read-only GitHub PAT for the Ansible repository>"
export TF_VAR_ansible_vault_password="<Ansible Vault password>"
export TF_VAR_snyk_token="<Snyk API token>"
export TF_VAR_manage_sonarcloud=true
export TF_VAR_sonarcloud_token="<SonarCloud token>"
export TF_VAR_fluxpay_ghcr_user="<GHCR username>"
export TF_VAR_fluxpay_ghcr_token="<GHCR publication token>"
export TF_VAR_fluxpay_gitops_token="<GitOps repository write token>"
```

Defaults and optional overrides are in `variables.tf`. `azure_client_id` and
`azure_client_secret` must belong to the same service principal; both the Azure
connection and Azure credential variable group use this pair.

```bash
terraform init -reconfigure -backend-config=backend.hcl
terraform fmt -check
terraform validate
terraform plan -out=azure-devops.tfplan
```

Review the plan for unintended changes or deletions, then apply:

```bash
terraform apply azure-devops.tfplan
terraform plan
```

The second plan should report `No changes`. Secrets, backend configuration,
state backups and saved plans must stay out of Git and have restricted access.

## Fine-grained GitHub PAT permissions

In GitHub, open `Settings > Developer settings > Personal access tokens >
Fine-grained tokens > Generate new token` and select:

- Resource owner: `FluxPayProject`.
- Repository access: `Only select repositories` → `FluxPayProject/FluxPayAPI`.
- An explicit expiration; obtain organization approval if required.

Under **Repository permissions**, enable only:

- **Contents — Read-only:** checkout code and read existing pipeline YAML.
- **Pull requests — Read-only:** read PR metadata and changed files.
- **Commit statuses — Read and write:** publish build results on commits.
- **Webhooks — Read and write:** configure CI and PR triggers.
- **Secrets — Read and write:** manage GitHub Actions repository secrets.
- **Metadata — Read-only:** included automatically by GitHub.

Leave other permissions unselected, including Actions, Workflows, Checks,
Administration, Packages and organization/account permissions. The token owner's
repository access must also allow webhook management; token permissions cannot
elevate it. Fine-grained tokens have restrictions for outside collaborators.

`AZDO_PERSONAL_ACCESS_TOKEN` creates Azure DevOps resources;
`TF_VAR_github_pat` authenticates their GitHub connection and manages GitHub Actions secrets. PAT reporting uses
commit statuses, not GitHub App Checks.

References: [Microsoft: GitHub authentication](https://learn.microsoft.com/en-us/azure/devops/pipelines/security/secure-access-to-repos?view=azure-devops#authentication-to-github-repositories),
[GitHub: fine-grained tokens](https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/managing-your-personal-access-tokens).

## SonarCloud

Manage the SonarQube Cloud project and its
[quality gate](../sonarcloud/README.md) in the dedicated Terraform root.

Apply the SonarQube Cloud Terraform configuration to disable Automatic Analysis
before running the standalone Security pipeline, which runs on commits to
`main`.

For the Security service connection, set `TF_VAR_manage_sonarcloud=true`
and supply `TF_VAR_sonarcloud_token` when applying this Azure DevOps root.
Keep management enabled once Terraform manages the connection.
The connection is protected by `prevent_destroy`.

## Trivy

Terraform installs the Aqua Trivy extension at the organization level. The
Security pipeline scans the checked-out repository for dependency
vulnerabilities and misconfigurations in Dockerfiles, Helm charts, Kubernetes
manifests, and Terraform. It generates NuGet lock files during restore and skips
`.deprecated`. This job covers repository files. Scanning built images or live
Kubernetes workloads requires a separate job.

Download the full JSON from the build run's `trivy-report` artifact. Findings
produce a warning. Scanner execution errors fail the Trivy job.

## Snyk Open Source

Supply a UUID-format Snyk API token through `TF_VAR_snyk_token` in the protected
environment before applying this root. Terraform installs the Snyk Security Scan extension, creates
`Snyk_Service_Connection`, and authorizes Security to use it. The connection is
protected by `prevent_destroy`.

Open **Snyk Report** on the Security run to view project-level findings for
`FluxPayAPI.sln` and `FluxPay.Client`. The scans include transitive dependencies
and npm dev dependencies. Findings are report-only and Snyk Monitor is disabled.

To reproduce the scans locally, authenticate Snyk CLI and run from the repository root:

```bash
dotnet restore FluxPayAPI.sln
snyk test --file=FluxPayAPI.sln --json-file-output=/tmp/fluxpay-snyk-nuget.json
(cd src/authorization/FluxPay.Client && snyk test --file=package.json --dev --json-file-output=/tmp/fluxpay-snyk-npm.json)
```

Snyk CLI writes the JSON report and returns exit code `1` when it finds issues.

## Reference

- [Service connections](../../docs/SERVICE_CONNECTION_INVENTORY.md)
- [Pipelines](../../docs/PIPELINE_INVENTORY.md)
- [Variable groups](../../docs/VARIABLE_GROUP_CONSUMERS.md)
- [Access and maintenance](../../docs/DEVELOPER_ACCESS.md)
