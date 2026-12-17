#!/usr/bin/env bash
# Terraform plan for the M900 environment: selects the `m900` workspace (separate
# state under terraform.tfstate.d/m900/) and loads the M900 var file.
# Extra args pass through, e.g. ./plan-m900.sh -destroy
set -euo pipefail
cd "$(dirname "$0")"
# The Proxmox root@pam password comes from KeePassXC (Secret Service); it must
# be unlocked. See "Secrets" in ../README.md.
if ! TF_VAR_proxmox_password="$(secret-tool lookup Title proxmox-m900.root.password)" || [[ -z "$TF_VAR_proxmox_password" ]]; then
  echo "Couldn't read proxmox-m900.root.password from KeePassXC: is it unlocked, and is the entry in the homelab group?" >&2
  exit 1
fi
# Every repo's Terraform reads the password as proxmox_password.
export TF_VAR_proxmox_password
terraform workspace select m900 >/dev/null 2>&1 || terraform workspace new m900
terraform plan \
  -var-file=m900-terraform.tfvars \
  "$@"
