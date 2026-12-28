"""Manual production Entra reconciliation and encrypted GitOps delivery."""

import hashlib
import json
import os
import re
import subprocess
import sys
import tempfile
import time
from datetime import datetime, timedelta, timezone
from pathlib import Path
from urllib.error import HTTPError
from urllib.request import Request, urlopen
from uuid import UUID, uuid5

from ruamel.yaml import YAML

SOURCE = Path(__file__).resolve().parents[2]
REPO = "FluxPayProject/fluxcd-repository"
BRANCH = "automation/fluxpay-entra"
OVERLAY = Path("overlays/aks/fluxpay")
STATE = OVERLAY / "entra-state.json"
SECRET = OVERLAY / "04-entra-id-auth-secret.enc.yml"
GRAPH = "https://graph.microsoft.com/v1.0"
GRAPH_APP = "00000003-0000-0000-c000-000000000000"
USER_READ = "e1fe6dd8-ba31-4d61-89e7-88639da4683d"
yaml = YAML()
yaml.preserve_quotes = True
yaml.width = 4096


def require(condition, message):
    if not condition:
        raise ValueError(message)


def run(*args, stdin=None):
    result = subprocess.run(args, input=stdin, text=True, capture_output=True)
    require(result.returncode == 0, f"{args[0]} {args[1]} failed (exit {result.returncode})")
    return result.stdout.strip()


def graph(token, path, method="GET", body=None):
    require(path.startswith("/") and not path.startswith("//"), "Invalid Graph path")
    request = Request(GRAPH + path, method=method, headers={
        "Authorization": "Bearer " + token,
        "Content-Type": "application/json",
    }, data=json.dumps(body).encode() if body is not None else None)
    for attempt in range(5):
        try:
            with urlopen(request, timeout=30) as response:
                return json.loads(response.read() or b"{}")
        except HTTPError as error:
            if error.code == 429 or (method == "GET" and error.code in (502, 503, 504)):
                time.sleep(min(30, int(error.headers.get("Retry-After", 2 ** attempt))))
                continue
            code = json.loads(error.read() or b"{}").get("error", {}).get("code", "")
            raise RuntimeError(f"Graph {method} {path.split('?')[0]} HTTP {error.code} {code}") from None
    raise RuntimeError("Graph retry limit reached")


def guid(value):
    return str(UUID(value))


def lookup(token, collection, expression):
    result = graph(token, f"/{collection}?$filter={expression}&$select=id,appId")
    require(len(result["value"]) <= 1 and "@odata.nextLink" not in result,
            "Ambiguous directory objects. Reconcile in Entra before retrying.")
    return next(iter(result["value"]), None)


def read_app(token, object_id):
    fields = ("id,appId,displayName,signInAudience,web,spa,publicClient,identifierUris,"
              "api,appRoles,optionalClaims,requiredResourceAccess,passwordCredentials")
    return graph(token, f"/applications/{guid(object_id)}?$select={fields}")


def settings(app, host, adopting, tenant):
    # Stable IDs keep role assignments and consent intact across Plan and Apply.
    namespace = UUID(tenant)
    client = app.get("appId", "<clientId>")
    base = "https://" + host
    web = app.get("web", {})
    redirects = [base + "/authorization-redirect", base + "/signout-callback-oidc"]
    existing = web.get("redirectUris", [])
    require(not app.get("spa", {}).get("redirectUris") and
            not app.get("publicClient", {}).get("redirectUris"), "Use a dedicated Web registration")
    require(all(url.startswith("https://") and url.endswith(("/authorization-redirect",
                "/signout-callback-oidc")) and "localhost" not in url for url in existing),
            "Review shared or local redirects before adoption")
    if adopting:
        require(set(existing) <= set(redirects), "Review existing callbacks before adoption")
    target = {
        "signInAudience": "AzureADMultipleOrgs",
        "identifierUris": ["api://" + client],
        "web": {"redirectUris": sorted(set(existing + redirects)),
                "implicitGrantSettings": {"enableAccessTokenIssuance": False,
                                          "enableIdTokenIssuance": False}},
    }
    require(set(app.get("identifierUris", [])) <= set(target["identifierUris"]),
            "Review existing API identifiers before proceeding")
    changes = {}
    for key in ("signInAudience", "identifierUris"):
        if app.get(key) != target[key]:
            changes[key] = target[key]
    if sorted(existing) != target["web"]["redirectUris"] or any(
            web.get("implicitGrantSettings", {}).values()):
        changes["web"] = target["web"]

    roles = list(app.get("appRoles", []))
    for value in ("User", "Admin"):
        role = next((item for item in roles if item["value"] == value), None)
        if role:
            require(role["isEnabled"] and "User" in role["allowedMemberTypes"],
                    f"Review conflicting role {value}")
        else:
            roles.append({"id": str(uuid5(namespace, "FluxPay/role/" + value)), "value": value, "displayName": value,
                          "description": f"FluxPay {value} role", "isEnabled": True,
                          "allowedMemberTypes": ["User"]})
    if roles != app.get("appRoles", []):
        changes["appRoles"] = roles

    scopes = list(app.get("api", {}).get("oauth2PermissionScopes", []))
    scope = next((s for s in scopes if s["value"] == "FluxPayAuth.All"), None)
    if scope:
        require(scope["isEnabled"] and scope["type"] == "User", "Review conflicting API scope")
    else:
        scopes.append({"id": str(uuid5(namespace, "FluxPay/scope/FluxPayAuth.All")), "value": "FluxPayAuth.All", "type": "User",
                       "isEnabled": True, "adminConsentDisplayName": "Access FluxPay",
                       "adminConsentDescription": "Access FluxPay on behalf of signed-in users.",
                       "userConsentDisplayName": "Access FluxPay",
                       "userConsentDescription": "Access FluxPay on your behalf."})
        changes["api"] = {"oauth2PermissionScopes": scopes}

    claims = app.get("optionalClaims") or {}
    if not any(c["name"] == "sid" for c in claims.get("idToken", [])):
        changes["optionalClaims"] = {**claims, "idToken": [
            *claims.get("idToken", []), {"name": "sid", "essential": False}]}

    resources = app.get("requiredResourceAccess", [])
    ms = next((r for r in resources if r["resourceAppId"] == GRAPH_APP), None)
    permission = {"id": USER_READ, "type": "Scope"}
    if not ms or permission not in ms["resourceAccess"]:
        updated = [r for r in resources if r != ms]
        updated.append({"resourceAppId": GRAPH_APP,
                        "resourceAccess": (ms["resourceAccess"] if ms else []) + [permission]})
        changes["requiredResourceAccess"] = updated
    return changes


def values(tenant, client, host):
    issuer = f"https://login.microsoftonline.com/{tenant}"
    common = {"AzureAd__TenantId": tenant, "AzureAd__ClientId": client}
    for service in ("authorization", "sender", "consumer"):
        path = OVERLAY / f"values-{service}.yaml"
        document = yaml.load(path)
        desired = {**common, "AzureAd__Scopes": "FluxPayAuth.All"}
        if service == "authorization":
            desired.update({
                "AzureAd__Authority": issuer + "/v2.0/",
                "AzureAd__AzureAdTokenUrl": issuer + "/oauth2/v2.0/token",
                "AzureAd__Scopes": f"api://{client}/FluxPayAuth.All openid offline_access",
                "AzureAd__CallbackPath": "/authorization-redirect",
                "AzureAd__RedirectUri": f"https://{host}/authorization-redirect",
            })
        diff = {key: value for key, value in desired.items() if document["env"].get(key) != value}
        if diff:
            document["env"].update(diff)
            yield path, document, diff


def encrypt(secret, recipient):
    document = {"apiVersion": "v1", "kind": "Secret", "type": "Opaque",
                "metadata": {"name": "entra-id-auth-secret", "namespace": "fluxpay-dev"},
                "stringData": {"ENTRA_ID_AUTH_SECRET": secret}}
    ciphertext = run("sops", "--encrypt", "--age", recipient, "--encrypted-regex",
                     "^(data|stringData)$", "--input-type", "yaml", "--output-type", "yaml",
                     "/dev/stdin", stdin=json.dumps(document))
    require("ENC[AES256_GCM," in ciphertext and secret not in ciphertext, "Encryption failed")
    SECRET.write_text(ciphertext + "\n")


def publish(operation):
    run("kubectl", "kustomize", str(OVERLAY))
    run("git", "switch", "-c", BRANCH)
    run("git", "add", "--", str(STATE), str(SECRET),
        *(str(OVERLAY / f"values-{s}.yaml") for s in ("authorization", "sender", "consumer")))
    run("git", "diff", "--cached", "--check")
    run("git", "-c", "user.name=FluxPay CI", "-c", "user.email=fluxpay-ci@users.noreply.github.com",
        "commit", "-m", f"Entra ID automation: {operation}")
    run("git", "push", "origin", "HEAD:refs/heads/" + BRANCH)
    print(run("gh", "pr", "create", "--repo", REPO, "--base", "master", "--head", BRANCH,
              "--title", f"FluxPay Entra ID: {operation}", "--body",
              "Review the tenant, Web redirects and encrypted Authorization credential before rollout."))


def reconcile():
    tenant = guid(run("az", "account", "show", "--query", "tenantId", "-o", "tsv"))
    operation = os.environ["OPERATION"]
    applying = os.environ["MODE"] == "apply"
    rules = yaml.load(Path(".sops.yaml"))["creation_rules"]
    require(len(rules) == 1, "Expected one GitOps SOPS rule for the overlay")
    recipient = rules[0].get("age", "")
    require(re.fullmatch("age1[a-z0-9]{58}", recipient), "Expected one public age recipient")
    host = yaml.load(OVERLAY / "values-authorization.yaml")["ingress"]["host"]
    require(re.fullmatch(r"(?:[a-z0-9][a-z0-9-]*\.)+[a-z]{2,63}", host)
            and not host.endswith(".localhost"), "Expected a public ingress hostname")
    require(not run("git", "ls-remote", "--heads", "origin", BRANCH),
            "Review the pending automation branch and delete it after merge before retrying")
    state = json.loads(STATE.read_text()) if STATE.exists() else {}
    require(operation in ("Create", "Adopt", "Reconcile", "RotateSecret", "RetireSecret"),
            "Unknown operation")
    require(bool(state) == (operation not in ("Create", "Adopt")),
            "Choose Create or Adopt only for an unmanaged overlay")
    require(not state or state["tenantId"] == tenant, "State belongs to another tenant")
    require(operation == "Adopt" or (os.environ["APPLICATION_OBJECT_ID"] == "-"
            and os.environ["CREDENTIAL_KEY_ID"] == "-"), "Object and key inputs are for Adopt only")
    secret_file = yaml.load(SECRET)
    require(secret_file["metadata"]["name"] == "entra-id-auth-secret" and
            secret_file["metadata"]["namespace"] == "fluxpay-dev" and
            secret_file["stringData"]["ENTRA_ID_AUTH_SECRET"].startswith("ENC[") and
            "sops" in secret_file, "Review the existing encrypted Secret and release namespace")
    secret_hash = hashlib.sha256(SECRET.read_bytes()).hexdigest()
    if state:
        require(state["ciphertextHash"] == secret_hash, "Secret changed outside automation")

    token = run("az", "account", "get-access-token", "--resource",
                                    "https://graph.microsoft.com/", "--query", "accessToken", "-o", "tsv")
    if operation == "Create":
        require(not lookup(token, "applications", "displayName%20eq%20'FluxPayEntraID'"),
                "Existing FluxPayEntraID found. Review it and use Adopt.")
        app = {}
    else:
        app = read_app(token, state.get("applicationObjectId", os.environ["APPLICATION_OBJECT_ID"]))
        require(app["signInAudience"] == "AzureADMultipleOrgs", "Review registration audience")
    client = app.get("appId", "<clientId>")
    principal = lookup(token, "servicePrincipals", f"appId%20eq%20'{client}'") if app else None
    if state:
        require(client == state["clientId"] and principal and
                principal["id"] == state["servicePrincipalObjectId"], "Directory IDs changed")
    if operation == "Adopt":
        require(principal, "Adopt requires an existing home service principal")
        state = {"managedKeyId": guid(os.environ["CREDENTIAL_KEY_ID"])}
    credentials = {item["keyId"]: item["endDateTime"] for item in app.get("passwordCredentials", [])}
    previous = state.get("previousKeyId")
    if state:
        expiry = credentials.get(state["managedKeyId"])
        print("Managed key expiry:", expiry, "Previous key:", previous)
        if operation != "RotateSecret":
            require(expiry and datetime.fromisoformat(expiry.replace("Z", "+00:00")) >
                    datetime.now(timezone.utc), "Use RotateSecret for a missing or expired key")
    if operation == "RotateSecret":
        require(not previous, "Retire the previous key before another rotation")
    if operation == "RetireSecret":
        require(previous and previous != state["managedKeyId"], "No previous key to retire")
        guid(previous)

    changes = settings(app, host, operation == "Adopt", tenant)
    edits = list(values(tenant, client, host))
    if operation in ("RotateSecret", "RetireSecret"):
        require(not changes and not edits, "Reconcile unrelated changes first")
    print("Operation:", operation, "Tenant:", tenant, "Client:", client,
          "Enterprise application:", principal and principal["id"])
    print("Host:", host, "Existing callbacks:", app.get("web", {}).get("redirectUris", []))
    print("State changes:", operation in ("Create", "Adopt", "RotateSecret", "RetireSecret"))
    print("Graph changes:", json.dumps(changes, indent=2))
    for path, _, diff in edits:
        print(path, diff)
    print("Issue credential:", operation in ("Create", "RotateSecret"))
    print("Retire credential:", previous if operation == "RetireSecret" else None)
    plan = [operation, tenant, recipient, run("git", "rev-parse", "HEAD"), app, principal, state]
    fingerprint = hashlib.sha256(json.dumps(plan, sort_keys=True).encode()).hexdigest()
    if not applying:
        print(f"##vso[task.setvariable variable=fingerprint;isOutput=true]{fingerprint}")
        return
    require(os.environ["REVIEWED_PLAN"] == fingerprint, "Plan changed. Queue a new run.")
    run("kubectl", "kustomize", str(OVERLAY))
    if not app:
        app = graph(token, "/applications", "POST", {"displayName": "FluxPayEntraID",
                                              "signInAudience": "AzureADMultipleOrgs"})
        print("Created application object:", app["id"], flush=True)
        client = app["appId"]
        edits = list(values(tenant, client, host))
        changes = settings(app, host, False, tenant)
    path = "/applications/" + guid(app["id"])
    if changes:
        graph(token, path, "PATCH", changes)
    if not principal:
        principal = graph(token, "/servicePrincipals", "POST", {"appId": client})
    print("Enterprise application:", principal["id"], flush=True)
    for delay in (0, 2, 4, 8, 16):
        time.sleep(delay)
        current = read_app(token, app["id"])
        if not settings(current, host, False, tenant):
            break
    else:
        raise RuntimeError("Graph settings have not converged. Review before retrying.")
    for role in changes.get("appRoles", app.get("appRoles", [])):
        print("Role", role["value"], role["id"])
    for filename, document, _ in edits:
        yaml.dump(document, filename)
    for service in ("authorization", "sender", "consumer"):
        run("helm", "template", service, str(SOURCE / "charts" / service), "-f",
            str(OVERLAY / f"values-{service}.yaml"))
    run("kubectl", "kustomize", str(OVERLAY))
    if operation in ("Create", "RotateSecret"):
        issued = graph(token, path + "/addPassword", "POST", {"passwordCredential": {
            "displayName": "FluxPay-AzDO-" + os.environ["BUILD_BUILDID"],
            "endDateTime": (datetime.now(timezone.utc) + timedelta(days=180)).isoformat()}})
        print("Issued key ID:", issued["keyId"], flush=True)
        if state.get("managedKeyId") in credentials:
            state["previousKeyId"] = state["managedKeyId"]
        state["managedKeyId"] = issued["keyId"]
        try:
            encrypt(issued["secretText"], recipient)
        except Exception:
            graph(token, path + "/removePassword", "POST", {"keyId": issued["keyId"]})
            raise
    if operation == "RetireSecret":
        if previous in credentials:
            graph(token, path + "/removePassword", "POST", {"keyId": previous})
        del state["previousKeyId"]
    state.update(tenantId=tenant, applicationObjectId=app["id"], clientId=client,
                 servicePrincipalObjectId=principal["id"],
                 ciphertextHash=hashlib.sha256(SECRET.read_bytes()).hexdigest())
    STATE.write_text(json.dumps(state, sort_keys=True, indent=2) + "\n")
    if run("git", "status", "--porcelain", "--", str(OVERLAY)):
        try:
            publish(operation)
        except Exception:
            if operation in ("Create", "RotateSecret"):
                print("Check the remote branch before removing the issued key:", state["managedKeyId"])
            raise
    else:
        print("GitOps already up to date.")


def main():
    require(os.environ["MODE"] in ("plan", "apply"), "Unknown pipeline mode")
    require(os.environ["BUILD_SOURCEBRANCH"] == "refs/heads/develop", "Use develop")
    repository = os.environ["GITOPS_REPOSITORY"]
    require(repository.removesuffix(".git") == f"https://github.com/{REPO}",
            "Review the GitOps target before using a different repository")
    with tempfile.TemporaryDirectory() as directory:
        os.environ["GH_CONFIG_DIR"] = directory
        run("gh", "auth", "setup-git")
        run("git", "clone", "--depth", "1", "--branch", "master",
            repository, directory + "/gitops")
        os.chdir(directory + "/gitops")
        reconcile()


if __name__ == "__main__":
    try:
        main()
    except (ValueError, RuntimeError) as error:
        sys.exit(str(error))
