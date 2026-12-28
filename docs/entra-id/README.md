# Microsoft Entra ID setup for FluxPay

For the standalone production pipeline, start with [Entra ID Automation](ENTRA_ID_AUTOMATION.md). The portal walkthrough below also covers local development.

Use this guide to recreate the FluxPay app registration in a Microsoft Entra tenant. The [Microsoft Graph manifest reference](entra-manifest.json) includes the registration settings and identifiers. Credential values and timestamps are omitted.

For monitoring access, follow [Grafana sign-in](#8-grafana-sign-in). Grafana uses a separate single-tenant registration and its own group.

## 1. Register the application

In the Microsoft Entra admin center, go to **Entra ID → App registrations → New registration**. The existing registration is named **FluxPayEntraID**. Select **Accounts in any organizational directory** (`AzureADMultipleOrgs`).

- **Application (client) ID** — `25128d03-9817-4e11-bddf-dc5f6df4042a`.
- **Directory (tenant) ID** — `b40a105f-0643-4922-8e60-10fc1abf9c4b`.
- **Object ID** — `70609e14-9f90-462e-8c2f-7e3322cd00e6`.

Copy the client and tenant IDs for the new registration from **Overview**. The object ID identifies the directory object for administrative lookups.

![App registration overview](01-overview.jpg)

## 2. Configure authentication

Under **Authentication**, add the **Web** platform. The existing registration includes these redirect URIs.

- `https://fluxpay.razumovsky.me/authorization-redirect`
- `https://localhost:7000/authorization-redirect`
- `https://localhost:4200/authorization-redirect`
- `http://localhost:4200/authorization-redirect`
- `http://localhost:3000`

Use the public HTTPS host of the target ingress for the deployed callback. Match the local entries to the launch profiles you use. Compare the full `redirect_uri` in the authorization request with its Web entry.

![Web redirect URIs](02-redirects.jpg)

To reproduce the existing authentication settings, enable **Access tokens** and **ID tokens** under **Implicit grant and hybrid flows**. Leave **Front-channel logout URL** empty and **Allow public client flows** disabled. The SPA and public client redirect URI lists are empty. FluxPay's main sign-in flow uses authorization code with PKCE.

![Authentication settings](08-auth-settings.jpg)

## 3. Expose the API scope

In **Expose an API**, set the **Application ID URI** to `api://<CLIENT_ID>`. Add the enabled scope `FluxPayAuth.All` with these settings.

- **Who can consent** — Admins and users.
- **Admin consent display name** — FluxPayAuthScope.
- **Admin consent description** — Flux Pay Auth Scope.
- **User consent display name** and **description** — Access local environment.
- **Authorized client applications** — empty.

![Exposed API scope](04-expose-api.jpg)

## 4. Configure Microsoft Graph permissions and consent

Under **API permissions**, verify **Microsoft Graph → Delegated permissions → User.Read**. This is the only configured permission in the existing registration. If Entra adds it during registration, use the existing entry.

The source tenant shows **No** under **Admin consent required** and **Granted for kolosovp94_AD** under **Status**. To reproduce the tenant-wide grant, an administrator in the target tenant can select **Grant admin consent** after the permission is configured and then verify its status. The manifest records the configured permission. Verify the grant separately in the portal.

![Microsoft Graph User.Read and grant status](03-permissions.jpg)

## 5. Add app roles and the optional claim

In **App roles**, create two enabled roles with **Users/Groups** as the allowed member type.

- Set **Display name** and **Value** to `User`. Set **Description** to `Users role`.
- Set **Display name** and **Value** to `Admin`. Set **Description** to `Admin role`.

Assign the roles to the appropriate test users in the corresponding **Enterprise application**. Check the resulting claims in a fresh sign-in session.

In **Token configuration → Add optional claim**, add `sid` to the **ID token**. The manifest shows `None` for `groupMembershipClaims`.

![User and Admin app roles](07-app-roles.jpg)

![Optional sid claim on the ID token](06-token-configuration.jpg)

## 6. Create the client secret and configure FluxPay

Go to **Certificates & secrets → Client secrets → New client secret**. Create a secret for FluxPay and store its **Value** in the application's secret store as soon as Entra displays it. Use the value when configuring Authorization. The existing registration has one client secret named **Flux Pay Entra Secret**, with no certificates or federated credentials.

![Flux Pay client secret in Entra](05-credentials.jpg)

Set these environment variables for Authorization.

- `AzureAd__TenantId` and `AzureAd__ClientId` — the IDs of the target tenant and new registration.
- `ENTRA_ID_AUTH_SECRET` — the new secret's **Value** from the secret store. Authorization reads this environment variable directly.
- `AzureAd__Authority` — `https://login.microsoftonline.com/<TENANT_ID>/v2.0/`.
- `AzureAd__AzureAdTokenUrl` — `https://login.microsoftonline.com/<TENANT_ID>/oauth2/v2.0/token`.
- `AzureAd__Scopes` — `api://<CLIENT_ID>/FluxPayAuth.All openid offline_access`.
- `AzureAd__CallbackPath` — `/authorization-redirect`.
- `AzureAd__RedirectUri` — `http://localhost:3000` in the checked-in Authorization appsettings. Match this value to the redirect URI used by the corresponding code exchange.
- `AzureAd__Instance` — `https://login.microsoftonline.com`.

Update `AzureAd__TenantId`, `AzureAd__ClientId`, `AzureAd__Instance`, and `AzureAd__Scopes` for Sender and Consumer as well. Both services validate JWTs through `AddMicrosoftIdentityWebApi`. Check token issuer and audience after switching registrations.

### Where to set the values

- **IDE or dotnet** — Pass the variables to the Authorization process. The HTTPS launch profile uses `https://localhost:7000`. Use `dotnet dev-certs https --trust` to trust the development certificate on a supported system.
- **Docker Compose** — The Compose file passes `ENTRA_ID_AUTH_SECRET` from the environment. Set additional variables for the relevant containers in a local Compose override. The default Compose mapping exposes Authorization at `http://localhost:7000`. If you use the registered HTTPS callback on that port, configure a matching HTTPS endpoint.
- **AKS** — Set public configuration in Helm values under `env`, including the `AzureAd__Scopes` override in the GitOps overlay. The Authorization chart sources `ENTRA_ID_AUTH_SECRET` from the key of the same name in the `entra-id-auth-secret` Kubernetes Secret in the release namespace. The deployment uses SOPS for GitOps secrets. Match the public ingress host to the Web callback.

[Authorization appsettings](../../src/authorization/FluxPayAPI.Authorization.Presentation/appsettings.json) · [Authorization Helm chart](../../charts/authorization/README.md) · [Docker Compose](../../docker-compose.yaml)

## 7. Verify sign-in

1. Start the HTTPS sign-in flow and inspect the tenant, client ID, scopes, and full `redirect_uri` in the authorization request.
2. Sign in as a test user. Verify the callback, authorization-code exchange, session creation, and token refresh.
3. Check the expected `scp`, `sid`, and role claims for test users. For `AADSTS50011`, compare the callback scheme, host, port, and path. If ingress generates an incorrect callback, check forwarded headers and reverse proxy configuration. For a client secret error, check its expiry and confirm Authorization received the secret **Value**.

[Register an application](https://learn.microsoft.com/en-us/entra/identity-platform/quickstart-register-app) · [Configure redirect URIs and credentials](https://learn.microsoft.com/en-us/graph/auth-register-app-v2) · [Expose a scope](https://learn.microsoft.com/en-us/entra/identity-platform/scenario-protected-web-api-expose-scopes) · [Grant admin consent](https://learn.microsoft.com/en-us/entra/identity/enterprise-apps/grant-admin-consent)

## 8. Grafana sign-in

Open [Grafana](https://fluxpay-grafana.razumovsky.me/login) and choose **Sign in with Microsoft** or use the existing local administrator credentials. The steps below configure Microsoft sign-in for the two Grafana administrators. Local password sign-in works independently of Entra assignments.

Use **FluxPay Grafana**, a separate single-tenant Web application in the AKS directory. The API scopes, client secret and multi-tenant settings in sections 1–7 belong to **FluxPayEntraID**. Grafana uses a federated credential for AKS Workload Identity.

### 8.1. Register FluxPay Grafana

In [Microsoft Entra](https://entra.microsoft.com/), open **Entra ID → App registrations → New registration**. Enter **FluxPay Grafana**, choose **Accounts in this organizational directory only** and select **Web**. Enter the callback URI from step 8.2 and click **Register**. To inspect an existing registration, open **App registrations → FluxPay Grafana → Overview**.

![Single-tenant Grafana registration with the client ID and tenant ID highlighted](09-grafana-overview.jpg)

Use the following values to check the [Grafana GitOps overlay](https://github.com/FluxPayProject/fluxcd-repository/blob/master/overlays/aks/monitoring-grafana/entra.yml). If you recreate the registration or group, copy the new identifiers from the portal. The registration's **Object ID** identifies a different object from the **Application (client) ID**.

| Portal field | Value in dev | Setting in `entra.yml` |
| --- | --- | --- |
| Application (client) ID | `6c9683bc-73ac-4b8b-b194-6a9701458b78` | `azure.workload.identity/client-id` |
| Directory (tenant) ID | `b40a105f-0643-4922-8e60-10fc1abf9c4b` | `azure.workload.identity/tenant-id` |
| Grafana-Admins → Object ID | `096c5ea8-8172-47a6-b229-c454bcc6e504` | `allowed_groups` |

### 8.2. Configure Web redirects and permissions

Open **Authentication → Redirect URI configuration**. Under **Web**, save both addresses. The callback must match the public Grafana `root_url` followed by `login/azuread`.

- **Callback** — `https://fluxpay-grafana.razumovsky.me/login/azuread`
- **Root** — `https://fluxpay-grafana.razumovsky.me/`

![Both Web redirect URIs for the Grafana host](10-grafana-redirects.jpg)

Open **API permissions**. The dev registration lists **Microsoft Graph → User.Read** with type **Delegated**. Grafana requests `openid email profile offline_access` during sign-in. Check that both users have an email address and that the tenant permits the requested scopes. If consent is required, have a tenant administrator review and grant it.

![Microsoft Graph User.Read delegated permission for Grafana](11-grafana-permissions.jpg)

### 8.3. Bind the AKS service account

Check that the [AKS module](../../terraform/infrastructure/modules/aks/main.tf) enables the OIDC issuer and Workload Identity. From the FluxPayAPI root, read the issuer for the provisioned cluster using the dev Terraform backend.

```sh
terraform -chdir=terraform/infrastructure/environments/dev output -raw aks_oidc_issuer_url
```

In **App registrations → FluxPay Grafana → Certificates & secrets → Federated credentials**, open **grafana-aks** to verify an existing binding. For a new registration, select **Add credential → Kubernetes accessing Azure resources**.

![Federated credentials tab and the existing grafana-aks entry](12-grafana-federation.jpg)

| Field | Value |
| --- | --- |
| Cluster issuer URL | Full `aks_oidc_issuer_url` output, including the trailing slash |
| Namespace | `monitoring` |
| Service account name | `monitoring-grafana-entra` |
| Subject identifier | `system:serviceaccount:monitoring:monitoring-grafana-entra` |
| Name | `grafana-aks` |
| Audience | `api://AzureADTokenExchange` |

Check the generated subject before choosing **Add**. If AKS is recreated, compare the new issuer with the saved value even when the cluster name stays the same. The portal truncates long URLs in this view.

![Kubernetes federation scenario, issuer, namespace, service account, subject and audience](13-grafana-workload-identity.jpg)

The Grafana pod needs the label `azure.workload.identity/use: "true"`. The AKS webhook projects a service account token into the pod. Grafana uses `client_authentication = workload_identity` and reads the token path from `AZURE_FEDERATED_TOKEN_FILE`. See [Grafana’s Workload Identity instructions](https://grafana.com/docs/grafana/latest/setup-grafana/configure-access/configure-authentication/entraid/) for the required settings.

### 8.4. Create the security group

In **Entra ID → Groups → New group**, choose **Security**, name the group **Grafana-Admins** and set **Membership type** to **Assigned**. Add both administrators directly under **Members**. On **Overview**, copy the group's **Object ID** into `allowed_groups` and check the direct member count.

![Grafana-Admins security group, assigned membership, two direct users and group object ID](14-grafana-group.jpg)

### 8.5. Define the Grafana organization role

In **App registrations → FluxPay Grafana → App roles → Create app role**, enter the following values. Grafana reads the case-sensitive value `Admin` from the `roles` claim. This grants administration of the Grafana organization. Server administrator access is disabled for Entra accounts in this overlay.

| Field | Value |
| --- | --- |
| Display name | `Grafana Admin` |
| Allowed member types | **Users/Groups** |
| Value | `Admin` |
| Description | Manage the Grafana organization |
| Enabled | Yes |

![Enabled Grafana Admin role with Users/Groups membership and value Admin](15-grafana-role.jpg)

### 8.6. Assign the role to each user

Open **Enterprise applications → FluxPay Grafana → Properties**. Set **Assignment required?** to **Yes** and click **Save**.

![Assignment required set to Yes in the Grafana enterprise application](16-grafana-assignment-required.jpg)

The current tenant uses individual assignments. [Group-based application assignment requires Entra ID P1 or P2](https://learn.microsoft.com/en-us/entra/identity/enterprise-apps/assign-user-or-group-access-portal). Keep both users in the security group from step 8.4 so Grafana can check their membership separately.

1. Under **Users and groups → Add user/group**, select both users directly.
2. Under **Select a role**, choose **Grafana Admin** and click **Assign**.
3. Check for two rows with **Object type** set to **User** and **Role assigned** set to **Grafana Admin**.

![Two individual users assigned Grafana Admin with their names hidden](17-grafana-users.jpg)

### 8.7. Send group IDs and roles separately

In **App registrations → FluxPay Grafana → Token configuration → Add groups claim**, select **Security groups**. If `groups` already exists, open **… → Edit**. Under **ID**, select **Group ID** and leave **Emit groups as role claims** unchecked. Save the configuration.

![Group ID selected for the ID token and Emit groups as role claims unchecked](18-grafana-groups.jpg)

Open **Manifest → Microsoft Graph App Manifest** and verify `"groupMembershipClaims": "SecurityGroup"`. Selecting **Groups assigned to the application** would omit `Grafana-Admins` because the application is assigned directly to users.

![Microsoft Graph manifest showing the SecurityGroup setting](19-grafana-manifest.jpg)

### 8.8. Verify sign-in and revoke access

Follow the [Grafana rollout checks](https://github.com/FluxPayProject/fluxcd-repository/blob/master/docs/monitoring/METRICS.md#grafana-sign-in) after Flux reconciles the release. Use separate private sessions for each sign-in test.

| Test | Expected result |
| --- | --- |
| Assigned administrator in `Grafana-Admins` | Microsoft sign-in succeeds with organization role **Admin**. |
| Assigned user outside the group | Grafana rejects Microsoft sign-in even with the app role. |
| Group member without an application assignment | Entra denies access when assignment is required. |
| Local administrator with valid credentials | The password form remains available and local sign-in succeeds. |

To add an administrator, grant both security group membership and the direct app role. To revoke access, remove both assignments and end active Grafana sessions. Verify denial with a fresh Microsoft login. If the user also knows the shared local password, rotate it in Grafana and update the encrypted administrator credential.
