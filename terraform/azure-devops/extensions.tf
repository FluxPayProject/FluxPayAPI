resource "azuredevops_extension" "trivy" {
  publisher_id = "AquaSecurityOfficial"
  extension_id = "trivy-official"
}
