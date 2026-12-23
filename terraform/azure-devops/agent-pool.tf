resource "azuredevops_agent_pool" "aks_ci" {
  name           = "FluxPay-AKS"
  auto_provision = false
  auto_update    = true
}

resource "azuredevops_agent_queue" "aks_ci" {
  project_id    = var.project_id
  agent_pool_id = azuredevops_agent_pool.aks_ci.id
}

resource "azuredevops_pipeline_authorization" "aks_ci" {
  for_each = local.build_pipelines

  project_id  = var.project_id
  resource_id = azuredevops_agent_queue.aks_ci.id
  type        = "queue"
  pipeline_id = azuredevops_build_definition.pipeline[each.value].id
}
