# Variable groups

Terraform authorizes each group only for its active consumers under `.azdo/`.

## FluxPay-secrets-manual-only

Created manually and authorized for Azure DevOps Configure during bootstrap.
The pipeline maps `lib-manual-*` source values to Terraform inputs. Terraform
then updates the downstream groups and service connections. See the
[manual variable inventory](../terraform/azure-devops/README.md#manual-bootstrap) for the names and
their corresponding inputs.

## Terraform_Backend_StateFile_Settings

Used by One-click provision, One-click delete, Terraform Create, Terraform Destroy, Cloudflare DNS and Cloudflare Drop:

- `library-storage-account`, `library-storage-container`: Azure backend location.
- `library-sas-token`: protected backend credential.
- `library-state-file`: `azure.tfstate`, used by Create/Destroy. Cloudflare uses
  the separate `cloudflare-dev.tfstate` key.

## Terraform_Azure_Credentials

Used by One-click provision, One-click delete, Terraform Create and Terraform Destroy:

- `library-client-id`, `library-subscription-id`, `library-tenant-id`.
- `library-client-secret`: protected service-principal secret.

Keep this group while the infrastructure YAML uses its `ARM_*` inputs rather
than `Azure_Connection`. Cloudflare DNS does not consume Azure credentials.

## FluxCD_Ansible_Vault

Used by One-click provision and FluxCD Ansible for `ANSIBLE_VAULT_PASSWORD`.

## Cloudflare_API_Key

Used by One-click provision, One-click delete, Cloudflare DNS and Cloudflare Drop. `cloudflare-api-key` supplies `CLOUDFLARE_API_TOKEN`.
The zone ID comes from the Cloudflare Terraform variable default.

Legacy AKS, prefix, PostgreSQL, Redis, Entra ID and tfvars-transformation groups
have no active `.azdo/` consumers. Required application/platform secrets belong
in the GitOps secret workflow, not restored legacy groups.
