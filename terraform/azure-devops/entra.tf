resource "azuredevops_environment" "entra" {
  project_id  = var.project_id
  name        = "fluxpay-entra"
  description = "Independent approval and exclusive lock for FluxPay Entra changes."
}

resource "azuredevops_pipeline_authorization" "entra_environment" {
  project_id  = var.project_id
  resource_id = azuredevops_environment.entra.id
  type        = "environment"
  pipeline_id = azuredevops_build_definition.pipeline["entra_automation"].id
}

resource "azuredevops_pipeline_authorization" "entra_azure" {
  project_id  = var.project_id
  resource_id = azuredevops_serviceendpoint_azurerm.azure.id
  type        = "endpoint"
  pipeline_id = azuredevops_build_definition.pipeline["entra_automation"].id
}
