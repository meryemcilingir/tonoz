# Deployment

How a released version runs on a server: the published container images, `deploy/compose.production.yml`, and the order of the steps. Local development uses the root `docker-compose.yml` instead (README, CLAUDE.md §8).

## 1. What runs

| Service | Image | Role |
|---|---|---|
| `postgres` | `postgres:18-alpine` | Database. Not published; reachable only on the stack's internal network. Creates the roles `hos_migrator`, `hos_app`, `hos_platform` on the first start (`deploy/postgres/init/01-roles.sh`, ADR-0012). |
| `migrator` | `ghcr.io/meryemcilingir/hos-api:<tag>` with command `migrate` | One-shot: applies every pending EF Core migration of every module as `hos_migrator`, logs `N migrations applied in total` and exits 0. Exits non-zero on any error. Running it again is a no-op (`0 migrations applied in total`). |
| `api` | `ghcr.io/meryemcilingir/hos-api:<tag>` | The API as `hos_app` / `hos_platform`. Starts only after `migrator` **completed successfully** (`depends_on: condition: service_completed_successfully`). Never migrates (`Database:MigrateOnStartup` is off outside Development) and never receives the migrator credential. |
| `web` | `ghcr.io/meryemcilingir/hos-web:<tag>` | nginx: the prerendered landing page at exactly `/` (task 2.13), the staff app on every other path (home `/command-center`), and `/api` + `/hubs` proxied to the API on the same origin. Starts when the API is healthy. Published on `WEB_PORT` (HTTP); TLS terminates in front of it. Since task 3.2 also the **guest app** on its own server and port 8081 (`GUEST_WEB_PORT`, `deploy/nginx/guest.conf`, strict CSP, only `/api/guest` and `/hubs/guest` proxied); give it its own public origin and set `HOS_GUEST_APP_URL` to it. |

Images are built for `linux/amd64` and `linux/arm64` by `.github/workflows/images.yml` (tags `v*` and manual runs) and pushed to GitHub Container Registry with `GITHUB_TOKEN`. Image names use the internal code name, which does not change with the product name. Before pushing, the workflow starts the arm64 images under QEMU with this compose file and checks the migrator (twice), the API's readiness and a request through nginx.

The production configuration never enables the demo endpoints (`Demo:Enabled`, rule T6), the virtual clock (`seed-demo` process mode), startup migrations or the OpenAPI document; `ProductionComposeTests` (architecture tests) fails if the compose file does.

## 2. One-time server setup

1. Docker Engine with the Compose plugin (ARM64 or x86-64).
2. Copy the `deploy/` folder (at least `compose.production.yml` and `postgres/init/`) to the server.
3. `cp .env.production.example .env` in that folder and replace every `change-me` (`openssl rand -base64 32`; the JWT key needs at least 32 bytes). Set `HOS_IMAGE_TAG` to a released version and `HOS_GUEST_APP_URL` to the guest app's public URL (guest QR codes link to it, ADR-0022). Since task 3.8 also `HOS_STAFF_APP_URL` (the staff app's public URL; invitation and password reset links open it) and the SMTP settings `HOS_SMTP_HOST`, `HOS_SMTP_PORT`, `HOS_SMTP_SECURITY`, `HOS_SMTP_USER`, `HOS_SMTP_PASSWORD`, `HOS_SMTP_FROM` (ADR-0024; the API refuses to start in Production without a host). `.env` stays on the server only.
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

2a. **Rebuild the handover's open items** (owner, 2026-12-26; ADR-0031 amendment) — the shift handover lists open requests, orders, late charges and work orders from events; this one-shot step adds what was opened before its events were consumed and closes what was finished, from the owning modules' current state. It runs as the application role per property, with the API's environment, and exits 0 (1 when a property failed — run it again; it is idempotent, a second run changes nothing).

   ```sh
   docker compose $C run --rm --no-deps api rebuild-open-items
   ```

   Needed once for the release that brings it (v0.2) and harmless afterwards; Demo does not need it (its templates were played through the real endpoints, so their events built the list).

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

## 5. Landing page on GitHub Pages

The public site is split across two hosts:

| Host | What | Where it comes from |
|---|---|---|
| `tonoz.app` | The landing page only: static, prerendered, no API | GitHub Pages, workflow **Pages** |
| `demo.tonoz.app` | The hosted demo: web + API + PostgreSQL (§4), including the landing page at `/` inside the web image | The demo server (pending server capacity) |

The landing page is built twice from the same source. The web image uses `landing.settings.ts` (staff sign-in link to
`/login` on the same origin); the Pages build (`nx build landing --configuration=pages`) replaces it with
`landing.settings.pages.ts`: no staff sign-in link, because Pages has no staff app. The demo button says "Live demo
coming soon" in both until the demo server runs; then `demoUrl` becomes `${PRODUCT_DEMO_ORIGIN}/demo`
(`https://demo.tonoz.app/demo`) in both settings files, and the Pages file also gets
`staffSignInUrl: ${PRODUCT_DEMO_ORIGIN}/login`. The demo's entry is `/demo` because `/` on the demo server is the
landing page again.

**Workflow** (`.github/workflows/pages.yml`): on a push to `main` that changes the landing page (or by hand), it builds
the Pages configuration, runs `tools/landing/prepare-pages-site.mjs` — writes `CNAME` from `PRODUCT_SITE_URL`, removes
`index.csr.html`, and fails when the prerendered page, its canonical URL, `robots.txt`, `sitemap.xml`, the Open Graph
image, or any file the page and its stylesheets reference (fonts, screenshots, video, poster, captions) is missing —
and deploys with `actions/upload-pages-artifact` and `actions/deploy-pages`. Pull requests that change the workflow or
the script build and check without deploying.

**One-time setup** (repository owner, not automated):

1. Settings → Pages → Build and deployment → Source: **GitHub Actions**.
2. Settings → Pages → Custom domain: `tonoz.app` → Save; once the DNS check passes, tick **Enforce HTTPS**.
3. DNS at the registrar for `tonoz.app` (GitHub Pages apex addresses):
   - `A` `@` → `185.199.108.153`, `185.199.109.153`, `185.199.110.153`, `185.199.111.153`
   - `AAAA` `@` → `2606:50c0:8000::153`, `2606:50c0:8001::153`, `2606:50c0:8002::153`, `2606:50c0:8003::153`
   - `CNAME` `www` → `meryemcilingir.github.io` (GitHub redirects `www.tonoz.app` to `tonoz.app`)
   - no other `A`/`AAAA`/`ALIAS` record on `@` or `www` (remove registrar parking records)
4. Optional: verify the domain for the account (Settings of the GitHub account → Pages → Add a domain, a `TXT` record),
   so no other repository can claim it.
5. Run the **Pages** workflow by hand once (or push a landing change).

Later, `demo.tonoz.app` gets an `A`/`AAAA` record to the demo server; it does not touch the Pages records.

**Differences from the web image:** Pages sets its own response headers, so the nginx headers (CSP `frame-ancestors`,
`X-Frame-Options`, cache lifetimes) do not apply on `tonoz.app`; the page has no forms, cookies or scripts from other
origins. A path other than `/` and the site's files answers GitHub's 404 page.

## 6. Notes

- **Photo files (task 3.10, ADR-0029):** the API writes work order photos to the named volume `files` (`/var/lib/hos/files`, `Storage__Root`). Back it up together with the database — a photo row without its file shows as missing, a file without a row is never served. The image creates the directory owned by the app user, so a new volume inherits it; readiness (`/health/ready`, check `file-storage`) fails when the volume is not writable or the image library has no native assets for the platform. nginx allows request bodies up to 11 MB only on `/api/work-orders/{id}/photos`.
- **AI provider (task 3.6, ADR-0030):** nothing to set — the API translates guest requests with the simulated provider (no key, no external call). A real provider is opt-in: `Ai__Provider=Gemini` plus `Ai__Gemini__ApiKey` (and optionally `Ai__Gemini__Model`); the API does not start with Gemini and no key, and the Demo environment refuses any provider but the simulated one. The Gemini free tier is for synthetic data only (ADR-0009); real guests need a paid tier (Q12).
- **Photo deletion and retention (owner, 2026-12-26):** photos of work orders completed more than 12 months ago are deleted by a daily property job (file and row). Rotating the JWT signing key makes every signed photo link of the last ten minutes stop working (ADR-0029 §7).
- Migrations take EF Core's migration lock, so two migrator runs at the same time do not apply anything twice.
- The migrator needs only `ConnectionStrings__Migrations`; the API's connection strings and signing key are not in its environment.
- Observability: the production compose file exports no telemetry yet (`OTEL_EXPORTER_OTLP_ENDPOINT` unset); logs go to the container output (`docker compose $C logs api`).

**`rebuild-insights` (v0.4, by hand):** `dotnet HospitalityOS.Api.dll rebuild-insights` (or `Host:Mode=RebuildInsights`) rebuilds the Live Room Board of every property from the owning modules' state and exits (0 = every property rebuilt). Not part of the deploy order: run it after a restore or when the board looks wrong; running it again changes nothing.
