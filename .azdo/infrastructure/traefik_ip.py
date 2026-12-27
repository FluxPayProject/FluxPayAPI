"""Read the public IPv4 address of the Traefik LoadBalancer in AKS."""

import ipaddress
import json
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
    with tempfile.TemporaryDirectory() as directory:
        kubeconfig = Path(directory) / "kubeconfig"
        env["KUBECONFIG"] = str(kubeconfig)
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
        )
        address = wait_for_traefik_ip(env)
        Path(env["TRAEFIK_TFVARS"]).write_text(
            json.dumps({"traefik_public_ip": address}) + "\n",
            encoding="utf-8",
        )


if __name__ == "__main__":
    main()
