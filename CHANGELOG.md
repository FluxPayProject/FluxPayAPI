# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning v2.0.0](https://semver.org/spec/v2.0.0.html).

## [2.x.x] - In progress

### Changed

- Skipped: FP-11. Organization README update
- Skipped: FP-22. Write Python scripts for Terraform
- FP-12. Organization description
- FP-29. Collect Kubernetes logs with Alloy and Loki
- FP-30. Instrument FluxPay services with OpenTelemetry and send traces to Tempo
- FP-31. Verify the full observability stack end to end
- FP-45. Set up Microsoft Entra ID for Grafana sign-in
- FP-61. Propose Logging tech stack and configuration
- FP-67. Fix Docker build cache hits for GitHub Actions pipelines
- FP-69. Fix monitoring-alloy-logs Daemon set stuck in Pending
- FP-70. Implement Kubernetes Descheduler for balanced pods scaling
- FP-71. Move all flux-kustomizations, helm repositories, helm releases under flux-system namespace
- FP-72. Refactor FluxPay microservices FluxCD manifests
- FP-73. Refactor Monitoring FluxCD manifests
- FP-75. Increase max pods count for node pool in Terraform
- FP-77. Manage Terraform version in Azure Pipelines efficiently
- FP-78. Refactor Azure DevOps Terraform module
- FP-79. Add an Azure DevOps pipeline to configure SonarCloud with Terraform
- FP-80. Refactors in Azure DevOps Terraform + Azure Pipelines

## [2.3.0] - 23-Dec-2026

### Changed

- FP-53. Disable PR Validation pipelines
- FP-57. Configure Azure DevOps agent pool on AKS
- FP-58. Migrate microservice build pipelines from Azure DevOps to GitHub Actions

## [2.2.0] - 21-Dec-2026

### Changed

- FP-10. Repository README updates
- FP-13. Repository description
- FP-27. Deploy and verify the dev metrics stack with FluxCD
- FP-28. Configure Prometheus metrics, Grafana dashboards, and alerts
- FP-41. Write documentation about Metrics tech stack and configuration
- FP-42. Verify dev metrics end to end
- FP-43. Implement pipeline for Azure DevOps variable groups automation
- FP-44. Fix bug in Cloudflare DNS pipeline
- FP-46. Implement "One-click app provision pipeline" in YAML
- FP-47. Fix valkey issue
- FP-48. Refactor secrets configuration in FluxCD
- FP-49. Deploy additional ingresses
- FP-50. Define Happy path for smoke testing
- FP-51. Implement "One-click app deletion pipeline" in YAML

## [2.1.0] - 11-Dec-2026

### Changed

- FP-32 — Add an independent Security stage to Azure DevOps
- FP-33 — Move SonarCloud analysis into Security
- FP-34 — Add Trivy scanning to Security
- FP-35 — Add Snyk dependency scanning to Security
- FP-36 — Deploy Trivy Operator to AKS through Flux
- FP-37 — Run the security pilot and capture the results
- FP-38 — Triage pilot findings and create remediation cards

## [2.0.0] - 07-Dec-2026

### Changed

- FP-1 — Implement one-click deployment
- FP-2 — Document one-click deployment orchestration
- FP-3 — Write a one-click deployment diagram
- FP-4 — Rename project to FluxPay
- FP-5 — Manage technical debt
- FP-6 — FluxCD repository dry run
- FP-7 — FluxCD repository CI pipelines
- FP-8 — FluxCD operator MCP server
- FP-9 — Automate FluxCD helm chart deployment from develop branch
- FP-14 — Collect all secrets in one place
- FP-15 — Optimize build pipelines in Azure DevOps
- FP-16 — Display version on swagger UI
- FP-17 — Investigate and fix Redis error after AKS restart
- FP-18 — Drop down duplication lines quality gate in SonarCloud (<= 50%)
- FP-19 — Investigate if SonarCloud quality gate may be configured as code, in some config file in repo
- FP-20 — Document EntraID configuration
- FP-21 — Move azure devops terraform code to terraform/azure-devops folder
- FP-23 — Investigate on Azure DevOps double pipeline trigger
- FP-24 — Implement pipeline for FluxCD provision for AKS using Ansible
- FP-25 — Use Terraform provider for SonarCloud to define quality gate as code
- FP-26 — Implement one-click infrastructure destroy
- Add dotnet install step to CI/CD
- Upgrade .NET version to 10
- Organize ports for apps, containers, services
- Run sonar scan only on auth service CI, skip other services
- Ignore docker compose file for azure devops CI
- Skip CI if updates was only in MD files (trigger update)
- DockerFiles optimization for faster builds
- Split CI by separate Jobs to speed up builds
- Use Docker cache in CI
- Transform Frontend URL by using volume mount and configmaps

## [1.0.0] - 18-Apr-2026

### Changed

- Terraform tech debt
- HELM charts
- Merge gitignore files
- Update gitversion tasks
- HELM deployment pipelines
- Terraform infrastructure provision azure pipelines
- Cloudflare DNS automation using PowerShell
- Move ACR to separate resource group
- K8s Rollout deploy pipeline deprecated
- Merge two docker builds templates for docker build and push
- Add integration tests project to auth service
- Create a separate powershell script for build and tag docker images
- Move configure AKS cluster to separate pipeline
- Cloudflare DNS automation using PowerShell in Azure pipelines
- Configure CD with AKS and HELM
- Helm deploy powershell script
- Move ingress and certificates to HELM chart
- Install Prometheus Grafana Alert manager using HELM
- Configure ingress for Prometheus Grafana Alert manager
- Fix encoding
- Merge plan and plan-destroy terraform pipelines
- Configure HPA for services
- Fix the error Unable to unprotect the message.State.
- ArgoCD initial config
- ArgoCD application manifest
- Add nuget.config
- Delete ArgoCD configs
- Add Renovate dashboard link to README
- Update GitVersion tasks in Azure DevOps
- Add SonarCloud scan to Azure DevOps PR validation
- Add separate build pipelines in Azure DevOps
- Split pipelines by folders: pr validation, build, infrastructure
- Update Cloudflare step: add only DNS record for ingress
- Add deployed project URLs to README
- Platform: Change PostgeSQL to be cluster IP
- Disable terraform log info
- Add AKS node pool name
- Platform updates
- Azure DevOps library terraform
- Wrap platform postgres deployment to powershell script
- Update verify encoding script
- Rename platform pipeline
- Run SonarCloud scan only if source branch is main (add if condition)
- For Docker CI/CD build: add one more tag with short commit sha
- Add build pipelines trigger on tag
- Docker script add logs
