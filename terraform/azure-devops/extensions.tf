resource "azuredevops_extension" "trivy" {
  publisher_id = "AquaSecurityOfficial"
  extension_id = "trivy-official"
}

resource "azuredevops_extension" "snyk" {
  publisher_id = "Snyk"
  extension_id = "snyk-security-scan"
}
