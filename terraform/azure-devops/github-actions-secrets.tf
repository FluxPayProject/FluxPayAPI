locals {
  github_actions_secrets = {
    DOCKER_HUB_USERNAME = var.docker_hub_username
    DOCKER_HUB_TOKEN    = var.docker_hub_token
    GHCR_USER           = var.fluxpay_ghcr_user
    GHCR_TOKEN          = var.fluxpay_ghcr_token
    GITOPS_TOKEN        = var.fluxpay_gitops_token
  }
}

resource "github_actions_secret" "release" {
  for_each = nonsensitive(toset(keys(local.github_actions_secrets)))

  repository  = split("/", var.github_repository_id)[1]
  secret_name = each.key
  value       = local.github_actions_secrets[each.key]
}
