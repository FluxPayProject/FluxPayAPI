resource "azuredevops_variable_group" "fluxpay_ghcr_publisher" {
  project_id   = var.project_id
  name         = "FluxPay_GHCR_Publisher"
  description  = "Credentials for publishing FluxPay Helm charts to GHCR."
  allow_access = false

  variable {
    name  = "ghcr-user"
    value = var.fluxpay_ghcr_user
  }

  variable {
    name         = "ghcr-token"
    is_secret    = true
    secret_value = var.fluxpay_ghcr_token
  }
}

resource "azuredevops_variable_group" "fluxpay_gitops_writer" {
  project_id   = var.project_id
  name         = "FluxPay_GitOps_Writer"
  description  = "Credentials for committing published versions to the GitOps repository."
  allow_access = false

  variable {
    name  = "gitops-repository"
    value = var.fluxpay_gitops_repository
  }

  variable {
    name         = "gitops-token"
    is_secret    = true
    secret_value = var.fluxpay_gitops_token
  }
}
