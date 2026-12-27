#################################################################################################################
# NON-SENSITIVE VARIABLES
#################################################################################################################

variable "organization_url" {
  description = "Azure DevOps organization URL used by the provider."
  type        = string
  default     = "https://dev.azure.com/FluxPayProject"
}

variable "project_id" {
  description = "Azure DevOps project ID that owns the managed resources."
  type        = string
  default     = "29327428-805a-440b-9d16-fcf0ac20edb2"
}

variable "github_repository_id" {
  description = "GitHub repository in OWNER/REPOSITORY form used by all YAML pipelines."
  type        = string
  default     = "FluxPayProject/FluxPayAPI"
}

variable "pipeline_default_branch" {
  description = "Fully qualified default branch stored on Azure DevOps pipeline definitions."
  type        = string
  default     = "refs/heads/main"

  validation {
    condition     = startswith(var.pipeline_default_branch, "refs/heads/")
    error_message = "pipeline_default_branch must use the refs/heads/<branch> form."
  }
}

variable "backend_storage_account_name" {
  description = "Azure Storage account used by the infrastructure Terraform backend."
  type        = string
  default     = "tfstatestorage011"
}

variable "backend_container_name" {
  description = "Azure Blob container used by the infrastructure Terraform backend."
  type        = string
  default     = "tfstatecontainer01"
}

variable "library_azure_state_file" {
  description = "Blob key used by the Azure infrastructure Terraform root."
  type        = string
  default     = "fluxpay.azure.tfstate"
}

variable "library_azdo_state_file" {
  description = "Blob key used by the Azure DevOps infrastructure Terraform root."
  type        = string
  default     = "fluxpay.azdo.tfstate"
}

variable "library_cloudflare_state_file" {
  description = "Blob key used by the Cloudflare Terraform root."
  type        = string
  default     = "fluxpay.cloudflare.tfstate"
}

variable "library_sonarcloud_state_file" {
  description = "Blob key used by the SonarCloud Terraform root."
  type        = string
  default     = "fluxpay.sonarcloud.tfstate"
}

variable "azure_client_id" {
  description = "Azure service-principal client ID consumed by infrastructure pipelines."
  type        = string
  default     = "ab0a5dc1-ee52-4574-96e0-469f237928a6"
}

variable "azure_subscription_id" {
  description = "Azure subscription ID consumed by infrastructure pipelines."
  type        = string
  default     = "1b08b9a2-ac6d-4b86-8a2f-8fef552c8371"
}

variable "azure_tenant_id" {
  description = "Microsoft Entra tenant ID consumed by infrastructure pipelines."
  type        = string
  default     = "b40a105f-0643-4922-8e60-10fc1abf9c4b"
}

variable "azure_subscription_name" {
  description = "Azure subscription name used by the Azure Resource Manager service connection."
  type        = string
  default     = "Mithra"
}

variable "docker_hub_username" {
  description = "Docker Hub account used by the existing Docker Hub service connection."
  type        = string
  default     = "petrokolosov"
}

variable "azure_acr_registry_url" {
  description = "Azure Container Registry URL used by Azure_ACR_Connection."
  type        = string
  default     = "https://acrsharedd01.azurecr.io"
}

variable "azure_acr_username" {
  description = "Registry username used by the existing Azure ACR service connection."
  type        = string
  default     = "acrsharedd01"
}

variable "azure_acr_email" {
  description = "Email stored on the existing Azure ACR service connection."
  type        = string
  default     = "kolosovp94@gmail.com"
}

variable "manage_sonarcloud" {
  description = "Create and manage SonarCloud once a working token is available."
  type        = bool
  default     = false
}

variable "fluxpay_ghcr_user" {
  type        = string
  description = "GitHub account that owns the token used to publish FluxPay Helm charts."
}

variable "fluxpay_gitops_repository" {
  type        = string
  description = "HTTPS URL of the GitHub fluxcd-repository used by Flux."
  default     = "https://github.com/FluxPayProject/fluxcd-repository.git"
}

#################################################################################################################
# SENSITIVE VARIABLES
#################################################################################################################

variable "github_pat" {
  description = "GitHub PAT supplied through TF_VAR_github_pat."
  type        = string
  sensitive   = true
  nullable    = false

  validation {
    condition     = length(trimspace(var.github_pat)) > 0
    error_message = "github_pat must be a non-empty GitHub PAT."
  }
}

variable "backend_sas_token" {
  description = "Backend SAS token supplied through TF_VAR_backend_sas_token."
  type        = string
  sensitive   = true
}

variable "azure_client_secret" {
  description = "Azure service-principal client secret supplied through TF_VAR_azure_client_secret."
  type        = string
  sensitive   = true
}

variable "docker_hub_token" {
  description = "Docker Hub access token supplied through TF_VAR_docker_hub_token."
  type        = string
  sensitive   = true
}

variable "azure_acr_password" {
  description = "Registry password supplied through TF_VAR_azure_acr_password."
  type        = string
  sensitive   = true
}

variable "sonarcloud_token" {
  description = "SonarCloud token supplied through TF_VAR_sonarcloud_token."
  type        = string
  sensitive   = true
  default     = null
}

variable "snyk_token" {
  description = "Snyk API token supplied through TF_VAR_snyk_token."
  type        = string
  sensitive   = true
  nullable    = false

  validation {
    condition     = can(regex("^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$", var.snyk_token))
    error_message = "Supply a UUID-format Snyk API token through TF_VAR_snyk_token."
  }
}

variable "cloudflare_api_key" {
  description = "Cloudflare API key supplied through TF_VAR_cloudflare_api_key."
  type        = string
  sensitive   = true
}

variable "ansible_vault_password" {
  description = "Ansible Vault password supplied through TF_VAR_ansible_vault_password."
  type        = string
  sensitive   = true
  nullable    = false

  validation {
    condition     = length(trimspace(var.ansible_vault_password)) > 0
    error_message = "The Ansible Vault password must not be empty."
  }
}

variable "fluxcd_ansible_github_pat" {
  description = "FluxCD Ansible GitHub PAT supplied through TF_VAR_fluxcd_ansible_github_pat."
  type        = string
  sensitive   = true
  nullable    = false

  validation {
    condition     = length(trimspace(var.fluxcd_ansible_github_pat)) > 0
    error_message = "The FluxCD Ansible GitHub PAT must not be empty."
  }
}

variable "fluxpay_ghcr_token" {
  type        = string
  sensitive   = true
  description = "FluxPay GHCR token supplied through TF_VAR_fluxpay_ghcr_token."
}

variable "fluxpay_gitops_token" {
  type        = string
  sensitive   = true
  description = "FluxPay GitOps token supplied through TF_VAR_fluxpay_gitops_token."
}
