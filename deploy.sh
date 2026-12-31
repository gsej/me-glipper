#!/usr/bin/env bash
# Redeploy me-glipper (the API and the frontend) to the M900 Proxmox LXC.
#
# Re-runs the Ansible playbook, which updates the box's clone to origin/master,
# rebuilds both images, restarts the containers, and waits for /api/healthz
# (port 5200) and the frontend (port 5201).
# Idempotent. The SQLite DB is on a separate mount and is not touched.
#
# Prerequisites:
# - The code must already be pushed to origin/master — the box builds from its
#   own clone, not this checkout.
# - KeePassXC unlocked: the API keys, the VAPID private key and the OIDC client
#   secret come from its Secret Service, and the SSH deploy key from its SSH agent. See "Secrets" in
#   README.md.
set -euo pipefail

if ! MEGLIPPER_API_KEYS="$(secret-tool lookup Title me-glipper.apikeys)" || [[ -z "$MEGLIPPER_API_KEYS" ]]; then
  echo "Couldn't read me-glipper.apikeys from KeePassXC: is it unlocked, and is the entry in the homelab group?" >&2
  exit 1
fi
export MEGLIPPER_API_KEYS

if ! MEGLIPPER_VAPID_PRIVATE_KEY="$(secret-tool lookup Title me-glipper.vapid.private)" || [[ -z "$MEGLIPPER_VAPID_PRIVATE_KEY" ]]; then
  echo "Couldn't read me-glipper.vapid.private from KeePassXC: is it unlocked, and is the entry in the homelab group?" >&2
  exit 1
fi
export MEGLIPPER_VAPID_PRIVATE_KEY

if ! MEGLIPPER_OIDC_CLIENT_SECRET="$(secret-tool lookup Title me-glipper.oidc.client-secret)" || [[ -z "$MEGLIPPER_OIDC_CLIENT_SECRET" ]]; then
  echo "Couldn't read me-glipper.oidc.client-secret from KeePassXC: is it unlocked, and is the entry in the homelab group?" >&2
  exit 1
fi
export MEGLIPPER_OIDC_CLIENT_SECRET

cd "$(dirname "$0")/ansible"
ansible-playbook -i m900-inventory.ini site.yml
