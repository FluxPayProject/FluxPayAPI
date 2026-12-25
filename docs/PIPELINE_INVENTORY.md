# Managed pipelines

`pipelines.tf` creates the maintained pipelines using the `FluxPay` GitHub connection,
repository `FluxPayProject/FluxPayAPI` and hosted `Azure Pipelines` pool.

- PR Validation Auth (disabled): `.azdo/pr-validation/pr-validation-auth.yml`
- PR Validation Consumer (disabled): `.azdo/pr-validation/pr-validation-consumer.yml`
- PR Validation Sender (disabled): `.azdo/pr-validation/pr-validation-sender.yml`
- Build Auth (disabled): `.azdo/build/build-auth.yml`
- Build Consumer (disabled): `.azdo/build/build-consumer.yml`
- Build Sender (disabled): `.azdo/build/build-sender.yml`
- Security (main CI): `.azdo/security/security.yml`
- One-click provision: `.azdo/infrastructure/one-click-provision.yml`
- One-click delete: `.azdo/infrastructure/one-click-delete.yml`
- Terraform Create: `.azdo/infrastructure/terraform-create.yml`
- FluxCD Ansible: `.azdo/infrastructure/fluxcd-ansible.yml`
- Terraform Destroy: `.azdo/infrastructure/terraform-destroy.yml`
- Cloudflare DNS: `.azdo/infrastructure/terraform-dns.yml`
- Cloudflare Drop: `.azdo/infrastructure/cloudflare-drop.yml`
- Azure DevOps Configure: `.azdo/infrastructure/azure-devops-configure.yml`

Terraform manages names, folders, repository connections, default branches and queue statuses.
YAML owns CI/PR triggers. `pipeline_default_branch` defaults to `refs/heads/main`;
override it with `TF_VAR_pipeline_default_branch` when needed.

Azure DevOps Configure runs manually on `develop` and consumes the manually
managed `FluxPay-secrets-manual-only` group. See [manual bootstrap and usage](../terraform/azure-devops/README.md#azure-devops-configuration-pipeline).

Terraform also creates the `dev` environment and grants access to the six
Terraform apply pipelines. `terraform output pipeline_definitions` shows actual
pipeline IDs and paths.

## One-click deployment

See [One-click deployment](ONE_CLICK_DEPLOYMENT.md) for the Azure, FluxCD,
and Cloudflare pipeline sequence, deletion, prerequisites, and retry steps.

## FluxPay delivery

The Auth, Sender and Consumer GitHub Actions workflows call the shared
`microservice-build-template.yml` workflow. Each release publishes one image and one chart
with the same GitVersion-based version. GitOps updates the chart tag, image tag
and image digest in one commit. Concurrent service runs retry their GitOps push
against the latest commit.

- Builds from `main`, `develop` and `v*` tags publish images and charts.
  Only builds from `develop` update `fluxcd-repository/master`.
- Pull requests targeting `main` or `develop` run checks without publication.
- The standalone Security pipeline runs SonarCloud, Trivy and Snyk on commits to
  `main`. [Scanner configuration and reports](../terraform/azure-devops/README.md#sonarcloud)
- Azure DevOps Build and PR Validation definitions are disabled. Their legacy
  YAML is retained for reference.

### Rollout

1. Ensure the existing GitHub PAT has repository Secrets read and write permission.
2. Review and apply the Azure DevOps Terraform plan to create the GitHub Actions
   release secrets, disable the old Build definitions and create the Security
   pipeline with its service permissions.
3. Verify all three GitHub Actions workflows publish their respective images and
   charts and that builds from `develop` commit the matching GitOps pins.
4. Reconcile the GitOps repository changes to retire the AKS build agents.
   Verify Flux rollout after the next `develop` build. Revert a release GitOps
   commit to restore its previous chart and image pins together.

Keep the legacy `Configure Platform` pipeline disabled.
