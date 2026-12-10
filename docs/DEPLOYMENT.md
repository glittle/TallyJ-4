# Deployment guide

This is the canonical deployment document for the current repository.

## Supported deployment shape

TallyJ 4 is deployed as two pieces:

1. SQL Server database (installed or hosted on its own; Windows or Linux)
2. ASP.NET Core backend — it serves both the API and the compiled frontend static files

Hosted UAT runs on Azure App Service (Linux), web app `tallyj4-uat` in resource group `TallyJ3`, at https://uat.v4.tallyj.com. The Azure DevOps pipelines deploy that site. They deploy UAT only.

Self-hosting the same published process is still supported: Windows IIS (`backend/web.config`) or Linux behind nginx or Apache. See `DEPLOYING_LOCALLY.md`. This repository does not ship container images or compose files.

## Pre-deployment checklist

### Backend

- `dotnet build` passes for `backend/Backend.csproj`
- database migrations are reviewed and ready to apply
- production secrets are stored outside source control
- CORS and frontend base URL are configured for the target domain
- optional integrations are configured only if needed

### Frontend

- `npm run check` passes
- `npm run test:run` passes
- production environment variables are set
- the built app points at the production backend URL

### Infrastructure

- SQL Server is reachable from the backend
- TLS termination is in place
- logs are collected
- database backup and restore procedures are tested

## Required backend configuration

The backend reads standard ASP.NET Core configuration sources. At minimum, set:

- `ConnectionStrings__TallyJ4`
- `Jwt__Key`
- `Jwt__Issuer`
- `Jwt__Audience`
- `ClientEnv__frontendUrl` (public SPA origin used in emails, OAuth redirects, and CORS)
- `ClientEnv__env` (Sentry/client environment advertised at `/clientEnv.json`. Set **`uat`** on UAT and **`production`** on production. If this is unset or still `development` outside Development/Testing, the host infers `uat` when `ClientEnv__frontendUrl` is `https://uat.v4.tallyj.com`, otherwise `production`. Local Development/Testing keep `development`.)

Common optional settings:

- `Google__ClientId`
- `Google__ClientSecret`
- `Email__*`
- `Twilio__*` (optional `Twilio__StatusCallbackUrl` is the full public `POST /api/Public/smsStatus` URL Twilio should call; otherwise `ClientEnv:apiUrl` or `ClientEnv:frontendUrl` plus that path)
- `GreenApi__*`
- `Telegram__*`
- `SuperAdmin__Emails`
- `Turnstile__SiteKey` and `Turnstile__SecretKey` (both required to turn Cloudflare Turnstile on; see below)
- `Turnstile__FailOpenWhenUnreachable` (optional, default true; see below)

Prefer environment variables, secret stores, or deployment-platform secret management.

## Cloudflare Turnstile

Turnstile is the bot check on anonymous requests that send a message or create a row: voter code request (email, SMS, voice, WhatsApp), forgot-password, guest teller join, open registration, invite registration, and the password-reset form. Officer login, ballot entry, and the online ballot page are not checked.

The check runs on the server. The browser token is sent in the `CF-Turnstile-Response` header. The API posts it, the secret, and the visitor IP to `https://challenges.cloudflare.com/turnstile/v0/siteverify`. A missing token or a rejected token refuses the request with `auth.errors.turnstileFailed`, writes a `TurnstileRejected` audit row, and does not send or write. The audit row does not store the token.

`Turnstile:FailOpenWhenUnreachable` defaults to true. A timeout, a network error, or an HTTP 5xx from siteverify then allows the request, logs a warning, and writes a `TurnstileBypassed` audit row. Set it to false to refuse those requests as well. An HTTP 4xx, or a body that cannot be read, still refuses the request. Glen will confirm the default.

When either key is missing, Turnstile is off: the widget is not rendered and the check is skipped. Startup logs one line: `Turnstile is on. If siteverify cannot be reached, the request is allowed.` when the flag is true, `Turnstile is on. If siteverify cannot be reached, the request is refused.` when it is false, or `Turnstile is off: Turnstile:SiteKey and Turnstile:SecretKey must both be set. The widget is not rendered and checks are skipped.`

The SPA reads `turnstile.enabled` and `turnstile.siteKey` from `GET /api/auth/sign-in-capabilities`. The secret is never sent to the browser.

### Keys

Set both values in the same place as the other secrets. Later files override earlier ones. The repo `appsettings.json` leaves them empty, which keeps Turnstile off.

- `C:\AppSettings\TallyJ4.json`
- `C:\AppSettings\TallyJ4.{SiteType}.json` (for example `TallyJ4.Production.json`)
- the file named by `TALLYJ_CONFIG_PATH`
- environment variables `Turnstile__SiteKey`, `Turnstile__SecretKey`, and `Turnstile__FailOpenWhenUnreachable`

```json
"Turnstile": {
  "SiteKey": "<site key from the widget>",
  "SecretKey": "<secret key from the widget>",
  "FailOpenWhenUnreachable": true
}
```

A value that is blank or starts with `<` does not count as configured.

### Create the widget

1. Log in to the Cloudflare dashboard and open the account (Turnstile is account-level).
2. Open **Turnstile** and choose **Add widget**.
3. Name it, for example `TallyJ`.
4. Set the widget mode to **Managed**. The pages use the managed widget in invisible-until-needed mode (`appearance: interaction-only`). It stays hidden unless Cloudflare asks the visitor to complete a check, and the page refreshes the token when it expires.
5. Add these hostnames, without `https://`:
   - `uat.v4.tallyj.com`
   - `v4.tallyj.com` (production)
6. Create the widget and copy the site key and the secret key into the settings above.
7. Restart the process and confirm the startup line says Turnstile is on.

Add `localhost` only when you want a real widget on the local dev server (`https://localhost:8095`). Cloudflare's dummy test keys work on any hostname and are not created in the dashboard. The always-pass pair is site key `1x00000000000000000000AA` and secret `1x0000000000000000000000000000000AA`. The always-fail pair is site key `2x00000000000000000000AB` and secret `2x0000000000000000000000000000000AA`. Do not use those secrets on a public host.

### Content-Security-Policy

The app does not send a Content-Security-Policy header. If the host or a copied sample does, allow `https://challenges.cloudflare.com` on `script-src`, `frame-src`, `child-src`, and `connect-src`. The sample in `docs/ADMIN_GUIDE.md` includes those origins. The Turnstile script is loaded only on the pages that show the widget, not from `index.html`.

## Required frontend configuration

At minimum, configure:

```env
VITE_API_URL=https://api.example.com
```

Optional variables such as `VITE_SENTRY_DSN` and analytics flags should be set only when those services are active.

## Backend deployment

### Publish

```bash
dotnet publish backend/Backend.csproj -c Release -o backend/publish
```

### Apply migrations

Run migrations against the production database before or during deployment:

```bash
dotnet ef database update --project backend/Backend.csproj
```

### Host behind a reverse proxy

The backend is a standard ASP.NET Core application and can be hosted behind IIS, nginx, or another reverse proxy. Windows IIS stays in-process (`backend/web.config`, `hostingModel="inprocess"`). Linux is the same published process on Azure App Service, or behind nginx or Apache. Hosted UAT uses Azure App Service. See [Hosted UAT](#hosted-uat-azure-app-service).

`ForwardedHeaders:TrustPlatformProxy` defaults to true. The app applies `X-Forwarded-For` and `X-Forwarded-Proto` from one hop only when the TCP peer is an infrastructure address: loopback (nginx or Apache on the same machine), RFC 1918, link-local `169.254.0.0/16` (Azure App Service's `169.254.129.1`, including the IPv4-mapped form), or IPv6 unique-local / link-local. A public client that connects directly is not a trusted proxy. IIS in-process (`hostingModel="inprocess"`) does not add `X-Forwarded-For`, so a browser cannot spoof the client IP used for rate limits and audit logs. Add a public load-balancer address under `ForwardedHeaders:KnownProxies` (an IP or a CIDR). Set `TrustPlatformProxy` to false to ignore the headers entirely. See `backend/appsettings.json`.

The important requirement is that the externally visible frontend origin and the backend CORS configuration agree.

## Frontend deployment

The backend serves the compiled frontend from `wwwroot` next to `Backend.dll`. That is the ASP.NET Core default web root (`UseStaticFiles` / `UseDefaultFiles` / `MapFallbackToFile`). Site type (Dev, UAT, or Prod) comes from the process command line and selects `appsettings.{SiteType}.json`. Static files always come from `wwwroot`. Each host gets its own publish directory.

### Build

```bash
cd frontend
npm ci

# Build (includes merging per-locale JSONs into bundled/ for production language support)
npm run build
```

### Copy assets into the backend publish output

After building, copy the contents of `frontend/dist/` into `wwwroot` inside the backend publish directory **before** deploying:

```bash
# From the repository root.
# UAT only — point the preview card at the UAT origin first.
# A production copy keeps https://v4.tallyj.com in index.html and skips this.
node frontend/scripts/set-og-origin.mjs https://uat.v4.tallyj.com frontend/dist/index.html

mkdir -p backend/publish/wwwroot
cp -a frontend/dist/. backend/publish/wwwroot/
```

Then deploy `backend/publish/` to the server. Hosted UAT does this inside the pipeline. See [Hosted UAT](#hosted-uat-azure-app-service).

### Social preview origin

`frontend/index.html` pins `og:url` and `og:image` at `https://v4.tallyj.com` (production). UAT is `https://uat.v4.tallyj.com`. Crawlers do not run JavaScript, so the origin is not chosen in the browser. A production publish of `frontend/dist` should keep those production URLs. The Azure frontend pipeline deploys only to UAT and, from the `frontend` directory, rewrites those URL attributes in `dist/index.html` before it zips the dist (`node scripts/set-og-origin.mjs`). The UAT deploy copies that dist into `wwwroot` of the combined site package. Do not deploy that UAT zip to production. See `frontend/README.md` (Social link previews) for how to refresh LinkedIn, Facebook, and X caches.

> **Why this matters:** if the frontend files are missing from `wwwroot/`, or are placed in a different directory, the backend will serve `index.html` as a fallback for all asset requests (`.js`, `.css`, etc.), which causes the application to fail silently in the browser.

## Hosted UAT (Azure App Service)

UAT is the Linux App Service web app `tallyj4-uat` in resource group `TallyJ3`, at https://uat.v4.tallyj.com. Zip deploy replaces the entire site, so each pipeline deploys one combined package: the backend publish output with the frontend `dist` contents in `wwwroot/`. The site keeps its own application settings. The startup command `dotnet Backend.dll` is already set on the app. The pipelines do not send app settings, configuration strings, a runtime stack, or a startup command.

Two pipelines, both push-to-`main` only (`pr: none`):

| Pipeline | Definition | Builds | Other half |
| --- | --- | --- | --- |
| `.azure/pipelines/azure-back-end-pipeline.yml` | 3 | `backend_pkg` (`Backend.zip`) | definition 4, artifact `frontend_pkgs` |
| `.azure/pipelines/azure-front-end-pipeline.yml` | 4 | `frontend_pkgs` (`frontend.zip` of `dist`) | definition 3, artifact `backend_pkg` |

The shared steps are `.azure/pipelines/templates/deploy-uat-appservice.yml`. The deploy stage runs on a Microsoft-hosted `ubuntu-24.04` agent, in environment `tallyj4-uat` (no VM resource), and deploys with `AzureWebApp@1` (`azureSubscription: azure-tallyj`, `appType: webAppLinux`, `deploymentMethod: zipDeploy`). Build stages stay on `windows-latest`. Tests are unchanged. The deploy job timeout is 90 minutes so the wait below still fits.

Both pipelines trigger on `version.json`, and a push often changes `backend/**` and `frontend/**` together, so one commit can start both runs. Each deploy has to ship **both new halves**. Taking the other pipeline's latest completed success would still be the previous commit, and the zip that lands last would leave one half stale.

At deploy time the job lists the other definition's recent builds on this branch (`GET .../_apis/build/builds`, `queryOrder=queueTimeDescending`, `$top=50`, `api-version=7.1`) and keeps the ones whose `sourceVersion` equals `Build.SourceVersion`. The list API returns `sourceVersion` on each build and does not filter by it. The call uses the job OAuth token `System.AccessToken`. That variable is secret, so the step maps it to `SYSTEM_ACCESSTOKEN`. Other predefined variables (`System.CollectionUri`, `System.TeamProjectId`, `Build.SourceVersion`, `Build.SourceBranch`) are already in the process environment. The token can read builds in this project (the project build service, or the collection build service if job authorization scope is the collection). `DownloadPipelineArtifact@2` uses the same token. A 401 or 403 fails the deploy.

If that run is queued (`notStarted`, `postponed`) or in progress and has not published its artifact, the deploy polls every 30 seconds for up to 40 minutes. As soon as the Artifacts API lists the artifact, the deploy downloads **that run** (`buildType: specific`, `buildVersionToDownload: specific`, `pipelineId` set to the build id) even while the run is still in progress. Waiting for the other run to finish would deadlock, because each deploy is part of the run the other side would be waiting on. The artifact is available once the build job publishes it.

If that run has already failed or been canceled, the wait times out, the succeeded run has no artifact, or the specific download does not leave the zip, the deploy logs a warning and downloads the latest successful run of that definition on `refs/heads/main`. Latest successful means a completed run whose result is `succeeded`. `allowFailedBuilds` and `allowPartiallySucceededBuilds` are false. A run whose build job published an artifact and whose deploy job then failed has result `failed`, so the other pipeline does not pick it up as the latest successful run. A push that only triggers one pipeline finds no sibling run and uses that latest successful artifact. If that artifact has never been published, the deploy stops and names the missing zip.

`lockBehavior: sequential` is set on the `DeployUat` stage. The deployment-job schema has no `lockBehavior` property; Azure DevOps accepts it on the stage or the pipeline. A stage with an id and `lockBehavior` creates a lock for that stage, and `sequential` queues later runs of **this** pipeline instead of the default `runLatest`, which cancels them. The lock does not span the two pipelines. An Exclusive Lock check on the environment would, and these pipelines do not add that check.

The frontend build rewrites Open Graph URLs in `dist/index.html` to `https://uat.v4.tallyj.com` before it zips `dist`. Do not reuse that zip for production.

Before zip deploy, the job records `data.startedAt` from `GET /api/Public/health`. After the zip is uploaded it polls until `GET /api/auth/sign-in-capabilities` is 200 and health is 200 with a **different** `startedAt` (5 minutes, every 5 seconds). `scripts/deployment/wait-for-warmup.py` does that. The deploy is not marked done while the new process is still starting. Zip deploy is already live, so this wait does not hold user traffic. The job does not send app settings, Always On, or a health-check path.

## Cold start after idle or deploy

On a cold start the process used to finish SQL migrate/seed and the startup webhook **before** it listened. Migrate waits on SQL (a paused or distant server can take a long time). The webhook uses `HttpClient`, whose default timeout is 100 seconds, and it was awaited on that same path. Until Kestrel listened, Azure App Service answered `/api/auth/sign-in-capabilities` with an empty HTTP 500. `/` and hashed assets could still look like 200 when the browser already had them. The same window happens when an IIS app pool starts after its idle timeout. Issue #452 saw that 500 for about 1–2 minutes after each UAT deploy.

The process now listens first. `DatabaseStartupService` migrates and seeds after that, then marks the process ready, then sends the startup webhook with a 5-second cap.

| Request while SQL startup is still running | Response |
| --- | --- |
| `GET /api/auth/sign-in-capabilities` | 200. The login page can load. |
| `GET /api/Public/health` | 503 with `data.status` `starting` and `data.startedAt`, or 200 with `data.status` `healthy` once migrate/seed has finished. |
| `GET /api/version` | 200. Product version, commit, build time, and build numbers. It does not wait on SQL. |
| Other `/api` and `/hubs` routes | 503, `Retry-After: 5`, body `Service is starting`. |
| Static files, `/`, and the SPA shell | Served. They do not need SQL. |

`GET /api/Public/health?waitSeconds=120` holds the call until ready, or until 120 seconds (the cap is 180), and only when the TCP peer is loopback. IIS warmup is that local call. A public caller, including App Service health check, is answered immediately so the query cannot pin a connection.

Health is excluded from HTTPS redirection so a probe that arrives as HTTP behind TLS termination is not turned into a redirect.

A failed migration does not stop the process. Health stays 503, database routes stay 503, and the deploy wait fails. The critical log line is `Database startup failed`.

### What Glen applies on the UAT App Service

These are portal settings on Linux web app `tallyj4-uat` (resource group `TallyJ3`). This repo does not set them. The deploy task must not write app settings: that can clear the startup command `dotnet Backend.dll`.

1. **Always On = On.** Configuration → General settings → Always On → On → Save. B1 supports Always On. This stops the worker unloading after about 20 minutes of idle, which is the idle half of the cold start. Health check pings are not a substitute.
2. **Health check path** `/api/Public/health` (no query string). Monitoring → Health check → Enable → Path `/api/Public/health` → Save. 200 means migrate/seed finished. 503 means the process is up and SQL startup is still running. With one instance, App Service still sends user traffic to that instance while it is unhealthy. The path is what makes a stuck migration visible and what keeps the probe off the login API.
3. Leave the startup command as `dotnet Backend.dll`. Do not add a deployment slot in this change. A slot with swap warmup would hide the post-deploy window from users. UAT does not have one, and this deploy does not create one.

### What Glen applies on IIS

`backend/web.config` (copied with the publish) requests `GET /api/Public/health?waitSeconds=120` after the worker starts. The app honors `waitSeconds` only for a loopback caller, which is how IIS sends that request. IIS only sends it when the feature and the pool are set. Those settings are in IIS Manager, not in the file, and the deploy does not change them. Apply them on each self-hosted Windows site **before** deploying a build that contains this `web.config`.

1. Server Manager → Add Roles and Features → Web Server (IIS) → Web Server → Application Development → **Application Initialization**. If this feature is missing, IIS can refuse the site with 500.19 naming `applicationInitialization`.
2. The site's application pool → Advanced Settings → **Start Mode** = `AlwaysRunning`. **Idle Time-out (minutes)** = `0`. **.NET CLR Version** = `No Managed Code` (this is unchanged).
3. The site (or application) → Advanced Settings → **Preload Enabled** = `True`.

Linux self-host (nginx or Apache in front of `dotnet Backend.dll`) does not unload the process when it is idle. Leave the process running under systemd or the same supervisor you already use. No extra idle-timeout setting.

### How to measure the cold start

Run this immediately after a restart. On UAT: portal → `tallyj4-uat` → Overview → Restart, then from a machine that can reach the site:

```bash
python3 scripts/deployment/wait-for-warmup.py --measure
```

The script prints seconds until `sign-in-capabilities` is 200 and until health is 200, plus how many capabilities samples were not 200. Override the host with `WARMUP_BASE_URL` if you are not measuring `https://uat.v4.tallyj.com`. Default budget is 300 seconds (`WARMUP_TIMEOUT_SECONDS`).

Before this change, capabilities stays an empty HTTP 500 for about 1–2 minutes and then becomes 200 at the same moment health does (the process was not listening). After it, capabilities should be 200 within a few seconds of the process accepting connections. Health stays 503 until migrate/seed finishes, then 200. `data.startedAt` changes on every process start. Compare that timestamp before and after the restart to be sure you measured the new process:

```bash
curl -sS https://uat.v4.tallyj.com/api/Public/health
```

A direct status check, without the script:

```bash
curl -sS -o /dev/null -w "capabilities %{http_code} %{time_total}s\n" \
  https://uat.v4.tallyj.com/api/auth/sign-in-capabilities
curl -sS -D - -o /dev/null -w "health %{http_code} %{time_total}s\n" \
  https://uat.v4.tallyj.com/api/Public/health
```

Repeat the pair every few seconds from the restart. Count how long capabilities stays 500. That count is the user-visible cold start.

## Smoke tests after deployment

### Backend

- Open Swagger at `/swagger`
- verify login via `POST /api/Auth/login`
- verify an authenticated request such as election listing

### Frontend

- load the landing page
- log in with a valid account
- open an election
- verify at least one CRUD workflow relevant to your deployment

## Operational notes

- `GET /api/Public/health` is the process health probe (200 when SQL startup has finished, 503 while it is still running). Swagger remains available in Development.
- `GET /api/version` names the running build: product version from `version.json`, plus commit, UTC build time, and backend/frontend build numbers from `build-info.json`. CI stamps that file from `Build.SourceVersion` and `Build.BuildNumber` before publish. An unstamped local run returns `unknown` for those fields. The response has no configuration or secrets. The sidebar shows that build time in local time. A date-only fallback (`version.json` `buildDate`) stays on that calendar day, so it does not shift to the previous evening west of UTC.
- Development seeding should remain disabled in production
- The frontend and backend share localization assets during development; production deployments should ensure the backend has access to the required locale files if server-side localization is used

## Keep this file current when

Update this document whenever any of the following changes:

- publish command or project names
- required environment variables
- CORS or frontend base URL behavior
- deployment topology (hosted UAT on Azure App Service, self-hosted IIS on Windows, or the published process behind nginx/Apache on Linux)
