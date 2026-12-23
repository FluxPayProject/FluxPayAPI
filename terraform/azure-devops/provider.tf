provider "azuredevops" {
  org_service_url = var.organization_url
}

provider "github" {
  owner = split("/", var.github_repository_id)[0]
  token = var.github_pat
}
