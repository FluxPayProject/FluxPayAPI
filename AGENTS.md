# FluxPayAPI

## Find the relevant code

- `src/authorization/`, `src/sender/`, `src/consumer/` contain the .NET services and their tests. `src/shared/` contains shared contracts and application code. `src/authorization/FluxPay.Client/` contains the Angular client.
- `charts/{authorization,sender,consumer}/` contains the published Helm charts. Dev-specific values and release pins are in the sibling GitOps repository at `overlays/aks/fluxpay/`.
- `.azdo/build/` and `.azdo/pr-validation/` contain service entry points. `.azdo/templates/` contains shared stages. `.github/workflows/` and `.github/workflows/microservice-build-template.yml` define GitHub CI.
- `.azdo/infrastructure/one-click-provision.yml` orchestrates Azure Plan/Apply, Flux bootstrap and Cloudflare Plan/Apply. Standalone infrastructure pipelines and bootstrap/readiness Python helpers live alongside it.
- `terraform/infrastructure/environments/dev/` provisions AKS using `terraform/infrastructure/modules/`. `terraform/cloudflare/environments/dev/` manages DNS. `terraform/azure-devops/` configures pipelines and `terraform/sonarcloud/` configures the quality gate.
- `scripts/gitops/publish-release.py` updates chart tags, image tags and digests in GitOps. Successful `develop` builds update `master`, and eligible PRs update `preview/pr-<number>` branches. Read `docs/ONE_CLICK_DEPLOYMENT.md` for deployment contracts and the relevant Terraform README for operational commands.

## Change and verify efficiently

- Start with `git status --short`, `rg --files <path>` and `rg -n <pattern> <path>`. Follow direct callers and shared templates before expanding scope. Read relevant documentation sections on demand.
- Skip `.deprecated/`, `img/`, documentation images, `artifacts/`, `bin/`, `obj/`, `node_modules/`, `.terraform/` and lockfiles unless relevant. Keep credentials, Terraform state and saved plans out of context.
- Use Context Mode when available for large build/test logs and generated output. Retrieve exact details needed for edits or verification.
- Keep Azure and DNS state separate, preserve the shared plan/apply template contracts, and keep application image/chart versions and GitOps pins consistent. For cross-repository changes, consult the relevant sibling repository's guidance and affected files when available.
- For .NET run `dotnet test <affected-test-project.csproj>` and select integration tests when behavior requires them. Use `FluxPayAPI.sln` for solution-wide checks.
- For Angular, run `npm run typecheck` and the relevant `npm test` or `npm run build` checks from `src/authorization/FluxPay.Client/`. Use the existing lockfile for dependency installation.
- Run `helm lint charts/<service>` and use the corresponding GitOps values when validating dev configuration.
- Run `terraform fmt -check -recursive` against the affected tree and `terraform validate` in the affected initialized root. Consult its README for backend and plan commands.
- Match pipeline checks to the changed stages. Filter test, plan and CI output to failures, summary and relevant diff. Preserve unrelated working-tree changes and keep live operations within task scope.
