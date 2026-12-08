# Architecture

## Single backend host after domain consolidation

**Status:** active  
**Evidence:** confirmed  
**Source:** project agent notes (`AGENTS.md`); domain consolidation, May 2025  
**Revisit when:** a second C# application project is introduced, or domain is split out again

The previous `Backend.Domain` and `Backend.Application` projects were fully merged into the `backend/` host project. There is effectively one C# application project plus `Backend.Tests/` and the Vue SPA under `frontend/`.

**Reason:** agents and contributors kept assuming a multi-project layered layout that no longer exists. Feature work (controllers, services, DTOs, entities, validators, Mapster profiles, SignalR hubs, EF) almost always belongs in `backend/`. DI registration for new services goes in `backend/Program.ServiceRegistration.cs` (`ProgramServiceRegistration.RegisterApplicationServices`, `RegisterAuthServices`, `RegisterBackgroundServices`).

**Rejected alternative:** keep or reintroduce separate Domain/Application class libraries. Rejected for this codebase’s current size and ownership model — the split had become dead weight and produced duplicate or stale guidance.

## Published process, not container images

**Status:** active  
**Evidence:** confirmed (maintainer: the image and compose definitions were never tested)  
**Revisit when:** a container deployment is actually tested and adopted

The app is hosted as a published ASP.NET Core process, not as a container image. Hosted UAT is Linux Azure App Service (`dotnet Backend.dll` on `tallyj4-uat`). Self-hosting is Windows IIS (`backend/web.config`) or the same process on Linux behind nginx or Apache (`DEPLOYING_LOCALLY.md`). SQL Server is installed or reached as its own server. This repository does not include image or compose definitions.

**Rejected alternative:** keep those untested image and compose definitions, including an nginx config that existed only to serve the frontend image, as a starting point. Rejected — they were never tested, the backend image still targeted a legacy `TallyJ4` assembly name, and the supported IIS and Linux publish path does not use them.

## UAT zip deploy is one combined site

**Status:** active  
**Evidence:** confirmed  
**Source:** `.azure/pipelines/templates/deploy-uat-appservice.yml`; `scripts/deployment/select-sibling-run.py` (Builds List returns `sourceVersion` and does not filter on it)  
**Revisit when:** hosted UAT leaves `tallyj4-uat`, zip deploy stops replacing the whole site, or the pipelines start deploying production

Hosted UAT is the Linux App Service web app `tallyj4-uat` (resource group `TallyJ3`) at https://uat.v4.tallyj.com. The two Azure DevOps pipelines still build only their own half (backend definition 3 publishes `backend_pkg` / `Backend.zip`; frontend definition 4 publishes `frontend_pkgs` / `frontend.zip`). Each deploy puts the frontend dist inside the backend publish `wwwroot/` and zip-deploys that one package with `AzureWebApp@1`. The shared steps are `.azure/pipelines/templates/deploy-uat-appservice.yml`. The app's own settings stay on the site, including the startup command `dotnet Backend.dll`. These pipelines deploy UAT only. Self-hosting on IIS or Linux is unchanged.

A push can start both pipelines (shared `version.json` trigger, or both trees in one commit). Each deploy looks up the other definition's run for `Build.SourceVersion`. While that run is queued or in progress, it polls until the artifact exists (30 seconds, 40 minutes), then downloads that run by id. It does not wait for the other deploy to finish. If that run failed, timed out, or never published the artifact, it warns and uses the latest **succeeded** run on `main`. A run whose build published an artifact and whose deploy then failed is result `failed`, so it is not that latest success. `scripts/deployment/select-sibling-run.py` is the lookup. `lockBehavior: sequential` is on the `DeployUat` stage (the deployment-job schema has no such property). That lock queues later runs of the same pipeline. It does not span the two pipelines.

**Reason:** App Service zip deploy replaces the whole site. The IIS layout deployed the backend to the site and the frontend dist into that site's `wwwroot` as a second package. A second zip deploy would delete whichever half was not in the latest zip. The SPA is served from `wwwroot` next to `Backend.dll`. Pairing on the commit is required because `latestFromBranch` only sees a completed success, so overlapping deploys would each package the other half's previous artifact and the last upload would leave one half stale.

**Rejected alternative:** deploy each pipeline's zip on its own, as the IIS virtual-application deploy did. The later deploy would wipe the earlier one.

**Rejected alternative:** a third pipeline that only combines and deploys. Each existing pipeline already runs when its half changes, and either change has to publish a full site. The template is the shared part.

**Rejected alternative:** send app settings or `startUpCommand` from the deploy task. The site already has them. A deploy that rewrites them can clear the startup command or the host configuration.

**Rejected alternative:** an Exclusive Lock check on the `tallyj4-uat` environment. That check is created on the environment, and the pipeline token cannot manage environments. `lockBehavior` alone does not create a cross-pipeline lock.

**Rejected alternative:** wait until the other run's status is completed, then download it. Each deploy is part of the run the other side is waiting on, so both sides sit until the 40-minute timeout and then fall back to the previous success.

## SQL retries and single-query splitting

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #410  
**Revisit when:** the host stops using SQL Server, or startup migrations move out of the process

Every `UseSqlServer` registration calls `EnableRetryOnFailure` and `UseQuerySplittingBehavior(SingleQuery)`. Single query is what the app already did when the mode was unset. `SuperAdminService` is the query that calls `AsSplitQuery()`; that call still overrides the default. Setting the mode explicitly keeps that behavior and stops the EF warning that fires when the mode is unset.

Startup migrate and seed run inside `Database.CreateExecutionStrategy().ExecuteAsync`. The SQL Server strategy rejects a user transaction started outside that delegate, so each `BeginTransactionAsync` path runs inside the strategy as well. SQLite tests use a non-retrying strategy; the wrapper does not add retries there. That startup work runs in `DatabaseStartupService` after the process is listening. See the cold-start section below.

**Rejected alternative:** `QuerySplittingBehavior.SplitQuery` as the default. The rest of the queries were written as one round trip. Changing them was not required to silence the warning.

**Rejected alternative:** enable retries but leave `MigrateAsync` and `SeedAsync` outside the strategy. The migration's own transaction then fails the startup check.

## Controller registrations are resolved in CI

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #410 — `POST /api/report-exports/{electionGuid}` returned 500 because `IReportExportService` was not registered  
**Revisit when:** controllers stop being constructed from the application service collection

`IReportExportService` is registered with the other application services. A test builds that service collection and activates every controller, so a missing registration fails before deploy. PDF export uses iText's built-in Helvetica (`StandardFonts`). Excel export uses ClosedXML 0.105, which measures column widths with its embedded Carlito metric font when the host has no system font such as Microsoft Sans Serif. Neither path uses System.Drawing.

**Rejected alternative:** ship a Windows font or take a dependency on System.Drawing / libgdiplus. Both libraries already draw without them.

## Social preview URLs are static and pinned to production

**Status:** active  
**Evidence:** confirmed  
**Source:** production host in `ClientEnvResolver` tests (`https://v4.tallyj.com`); UAT host `https://uat.v4.tallyj.com`; `MapFallbackToFile` serves `index.html` for unknown routes  
**Revisit when:** v4 production moves off `v4.tallyj.com`, or UAT and production stop sharing one frontend build

Link previews (LinkedIn, Facebook, Slack, X) read `frontend/index.html`. They do not run the SPA. `/` is that file via static files; deep links are the same file via `MapFallbackToFile`, so the head does not vary by route. `og:url` and `og:image` are absolute `https://v4.tallyj.com` URLs in source. The Azure frontend pipeline rewrites that origin to the UAT host in `dist/index.html` before it publishes `frontend.zip`. The UAT deploy copies that dist into `wwwroot` of the combined App Service package.

The rewrite (`frontend/scripts/set-og-origin.mjs`) changes `og:url`, `og:image`, `twitter:url`, and `twitter:image` only when `new URL(content).origin` is exactly `https://v4.tallyj.com`. A second run whose tags are already the target origin leaves the file unchanged.

**Reason:** one Vite build is copied to UAT and production, and a relative image URL is not reliable for those crawlers. Pinning production means an unmodified `frontend/dist` is correct for production. UAT still previews, because the pipeline that actually deploys there substitutes the origin before packaging. Comparing parsed origins keeps a comment, a non-URL meta value, and a lookalike host (one that only begins with the production origin) out of the substitution. A substring check of the raw origin is the CodeQL incomplete-URL-sanitization finding.

**Rejected alternative:** set the tags from Vue after load. Crawlers would publish an empty card.

**Rejected alternative:** bake the UAT origin into source. Production shares would point crawlers at UAT.

**Rejected alternative:** replace every occurrence of the production origin string. That rewrites comments and lookalike hosts, and the presence check is a URL substring test.

## Cold start listens before SQL

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #452 (empty HTTP 500 on `/api/auth/sign-in-capabilities` for about 1–2 minutes after each UAT deploy, while `/` and static assets could still be 200)  
**Revisit when:** UAT leaves App Service, startup migrate moves out of the process, or a deployment slot takes traffic only after swap

The process accepts connections before SQL migrate/seed and before the startup webhook. `DatabaseStartupService` does that work after listen, then marks `StartupReadiness`. Until then, routes that need the database return 503 with `Retry-After: 5`. `GET /api/auth/sign-in-capabilities`, `GET /api/version`, and static files / the SPA shell do not wait. `GET /api/Public/health` is 503 with `data.startedAt` while SQL startup is running and 200 when it has finished. `waitSeconds` (capped at 180) holds that probe open only when the caller is loopback; IIS warmup uses it. A public caller is answered immediately. The health path is excluded from HTTPS redirection so a probe that arrives as HTTP is not a redirect. The startup webhook is sent only after ready, with a 5-second cap. `HttpClient`'s default timeout is 100 seconds, and that call used to run before `RunAsync`.

A failed migration leaves the process up and not ready (health stays 503). An exception that escapes `BackgroundService.ExecuteAsync` stops the host, which brings back the empty platform 500, so the failure is logged and swallowed.

The UAT deploy records `startedAt` before zip deploy and, after upload, waits until capabilities is 200 and health is 200 with a different `startedAt` (5 minutes). That keeps the pipeline from going green while the new process is still starting. Zip deploy is already live, so the wait does not hold user traffic. The pipeline does not write Always On or the health-check path.

**Reason:** the empty 500 was the platform, not the app's exception handler (that writes a problem+json body). The process was not listening yet. Sign-in capabilities does not need SQL, so the login page can load as soon as Kestrel is up. Keeping database routes at 503 avoids serving a half-migrated schema. Always On and the IIS idle timeout are what stop the idle unload; they are host settings and are not sent by the deploy task.

**Rejected alternative:** keep migrate, seed, and the webhook on the path before listen. That is the 1–2 minute empty 500.

**Rejected alternative:** send Always On or the health-check path from the Azure deploy task. A deploy that writes app settings can clear the startup command. Glen sets Always On and health check path `/api/Public/health` on `tallyj4-uat` in the portal. IIS Start Mode AlwaysRunning, idle timeout 0, and Preload Enabled are IIS Manager settings; `web.config` only names the warmup URL.

**Rejected alternative:** add a deployment slot and swap after warmup. That would hide the post-deploy window from users. UAT has no slot, and this change does not create one.

**Rejected alternative:** publish ReadyToRun from the Windows build agent. That image would be Windows, and UAT runs Linux.

## Build identity is a CI stamp, not version.json's date

**Status:** active  
**Evidence:** confirmed  
**Source:** issue #412 item 3  
**Revisit when:** the two Azure pipelines are replaced by one build, or the sidebar stops showing a build date

`GET /api/version` is anonymous and returns only the product version, commit, UTC build time, and the backend and frontend build numbers. It does not read configuration. The product version stays in `version.json`. Commit, build time, and build numbers come from `build-info.json`, which each pipeline stamps from `Build.SourceVersion` and `Build.BuildNumber` before it packages that half. A local run that was not stamped returns `unknown`.

The backend publish carries the backend stamp next to `Backend.dll`. The frontend stamp is also written to `frontend/public/build-info.json`, which lands in `wwwroot`. The API prefers the backend file and fills `frontendBuildNumber` from `wwwroot` when that copy has one. The two pipelines do not share a build number or a clock.

The sidebar formats that same `buildTime` in the viewer's local timezone. `version.json`'s `buildDate` is a calendar day (`2026-06-29`). `new Date("2026-06-29")` is UTC midnight, so timezones west of UTC showed June 28. A date-only value is formatted as that calendar day. When CI has stamped an instant, that instant is what the sidebar shows.

**Reason:** a deployed build has to be identifiable from outside without opening the app, including while SQL startup is still running. The hand-maintained date in `version.json` does not change when CI builds, and treating it as UTC midnight shifts the sidebar date.

**Rejected alternative:** return the configuration root from the version endpoint. That would publish secrets.

**Rejected alternative:** one build number for both halves. The backend and frontend pipelines each have their own `Build.BuildNumber`.

**Rejected alternative:** keep parsing `version.json`'s date as UTC midnight and only change the file in git when someone remembers to. The sidebar date would stay stale and would still shift west of UTC.

### Practical layout (where to look)

- **Data / persistence:** `backend/Context/MainDbContext.cs`, `Entities/`, `Enumerations/`, `Identity/`, `Interfaces/`
- **Auth:** `DTOs/Auth/`, `Services/Auth/`, related controllers and validators
- **Domain features:** `Controllers/`, `DTOs/`, `Services/`, `Validators/`, `Mappings/`, `Hubs/`
