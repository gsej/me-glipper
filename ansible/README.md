# me-glipper deployment (Ansible)

Terraform (`../infra`) builds the LXC; this playbook configures it: installs
Docker, clones the repo, and builds/starts the API and the frontend from
`docker-compose.yml`.

## Structure

```
ansible/
├── ansible.cfg              # connects as root; no default inventory (pass -i)
├── m900-inventory.ini       # M900 container (.222)
├── requirements.yml        # community.docker collection
├── secrets/                # deploy_key.pub (the private key is in KeePassXC)
├── site.yml                # top-level playbook → runs the meglipper role
└── roles/meglipper/
    ├── defaults/main.yml   # repo URL, paths, initial admin user
    └── tasks/
        └── main.yml        # install Docker, clone, deliver .env, build + up
```

## One-time setup

Arch's `ansible` package bundles `community.docker`, so no galaxy step:

```sh
sudo pacman -Syu ansible
```

## Run it

The deployment target is M900, with its committed inventory file
(`m900-inventory.ini`) — the non-secret parallel to the per-env `tfvars`. No
inventory is auto-loaded, so pass it with `-i`. `../deploy.sh` runs the playbook
below for you.

```sh
cd ansible
ansible -i m900-inventory.ini meglipper -m ping     # connectivity check
ansible-playbook -i m900-inventory.ini site.yml
```

The playbook:
1. installs Docker,
2. clones the public `me-glipper` repo to `/opt/me-glipper` (it builds from the
   box's clone, so push to `origin/master` first),
3. writes `/opt/me-glipper-data/.env` with the API keys and the VAPID (Web Push)
   private key (both from KeePassXC, via `../deploy.sh`), the VAPID public key and
   the initial admin user (the DB is **not** copied — the app creates an empty one; restore real data via the API
   out-of-band),
4. builds and starts the API and the frontend, then waits for `/api/healthz`
   and the frontend to respond,
5. trims Docker's build cache to the most recently used 3 GB, so builds don't fill the
   disk.

On the LAN:
- API: `http://<container_ip>:5200`
- Frontend: `http://<container_ip>:5201` (nginx serving the built Angular app)

## Public exposure

Nothing on this box is exposed to the internet directly. The reverse proxy in
the `hosted-caddy` repo (LXC `.227`) serves `https://me-glipper.gsej.co.uk`: it
sends `/api/*` to port 5200 and everything else to port 5201, so the frontend
and the API share one origin. The frontend is built with an empty API URL, so it
calls `/api/...` on whichever site served it.

## Data & restore

The SQLite DB lives on a dedicated Terraform mount at
`/opt/me-glipper-data/database`, so it survives Docker container rebuilds, but not destroying or replacing the LXC. After first
deploy it's empty — restore a recent backup via the API restore endpoint.

## Secrets

The API keys, the OIDC client secret, the VAPID private key and the SSH deploy key come from KeePassXC; see
[Secrets](../README.md#secrets) in the top-level README. Run the playbook through
`../deploy.sh`, which reads the secrets and passes them in as `MEGLIPPER_*` variables;
the playbook stops with a clear message if one is missing. The `.env` task uses
`no_log`, so they never appear in the output.
