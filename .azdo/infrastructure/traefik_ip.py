"""Read the public IPv4 address of the Traefik LoadBalancer in AKS."""

import ipaddress
import os
import subprocess
import tempfile
from pathlib import Path


def wait_for_traefik_ip(env):
    kubectl = ["kubectl", "-n", "traefik"]
    subprocess.run(
        [*kubectl, "wait", "--for=create", "service/traefik", "--timeout=5m"],
        env=env,
        check=True,
    )
    subprocess.run(
        [
            *kubectl,
            "wait",
            "--for=jsonpath={.status.loadBalancer.ingress[0].ip}",
            "service/traefik",
            "--timeout=5m",
        ],
        env=env,
        check=True,
    )
    ingress = subprocess.check_output(
        [
            *kubectl,
            "get",
            "service/traefik",
            "-o",
            "jsonpath={.status.loadBalancer.ingress[0].ip}",
        ],
        env=env,
        text=True,
    ).strip()
    address = ipaddress.IPv4Address(ingress)
    if not address.is_global or address.is_multicast:
        raise SystemExit(
            f"Traefik LoadBalancer IP is not a public IPv4 address: {address}"
        )
    print(f"Traefik public IPv4: {address}")
    return str(address)


def main():
    env = os.environ.copy()
    cluster = env["AKS_CLUSTER_NAME"]
    KUBE_LOGIN_SUCCESS = True
    with tempfile.TemporaryDirectory() as directory:
        kubeconfig = Path(directory) / "kubeconfig"
        env["KUBECONFIG"] = str(kubeconfig)
        try:
            subprocess.run(
                [
                    "az",
                    "aks",
                    "get-credentials",
                    "--only-show-errors",
                    "--resource-group",
                    env["AKS_RESOURCE_GROUP"],
                    "--name",
                    cluster,
                    "--file",
                    str(kubeconfig),
                    "--context",
                    cluster,
                ],
                env=env,
                check=True,
                text=True,
                capture_output=True,
            )
        except subprocess.CalledProcessError as error:
            print(f"Command failed: {error}")
            if error.stderr:
                print(error.stderr)
                print(
                    "[WARNING] Continuing with fallback Cloudflare IP address: 200.120.50.11, which is defined in Terraform variables.tf."
                )
                # Continue with a fallback:
            KUBE_LOGIN_SUCCESS = False
        if KUBE_LOGIN_SUCCESS:
            address = wait_for_traefik_ip(env)
            print(f"##vso[task.setvariable variable=TF_VAR_traefik_public_ip]{address}")


if __name__ == "__main__":
    main()
