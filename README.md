# OurChapter backend

OurChapter is a private memory library and book studio for two partners. This repository contains a .NET 10 modular monolith, a separate durable worker, and automated tests. The backend is under development. Review the [implementation report](docs/development/Implementation-Progress.md) before using it with personal data.

## Start locally

Use the .NET 10 SDK, PowerShell 7.4+ for setup and a development SQL Server. From the backend root, restore tools and packages. On a **fresh installation only**, create your private file once.

```powershell
dotnet tool restore
dotnet restore OurChapter.sln
pwsh -NoProfile -File scripts/setup-development.ps1 -New
```

Set `ConnectionStrings:Database` in **`appsettings.Development.local.json` next to `OurChapter.sln`**. The setup script generates a persistent signing key and private paths. See the [sanitized example](appsettings.Development.local.example.json) and [runbook](docs/development/Runbook.md#native-hosts) for SQL Express, migration from a previous installation, optional Compose, mail and worker modes. Reuse existing credentials, storage and keys.

```powershell
dotnet build OurChapter.sln -c Release --no-restore
dotnet ef dbcontext info --project src/OurChapter.Infrastructure --startup-project src/OurChapter.Api --configuration Release --no-build -- --environment Development
# Check the server and catalog before updating your development database.
dotnet ef database update --project src/OurChapter.Infrastructure --startup-project src/OurChapter.Api --configuration Release --no-build -- --environment Development
dotnet run --project src/OurChapter.Api -c Release --no-build --launch-profile OurChapter.Api
```

For Visual Studio F5, select only `OurChapter.Api` as the startup project and use its project profile. The API runs the embedded worker by default. Check [readiness](http://localhost:5188/health/ready) and [Development OpenAPI](http://localhost:5188/openapi/v1.json). No host applies migrations on startup.

Email delivery defaults to off. Configure a safe SMTP sink to verify a disposable account. An operator must grant a verified account the `catalog.manage` permission and publish an approved category before space creation. See the [backend candidate report](docs/development/OC-MASTER-004.md), [full verification runbook](docs/development/Runbook.md#full-backend-verification) and [integration guide](docs/api/Frontend-Integration.md).

## Project map

| Project | Responsibility |
|---|---|
| src/OurChapter.Domain | Invariants, aggregates, calendar dates, canvas and lifecycle transitions |
| src/OurChapter.Application | Use cases, validators, query projections, authorization and service contracts |
| src/OurChapter.Infrastructure | EF Core, SQL Server migrations, Identity, private objects, notifications and export processing |
| src/OurChapter.Api | REST v1, authentication, authorization, SignalR, OpenAPI and health |
| src/OurChapter.Worker | Leased jobs, delivery and housekeeping |
| tests/OurChapter.* | Domain, application, architecture and integration suites |

OurChapter.sln is the product solution. The original reusable library and its separate solution remain in src/BuildingBlock. They are outside the product build and runtime.

## References

- [System design and domain model](docs/architecture/System.md)
- [Architecture decisions](docs/adr/001-Backend.md)
- [Database and migrations](docs/database/Schema.md)
- [API reference](docs/api/README.md) and [OpenAPI JSON](docs/api/openapi-v1.json)
- [Security and restore precautions](docs/architecture/Security.md)
- [Missing requirements and decisions](docs/business/Decisions.md)
- [Traceability and validation](docs/development/Implementation-Progress.md)
