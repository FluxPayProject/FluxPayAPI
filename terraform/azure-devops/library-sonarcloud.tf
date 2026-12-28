resource "azuredevops_variable_group" "sonarcloud" {
  count = var.manage_sonarcloud ? 1 : 0

  project_id   = var.project_id
  name         = "SonarCloud_Settings"
  description  = "User token for the SonarCloud Terraform pipeline."
  allow_access = false

  variable {
    name         = "library-sonarcloud-token"
    is_secret    = true
    secret_value = var.sonarcloud_token
  }
}
