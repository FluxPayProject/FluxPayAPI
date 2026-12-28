locals {
  pipelines = {
    pr_validation_auth = {
      name         = "PR Validation Auth"
      folder       = "\\PR Validation"
      yaml_path    = ".azdo/pr-validation/pr-validation-auth.yml"
      queue_status = "disabled"
    }
    pr_validation_sender = {
      name         = "PR Validation Sender"
      folder       = "\\PR Validation"
      yaml_path    = ".azdo/pr-validation/pr-validation-sender.yml"
      queue_status = "disabled"
    }
    pr_validation_consumer = {
      name         = "PR Validation Consumer"
      folder       = "\\PR Validation"
      yaml_path    = ".azdo/pr-validation/pr-validation-consumer.yml"
      queue_status = "disabled"
    }
    build_auth = {
      name         = "Build Auth"
      folder       = "\\Build"
      yaml_path    = ".azdo/build/build-auth.yml"
      queue_status = "disabled"
    }
    build_sender = {
      name         = "Build Sender"
      folder       = "\\Build"
      yaml_path    = ".azdo/build/build-sender.yml"
      queue_status = "disabled"
    }
    build_consumer = {
      name         = "Build Consumer"
      folder       = "\\Build"
      yaml_path    = ".azdo/build/build-consumer.yml"
      queue_status = "disabled"
    }
    security = {
      name           = "Security"
      folder         = "\\Security"
      yaml_path      = ".azdo/security/security.yml"
      default_branch = "refs/heads/main"
    }
    entra_automation = {
      name           = "Entra ID Automation"
      folder         = "\\Infrastructure"
      yaml_path      = ".azdo/infrastructure/entra-bootstrap.yml"
      default_branch = "refs/heads/develop"
    }
    one_click_provision = {
      name           = "One-click provision"
      folder         = "\\Infrastructure"
      yaml_path      = ".azdo/infrastructure/one-click-provision.yml"
      default_branch = "refs/heads/develop"
    }
    one_click_delete = {
      name           = "One-click delete"
      folder         = "\\Infrastructure"
      yaml_path      = ".azdo/infrastructure/one-click-delete.yml"
      default_branch = "refs/heads/develop"
    }
    terraform_create = {
      name      = "Terraform Azure Create"
      folder    = "\\Infrastructure"
      yaml_path = ".azdo/infrastructure/terraform-azure-create.yml"
    }
    fluxcd_ansible = {
      name           = "FluxCD Ansible"
      folder         = "\\Infrastructure"
      yaml_path      = ".azdo/infrastructure/fluxcd-ansible.yml"
      default_branch = "refs/heads/develop"
    }
    terraform_destroy = {
      name           = "Terraform Azure Destroy"
      folder         = "\\Infrastructure"
      yaml_path      = ".azdo/infrastructure/terraform-azure-destroy.yml"
      default_branch = "refs/heads/develop"
    }
    cloudflare_drop = {
      name           = "Cloudflare DNS Destroy"
      folder         = "\\Infrastructure"
      yaml_path      = ".azdo/infrastructure/terraform-cloudflare-dns-destroy.yml"
      default_branch = "refs/heads/develop"
    }
    cloudflare_dns = {
      name           = "Cloudflare DNS Create"
      folder         = "\\Infrastructure"
      yaml_path      = ".azdo/infrastructure/terraform-cloudflare-dns-create.yml"
      default_branch = "refs/heads/develop"
    }
    sonarcloud_configure = {
      name           = "SonarCloud Configure"
      folder         = "\\Infrastructure"
      yaml_path      = ".azdo/infrastructure/terraform-sonarcloud-configure.yml"
      default_branch = "refs/heads/develop"
    }
    azure_devops_configure = {
      name           = "Azure DevOps Configure"
      folder         = "\\Infrastructure"
      yaml_path      = ".azdo/infrastructure/terraform-azure-devops-configure.yml"
      default_branch = "refs/heads/develop"
    }
  }

  build_pipelines = toset(["build_auth", "build_consumer", "build_sender"])
  release_pipelines = setunion(local.build_pipelines, toset([
    "pr_validation_auth",
    "pr_validation_consumer",
    "pr_validation_sender",
  ]))

  release_variable_groups = {
    ghcr   = azuredevops_variable_group.fluxpay_ghcr_publisher.id
    gitops = azuredevops_variable_group.fluxpay_gitops_writer.id
  }

  release_pipeline_groups = {
    for pair in setproduct(local.release_pipelines, keys(local.release_variable_groups)) :
    "${pair[0]}_${pair[1]}" => {
      variable_group_id = local.release_variable_groups[pair[1]]
      pipeline_key      = pair[0]
    }
  }

  variable_group_pipeline_authorizations = {
    entra_gitops = {
      variable_group_id = azuredevops_variable_group.fluxpay_gitops_writer.id
      pipeline_key      = "entra_automation"
    }
    one_click_backend = {
      variable_group_id = azuredevops_variable_group.terraform_backend_settings.id
      pipeline_key      = "one_click_provision"
    }
    one_click_azure = {
      variable_group_id = azuredevops_variable_group.terraform_azure_credentials.id
      pipeline_key      = "one_click_provision"
    }
    one_click_fluxcd = {
      variable_group_id = azuredevops_variable_group.fluxcd_ansible_vault.id
      pipeline_key      = "one_click_provision"
    }
    one_click_cloudflare = {
      variable_group_id = azuredevops_variable_group.cloudflare_api_key.id
      pipeline_key      = "one_click_provision"
    }
    one_click_delete_backend = {
      variable_group_id = azuredevops_variable_group.terraform_backend_settings.id
      pipeline_key      = "one_click_delete"
    }
    one_click_delete_azure = {
      variable_group_id = azuredevops_variable_group.terraform_azure_credentials.id
      pipeline_key      = "one_click_delete"
    }
    one_click_delete_cloudflare = {
      variable_group_id = azuredevops_variable_group.cloudflare_api_key.id
      pipeline_key      = "one_click_delete"
    }
    fluxcd_ansible = {
      variable_group_id = azuredevops_variable_group.fluxcd_ansible_vault.id
      pipeline_key      = "fluxcd_ansible"
    }
    backend_sonarcloud = {
      variable_group_id = azuredevops_variable_group.terraform_backend_settings.id
      pipeline_key      = "sonarcloud_configure"
    }
    backend_create = {
      variable_group_id = azuredevops_variable_group.terraform_backend_settings.id
      pipeline_key      = "terraform_create"
    }
    backend_destroy = {
      variable_group_id = azuredevops_variable_group.terraform_backend_settings.id
      pipeline_key      = "terraform_destroy"
    }
    backend_cloudflare = {
      variable_group_id = azuredevops_variable_group.terraform_backend_settings.id
      pipeline_key      = "cloudflare_dns"
    }
    backend_cloudflare_drop = {
      variable_group_id = azuredevops_variable_group.terraform_backend_settings.id
      pipeline_key      = "cloudflare_drop"
    }
    azure_create = {
      variable_group_id = azuredevops_variable_group.terraform_azure_credentials.id
      pipeline_key      = "terraform_create"
    }
    azure_destroy = {
      variable_group_id = azuredevops_variable_group.terraform_azure_credentials.id
      pipeline_key      = "terraform_destroy"
    }
    cloudflare_drop = {
      variable_group_id = azuredevops_variable_group.cloudflare_api_key.id
      pipeline_key      = "cloudflare_drop"
    }
    cloudflare_dns = {
      variable_group_id = azuredevops_variable_group.cloudflare_api_key.id
      pipeline_key      = "cloudflare_dns"
    }
  }
}

resource "azuredevops_build_definition" "pipeline" {
  for_each = local.pipelines

  depends_on = [github_actions_secret.release]

  project_id      = var.project_id
  name            = each.value.name
  path            = each.value.folder
  agent_pool_name = "Azure Pipelines"
  queue_status    = lookup(each.value, "queue_status", "enabled")

  ci_trigger {
    use_yaml = true
  }

  pull_request_trigger {
    use_yaml = true

    forks {
      enabled       = false
      share_secrets = false
    }
  }

  repository {
    repo_type             = "GitHub"
    repo_id               = var.github_repository_id
    branch_name           = lookup(each.value, "default_branch", var.pipeline_default_branch)
    yml_path              = each.value.yaml_path
    service_connection_id = azuredevops_serviceendpoint_github.github.id
    report_build_status   = true
  }

  features {
    skip_first_run = true
  }
}

resource "azuredevops_environment" "dev" {
  project_id  = var.project_id
  name        = "dev"
  description = "Deployment environment used by the maintained Terraform apply pipelines."
}

resource "azuredevops_pipeline_authorization" "github_repository" {
  for_each = azuredevops_build_definition.pipeline

  project_id  = var.project_id
  resource_id = azuredevops_serviceendpoint_github.github.id
  type        = "endpoint"
  pipeline_id = each.value.id
}

resource "azuredevops_pipeline_authorization" "fluxcd_azure" {
  project_id  = var.project_id
  resource_id = azuredevops_serviceendpoint_azurerm.azure.id
  type        = "endpoint"
  pipeline_id = azuredevops_build_definition.pipeline["fluxcd_ansible"].id
}

resource "azuredevops_pipeline_authorization" "one_click_azure" {
  project_id  = var.project_id
  resource_id = azuredevops_serviceendpoint_azurerm.azure.id
  type        = "endpoint"
  pipeline_id = azuredevops_build_definition.pipeline["one_click_provision"].id
}

resource "azuredevops_pipeline_authorization" "cloudflare_azure" {
  project_id  = var.project_id
  resource_id = azuredevops_serviceendpoint_azurerm.azure.id
  type        = "endpoint"
  pipeline_id = azuredevops_build_definition.pipeline["cloudflare_dns"].id
}

resource "azuredevops_pipeline_authorization" "docker_hub" {
  for_each = local.release_pipelines

  project_id  = var.project_id
  resource_id = azuredevops_serviceendpoint_dockerregistry.docker_hub.id
  type        = "endpoint"
  pipeline_id = azuredevops_build_definition.pipeline[each.value].id
}

resource "azuredevops_pipeline_authorization" "sonarcloud_settings" {
  count = var.manage_sonarcloud ? 1 : 0

  project_id  = var.project_id
  resource_id = azuredevops_variable_group.sonarcloud[0].id
  type        = "variablegroup"
  pipeline_id = azuredevops_build_definition.pipeline["sonarcloud_configure"].id
}

resource "azuredevops_pipeline_authorization" "sonarcloud" {
  count = var.manage_sonarcloud ? 1 : 0

  project_id  = var.project_id
  resource_id = azuredevops_serviceendpoint_sonarcloud.sonarcloud[0].id
  type        = "endpoint"
  pipeline_id = azuredevops_build_definition.pipeline["security"].id
}

resource "azuredevops_pipeline_authorization" "snyk" {
  project_id  = var.project_id
  resource_id = azuredevops_serviceendpoint_snyk.snyk.id
  type        = "endpoint"
  pipeline_id = azuredevops_build_definition.pipeline["security"].id
}

resource "azuredevops_pipeline_authorization" "variable_group" {
  for_each = local.variable_group_pipeline_authorizations

  project_id  = var.project_id
  resource_id = each.value.variable_group_id
  type        = "variablegroup"
  pipeline_id = azuredevops_build_definition.pipeline[each.value.pipeline_key].id
}

resource "azuredevops_pipeline_authorization" "release_variable_group" {
  for_each = local.release_pipeline_groups

  project_id  = var.project_id
  resource_id = each.value.variable_group_id
  type        = "variablegroup"
  pipeline_id = azuredevops_build_definition.pipeline[each.value.pipeline_key].id
}

resource "azuredevops_pipeline_authorization" "environment" {
  for_each = toset(["terraform_create", "terraform_destroy", "cloudflare_dns", "cloudflare_drop", "sonarcloud_configure", "one_click_provision", "one_click_delete"])

  project_id  = var.project_id
  resource_id = azuredevops_environment.dev.id
  type        = "environment"
  pipeline_id = azuredevops_build_definition.pipeline[each.value].id
}
