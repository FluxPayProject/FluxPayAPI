"""Install FluxCD and wait for the public IPv4 address of the Traefik LoadBalancer."""

import os
import subprocess
import tempfile
from pathlib import Path

from traefik_ip import wait_for_traefik_ip


def main():
    env = os.environ.copy()
    password = env.pop("ANSIBLE_VAULT_PASSWORD", "")
    if not password or password == "$(ANSIBLE_VAULT_PASSWORD)":
        raise SystemExit("Set ANSIBLE_VAULT_PASSWORD in FluxCD_Ansible_Vault")

    cluster = env["AKS_CLUSTER_NAME"]

    with tempfile.TemporaryDirectory() as directory:
        kubeconfig = Path(directory) / "kubeconfig"
        env["KUBECONFIG"] = str(kubeconfig)
        env["KUBE_CONTEXT"] = cluster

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
        # Ansible executes the vault password source and captures its stdout.
        # cat reads the password from the stdin pipe inherited from Ansible.
        subprocess.run(
            [
                "ansible-playbook",
                "install-fluxcd-operator.yml",
                "--vault-password-file",
                "/bin/cat",
                "--extra-vars",
                "@vault/aks.yml",
                "--extra-vars",
                "@vault/aks-vars.yml",
            ],
            env=env,
            input=password.encode("utf-8").strip(),
            check=True,
        )

        wait_for_traefik_ip(env)


if __name__ == "__main__":
    main()
