# Backend README

This guide covers the current local-development workflow for the TallyJ 4 backend.

## What lives here

The backend project is the ASP.NET Core API host in `backend/`. It references:

- `Backend.Tests/` for xUnit tests

All domain entities, enumerations, the EF Core `MainDbContext`, identity models (`AppUser`), and interfaces now live directly inside this project (under `Entities/`, `Enumerations/`, `Context/`, `Identity/`, and `Interfaces/`).

**Note for contributors / AI agents**: The large majority of controllers, DTOs (outside Auth), business services (~60 files), validators, and SignalR hubs live directly inside this `backend/` host project under `Controllers/`, `DTOs/`, `Services/`, `Validators/`, and `Hubs/`. See `AGENTS.md` ("Project layering reality") for the precise breakdown.

## Prerequisites

- .NET SDK 10
- SQL Server Express, SQL Server Developer Edition, or SQL Server on Linux

## Local database options

### Option 1: SQL Server Express

The default development configuration expects:

- Server: `localhost\SQLEXPRESS`
- Database: `TallyJ4Dev`

The default development connection string key is `ConnectionStrings:TallyJ4`.

### Option 2: Another SQL Server instance

SQL Server on Linux, or any other reachable SQL Server, uses the same key. Override `ConnectionStrings:TallyJ4` with user secrets or an environment variable so the host, database, and credentials match that server. Do not commit the password.

## Recommended configuration approach

Prefer user secrets or environment variables for anything sensitive.

```bash
cd backend
dotnet user-secrets init
dotnet user-secrets set "ConnectionStrings:TallyJ4" "Server=localhost\\SQLEXPRESS;Database=TallyJ4Dev;Trusted_Connection=True;TrustServerCertificate=True"
```

Optional providers such as Google sign-in, email, SMS, WhatsApp, Telegram, and social auth should also be configured through user secrets or environment variables rather than committed settings files.

The system will attempt to read 'c:\AppSettings\TallyJ4.json'. This should be separate from the repo location and will not be overwritten by updates.

## Start the backend

```bash
cd backend
dotnet restore
dotnet ef database update
dotnet run
```

To write the OpenAPI spec and exit (no database, no long-running server):

```bash
cd backend
dotnet run -- --exit-after-start
```

The `--` passes `--exit-after-start` to the app. That flag also skips SQL (`--skip-database` is implied). The process does not listen, so it can run while `dotnet watch` is already serving. `dotnet watch` never rewrites the OpenAPI spec — that happens only on a fresh start. The http launch profile sets `ASPNETCORE_ENVIRONMENT=Development`, which is required for the spec write.

Development URLs from `Properties/launchSettings.json`:

- `http://localhost:5016`
- `https://localhost:7262`

Swagger is available at:

- `http://localhost:5016/swagger`

## Development defaults

The checked-in development settings currently assume:

- `Database:SeedOnStartup = true`
- frontend base URL at `https://localhost:8095`
- localization resources loaded from `../frontend/src/locales`

That means a fresh local database is seeded automatically when the backend starts in the Development environment. The process listens before that finishes. `GET /api/Public/health` is 503 until migrate/seed is done, then 200. Sign-in capabilities answers 200 as soon as the process is listening.

## Seeded accounts

| Email                | Password       | Role   |
| -------------------- | -------------- | ------ |
| `admin@tallyj.test`  | `TestPass123!` | Admin  |
| `teller@tallyj.test` | `TestPass123!` | Teller |
| `voter@tallyj.test`  | `TestPass123!` | Voter  |

## Useful commands

### Build

```bash
cd backend
dotnet build
```

### Run tests

```bash
cd ..
dotnet test Backend.Tests/Backend.Tests.csproj
```

v3 vs v4 analysis comparison (issue #168): `dotnet test Backend.Tests/Backend.Tests.csproj --filter FullyQualifiedName~V3AnalysisComparison`. Fixture format and what to drop in: `docs/V3_ANALYSIS_COMPARISON.md`. Local InMemory/SQLite only — do not use Azure SQL.

## Validation workflow

Pull requests into `main` that change `backend/**`, `Backend.Tests/**`, `repo.sln`, `global.json`, `Directory.*` (for example `Directory.Build.props`), or `.github/workflows/backend-pr.yml` run the **Backend (build, tests)** check on `ubuntu-latest` and **Backend (build, tests, windows)** on `windows-latest`. The workflow is `.github/workflows/backend-pr.yml`. It uses the .NET SDK from `global.json` (**10.0.103**, `rollForward: latestFeature`) via `actions/setup-dotnet`, the same pin as `UseDotNet` `useGlobalJson: true` in `.azure/pipelines/azure-back-end-pipeline.yml`. `backend/Backend.csproj` and `Backend.Tests/Backend.Tests.csproj` target **net10.0**.

The Azure back-end pipeline is push-to-main only (`pr: none`). Its build and tests run on `windows-latest`; the UAT deploy job runs on `ubuntu-latest`. This pull-request check runs the same Release test pass on `ubuntu-latest` and `windows-latest`. Tests use SQLite (`Backend.Tests/IntegrationTests/CustomWebApplicationFactory.cs`) or EF Core InMemory (`Backend.Tests/UnitTests/ServiceTestBase.cs`), so SQL Server is not required.

From the repository root, that check runs:

```bash
dotnet restore repo.sln
dotnet build repo.sln --configuration Release --no-restore
dotnet test Backend.Tests/Backend.Tests.csproj --configuration Release --no-build --results-directory TestResults --logger "trx;LogFileName=backend-tests.trx" --logger "console;verbosity=normal"
```

Release builds keep the repo's current warning settings. NuGet packages are cached from `backend/Backend.csproj` and `Backend.Tests/Backend.Tests.csproj` (there is no `packages.lock.json`). A failed run uploads `TestResults/**/*.trx`. Reproduce the check locally with those commands and the SDK in `global.json`. No SQL Server, secrets, or extra environment variables are required.

### EF Core commands

```bash
cd backend
dotnet ef migrations list
```

```bash
cd backend
dotnet ef migrations add <MigrationName>
```

```bash
cd backend
dotnet ef database update
```

### Reset local database

Use the reset scripts under `backend/scripts/` when you need a clean local database.

## Routing notes

The backend uses controller-based routes. A few examples from the current codebase:

- `POST /api/Auth/login`
- `POST /api/Auth/registerAccount` (open email/password sign-up; the account starts restricted until a super admin approves it; email verification and the per-IP rate limit stay). Google sign-up is also restricted. A SuperAdmin one-time invite creates an approved account.
- `POST /api/superadmin/account-invites` (SuperAdmin; issues a one-time `/register?invite=` link)
- `POST /api/Auth/registerWithInvite` (anonymous; creates one local account, then the invite is dead)
- `GET /api/Elections/getElections`
- `POST /api/online-voting/requestCode`

Use Swagger for the current route list rather than older handwritten API summaries.

## Auth and claims note

JWT user IDs are stored in the `sub` claim. On .NET 10, code that reads the current user ID should check both `ClaimTypes.NameIdentifier` and `sub` (the exact pattern used throughout services and authorization handlers is `FindFirst(ClaimTypes.NameIdentifier)?.Value ?? FindFirst("sub")?.Value`). The authoritative dual-lookup examples and HttpContextAccessor usage live in `AGENTS.md`.

## Implementation patterns (quick reference)

- **Object mapping**: Custom `CopyMatchingPropertiesTo` / `CopyMatchingPropertiesToNew` in `Helpers/ObjectCopierExtensions.cs` (name-based, cached, transparent). Custom transformations (enum conversions, JSON, derived fields, ignore-nulls on updates) are implemented as explicit, readable helper methods in the services.
- **Validation**: FluentValidation `AbstractValidator<T>` implementations in `Validators/`. Auto-registered.
- **Services**: Most business logic lives in `Services/` (thin controllers delegate here). Update the manual DI lists in `Program.ServiceRegistration.cs` (`RegisterApplicationServices` etc.) when you add a service.
- Full agent-optimized guidance (layering, adding a feature end-to-end, SignalR groups, etc.) is in the root `AGENTS.md`.

## Troubleshooting

### NuGet restore fails with `Value cannot be null. (Parameter 'path1')`

Delete the `backend\obj` folder and rebuild:

```bat
rmdir /s /q backend\obj
dotnet build backend/Backend.csproj
```

This is a known issue with .NET 10 SDK tooling where stale NuGet cache state in `obj` causes restore failures.

### `dotnet ef` cannot connect to SQL Server

- Confirm the SQL Server instance is running
- Recheck `ConnectionStrings:TallyJ4`
- Verify you are using the Development environment when expecting seeded data

### Startup succeeds but the UI cannot log in

- Confirm the frontend is pointing at `http://localhost:5016`
- Confirm the seeded users exist in `TallyJ4Dev`
- Use Swagger to test `POST /api/Auth/login`

### Localization appears missing

- Confirm `frontend/src/locales/` exists
- Confirm `Localization:ResourcesPath` points to `../frontend/src/locales` in development (resolved from the content root). Publish copies that tree to `locales/<lang>/` beside the app and the loader uses that copy first. A missing folder is skipped.
