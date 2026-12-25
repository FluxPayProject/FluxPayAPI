# One-click deployment

In Azure DevOps, go to **Pipelines → Infrastructure → One-click provision** and
run it on `develop`. The five stages run in order through explicit dependencies.
The standalone infrastructure pipelines can also run independently. Both Terraform
apply stages use the `dev` environment and honor any checks configured there.

## Prerequisites

- Provision the pipeline definitions and their permissions using Azure DevOps Terraform. [Azure DevOps setup](../terraform/azure-devops/README.md)
- Give **One-click provision** and **Terraform Create** Azure credentials through `Terraform_Azure_Credentials`
  and access to the existing ACR `acrsharedd01` to assign `AcrPull`. Both Terraform
  pipelines use the Azure Storage backend in `Terraform_Backend_StateFile_Settings`.
  [Azure infrastructure setup](../terraform/infrastructure/README.md)
- Give **One-click provision** and **FluxCD Ansible** access to AKS through `Azure_Connection`, access to the
  playbook through `FluxCD_Ansible_GitHub`, and `ANSIBLE_VAULT_PASSWORD` through
  `FluxCD_Ansible_Vault`. The encrypted Vault supplies Flux's GitOps SSH key and
  SOPS age key. [Ansible bootstrap setup](https://github.com/FluxPayProject/fluxcd-operator-install-ansible#azure-pipelines)
- Give **One-click provision** and **Cloudflare DNS** a DNS token for the existing `razumovsky.me` zone through
  `Cloudflare_API_Key`. [Cloudflare setup](../terraform/cloudflare/README.md)

## Deployment flow

![Deployment flow on develop from Terraform plan and apply through Flux bootstrap, Traefik readiness, and the Cloudflare DNS update.](../img/one-click-deployment-detailed.drawio.svg)

- **Azure → FluxCD.** Azure Terraform records `rg_name` and `aks_name` in
  `azure.tfstate`. The Azure Apply stage precedes bootstrap, which uses
  matching settings (`rg-aks-d01` and `my-aks-cluster-d01`) to obtain a temporary
  kubeconfig. Update those settings together with any Terraform naming changes.
  [Terraform outputs](../terraform/infrastructure/environments/dev/outputs.tf) · [Bootstrap pipeline](../.azdo/infrastructure/fluxcd-ansible.yml)
- **Ingress → Cloudflare.** Bootstrap waits up to five minutes for the Traefik
  Service in the `traefik` namespace and up to five more for its LoadBalancer IP. It
  validates the IPv4 before completing. Cloudflare DNS then connects to AKS
  independently using `Azure_Connection`, waits for the public IPv4, and writes
  `traefik.auto.tfvars.json` before Terraform Plan. Failure to retrieve a public
  IP stops the pipeline. DNS state is saved separately in `cloudflare-dev.tfstate`.
  [Readiness check](../.azdo/infrastructure/traefik_ip.py) · [DNS pipeline](../.azdo/infrastructure/terraform-dns.yml)

## Verify and retry

After **Cloudflare_Apply** succeeds, confirm the A record resolves to the current
public IP of `service/traefik` and open [FluxPay over HTTPS](https://fluxpay.razumovsky.me/app/transactions).
If HTTPS is still unavailable, check the Flux `fluxpay` Kustomization and the
cert-manager certificate. [Platform validation](https://github.com/FluxPayProject/fluxcd-repository/blob/master/docs/AKS-PLATFORM.md#validation)

If a stage fails, fix the cause and rerun **One-click provision**. Terraform
uses the existing state files and plans against the current resources, Ansible
reconciles the existing Flux installation, and DNS is planned from the live IP.
You can also run **FluxCD Ansible** or **Cloudflare DNS** independently.
## One-click deletion

Run **Pipelines → Infrastructure → One-click delete** on `develop` to remove
the dev environment. The stages run sequentially:

1. `Cloudflare_Plan_Destroy`
2. `Cloudflare_Destroy`
3. `Azure_Plan_Destroy`
4. `Azure_Destroy`

The pipeline uses the existing Cloudflare and Azure Terraform state files and
removes managed DNS records before destroying AKS and its resource group.
Both apply stages honor the checks configured for the `dev` environment.
Deleting AKS can remove application data stored in its persistent volumes.

If a stage fails, fix the cause and rerun the pipeline. Terraform plans against
the current state, so resources already removed require no further deletion.
**Cloudflare Drop** and **Terraform Destroy** can also run independently.
