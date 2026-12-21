# Cloudflare DNS Terraform

The dev root `environments/dev` manages the following A records in the existing Cloudflare zone.

- `fluxpay.razumovsky.me`
- `fluxpay-grafana.razumovsky.me`
- `fluxpay-prometheus.razumovsky.me`
- `fluxpay-alertmanager.razumovsky.me`

Set `traefik_public_ip` to the current public IPv4 of the Traefik LoadBalancer when running Terraform locally. Creation and updates require this value. Destroy can remove existing records after AKS has already been deleted.

## Run locally

Use a Cloudflare API token restricted to the `razumovsky.me` zone with DNS
read/edit access. Zone read access is only needed if discovering the zone ID.

From the repository root:

```bash
cd terraform/cloudflare/environments/dev
export CLOUDFLARE_API_TOKEN="<Cloudflare token>"
export TF_VAR_traefik_public_ip="<Traefik public IPv4>"
```

Create the ignored `backend.hcl` locally:

```hcl
storage_account_name = "tfstatestorage011"
container_name       = "tfstatecontainer01"
key                  = "cloudflare-dev.tfstate"
sas_token            = "<backend SAS token>"
```

Keep this state separate from Azure infrastructure's `azure.tfstate`.

```bash
terraform init -backend-config=backend.hcl
terraform fmt -check -recursive ../..
terraform validate
terraform plan -out=cloudflare.tfplan
```

Review the record/IP change, then apply:

```bash
terraform apply cloudflare.tfplan
```

If an existing record is not yet in state, inspect its ID and import it once
before planning; do not create a duplicate:

```bash
terraform import cloudflare_dns_record.application '<zone-id>/<dns-record-id>'
```

## Pipeline

**One-click provision** runs the Cloudflare stages after **FluxCD Ansible** succeeds.
The standalone **Cloudflare DNS** and **Cloudflare Drop** pipelines remain available.
Bootstrap waits for Traefik's public IP before completing. The DNS pipeline
connects to AKS with `Azure_Connection` and independently obtains the current
public IPv4 using `traefik_ip.py`. The script writes `traefik.auto.tfvars.json`
for Terraform Plan and fails if no valid public address is available.
The Cloudflare token comes from `Cloudflare_API_Key`.

Standalone runs use the same AKS lookup. PRs to `main` run a plan, and qualifying runs from `main` can apply.
