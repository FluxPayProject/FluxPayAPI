resource "azurerm_kubernetes_cluster" "aks" {
  name                = var.aks_name
  kubernetes_version  = var.kubernetes_version
  location            = var.resource_group_location
  resource_group_name = var.resource_group_name
  dns_prefix          = var.aks_name
  node_resource_group = var.aks_node_resource_group_name

  role_based_access_control_enabled = true

  default_node_pool {
    name                        = "systempool"
    node_count                  = var.system_node_count
    vm_size                     = var.default_node_pool_vm_size
    type                        = var.default_node_pool_type
    temporary_name_for_rotation = "rotationpool"

    upgrade_settings {
      drain_timeout_in_minutes      = 0
      max_surge                     = "10%"
      node_soak_duration_in_minutes = 0
    }
  }

  identity {
    type = "SystemAssigned"
  }

  network_profile {
    network_plugin = "azure"
    network_policy = "azure"
  }
}

resource "azurerm_kubernetes_cluster_node_pool" "ci" {
  name                  = "ci"
  kubernetes_cluster_id = azurerm_kubernetes_cluster.aks.id
  vm_size               = var.ci_node_pool_vm_size
  mode                  = "User"
  node_count            = 3
  os_disk_size_gb       = 64
  os_disk_type          = "Managed"
  node_labels = {
    workload = "azure-devops"
  }
  node_taints = ["workload=azure-devops:NoSchedule"]

  upgrade_settings {
    max_surge = "1"
  }
}
