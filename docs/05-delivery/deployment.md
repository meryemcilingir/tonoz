# Deployment

How a released version runs on a server: the published container images, `deploy/compose.production.yml`, and the order of the steps. Local development uses the root `docker-compose.yml` instead (README, CLAUDE.md §8).

## 1. What runs

| Service | Image | Role |
|---|---|---|
| `postgres` | `postgres:18-alpine` | Database. Not published; reachable only on the stack's internal network. Creates the roles `hos_migrator`, `hos_app`, `hos_platform` on the first start (`deploy/postgres/init/01-roles.sh`, ADR-0012). |
| `migrator` | `ghcr.io/meryemcilingir/hos-api:<tag>` with command `migrate` | One-shot: applies every pending EF Core migration of every module as `hos_migrator`, logs `N migrations applied in total` and exits 0. Exits non-zero on any error. Running it again is a no-op (`0 migrations applied in total`). |
| `api` | `ghcr.io/meryemcilingir/hos-api:<tag>` | The API as `hos_app` / `hos_platform`. Starts only after `migrator` **completed successfully** (`depends_on: condition: service_completed_successfully`). Never migrates (`Database:MigrateOnStartup` is off outside Development) and never receives the migrator credential. |
| `web` | `ghcr.io/meryemcilingir/hos-web:<tag>` | nginx: the prerendered landing page at exactly `/` (task 2.13), the staff app on every other path (home `/command-center`), and `/api` + `/hubs` proxied to the API on the same origin. Starts when the API is healthy. Published on `WEB_PORT` (HTTP); TLS terminates in front of it. |

Images are built for `linux/amd64` and `linux/arm64` by `.github/workflows/images.yml` (tags `v*` and manual runs) and pushed to GitHub Container Registry with `GITHUB_TOKEN`. Image names use the internal code name, which does not change with the product name. Before pushing, the workflow starts the arm64 images under QEMU with this compose file and checks the migrator (twice), the API's readiness and a request through nginx.

The production configuration never enables the demo endpoints (`Demo:Enabled`, rule T6), the virtual clock (`seed-demo` process mode), startup migrations or the OpenAPI document; `ProductionComposeTests` (architecture tests) fails if the compose file does.

## 2. One-time server setup

1. Docker Engine with the Compose plugin (ARM64 or x86-64).
2. Copy the `deploy/` folder (at least `compose.production.yml` and `postgres/init/`) to the server.
3. `cp .env.production.example .env` in that folder and replace every `change-me` (`openssl rand -base64 32`; the JWT key needs at least 32 bytes). Set `HOS_IMAGE_TAG` to a released version. `.env` stays on the server only.
4. If the packages on ghcr.io are still private after the first push, make them public once (GitHub → Packages → `hos-api` / `hos-web` → Package settings → Change visibility); the server pulls without credentials.

## 3. Deploy order (every release)

All commands run in the `deploy/` folder on the server. `-f compose.production.yml --env-file .env` is abbreviated as `$C`:

```sh
C="-f compose.production.yml --env-file .env"
```

1. **Pull images** — set `HOS_IMAGE_TAG` in `.env` to the new version, then

   ```sh
   docker compose $C pull
   ```

2. **Run the migrator** — applies the new migrations and exits; a non-zero exit stops the deployment here (the old API keeps running on the old images).

   ```sh
   docker compose $C up -d postgres --wait
   docker compose $C run --rm migrator
   ```

3. **Start API and web** — `up` runs the migrator again first (a no-op now) and starts the API only after it exited 0, then the web container once the API is healthy.

   ```sh
   docker compose $C up -d --wait
   ```

4. **Health check**

   ```sh
   docker compose $C ps                                                    # api and web: healthy; migrator: exited (0)
   docker compose $C exec api wget -qO- http://127.0.0.1:8080/health/ready  # Healthy (Degraded = outbox lag, still serving)
   curl -fsS http://localhost:${WEB_PORT:-8080}/healthz                     # ok
   ```

Rollback: set `HOS_IMAGE_TAG` back and repeat steps 1, 3 and 4. Migrations are forward-only; a release whose migration cannot run on the previous version's code says so in the changelog.

## 4. Hosted demo (environment `Demo`)

The showcase site runs the same images with one override on top: `deploy/compose.demo.yml` sets the API's `ASPNETCORE_ENVIRONMENT` to `Demo`. That loads `appsettings.Demo.json` from the image — public sandboxes and the demo role switch on, sandboxes live 3 h, at most 50 at a time, at most 3 new per client IP and hour — and the API refuses to start in `Demo` without those limits. Production stays as above: any demo feature there stops the start-up. The virtual clock and the `seed-demo` process mode run only in Development. The staff app shows a permanent notice in Demo (sample data, resets, no real personal data).

### Demo templates

Sandboxes are cloned from two frozen template hotels, Aurora Boutique Hotel and Harbor City Hotel (ADR-0018). They are made in Development by the `seed-demo` process (virtual clock, 30 days played through the API) and exported as **`deploy/demo/demo-templates.json.gz`** — synthetic data only (`DemoTemplateSnapshotTests`), committed, **never part of an image** (it is outside the build contexts and the Images workflow searches the built images for it). In Demo, the one-shot **`template-seeder`** service (`dotnet HospitalityOS.Api.dll seed-templates`) loads it:

- runs only in the `Demo` environment (anywhere else the process does not start), after the migrator and before the API, with the app and platform roles only; the file is mounted read-only by `compose.demo.yml`;
- loads the templates that are not registered yet, exactly as they were frozen; a second run logs `0 demo templates loaded` and changes nothing;
- dates: the snapshot keeps its template day; **every sandbox moves all dates by today − template day** at the template's property (`DemoSandboxes.CreateAsync` → `TenantCloner`, also ISO dates inside text and JSON), so a sandbox made 90 days later still shows the seed day's picture on its own today (`DemoTemplateSnapshotTests`);
- after a migration that changes a cloned table, the snapshot no longer fits (the seeder exits with "made for another database schema"): run the manual workflow **Demo templates**, download the artifact `demo-templates` and commit it.

### Demo deploy order

```sh
C="-f compose.production.yml -f compose.demo.yml --env-file .env"
```

1. **Pull images** — `docker compose $C pull` (set `HOS_IMAGE_TAG` first; the snapshot comes with the `deploy/` folder of the same release).
2. **Run the migrator** — `docker compose $C up -d postgres --wait`, then `docker compose $C run --rm migrator`.
3. **Load the demo templates** — `docker compose $C run --rm template-seeder` (first deployment: `2 demo templates loaded`; later: `0 …`).
4. **Start API and web** — `docker compose $C up -d --wait` (runs migrator and seeder again first, both no-ops, and starts the API only after both exited 0).
5. **Health check** — as in §3, plus `curl -fsS http://localhost:${WEB_PORT:-8080}/api/deployment` → `{"demo":true}`.

## 5. Notes

- Migrations take EF Core's migration lock, so two migrator runs at the same time do not apply anything twice.
- The migrator needs only `ConnectionStrings__Migrations`; the API's connection strings and signing key are not in its environment.
- Observability: the production compose file exports no telemetry yet (`OTEL_EXPORTER_OTLP_ENDPOINT` unset); logs go to the container output (`docker compose $C logs api`).
