resource "azuredevops_variable_group" "fluxcd_ansible_vault" {
  project_id   = var.project_id
  name         = "FluxCD_Ansible_Vault"
  description  = "Ansible Vault password for FluxCD provisioning on dev AKS."
  allow_access = false

  variable {
    name         = "ANSIBLE_VAULT_PASSWORD"
    is_secret    = true
    secret_value = var.ansible_vault_password
  }
}
