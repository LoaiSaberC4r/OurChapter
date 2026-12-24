# OurChapter backend

OurChapter is a private memory library and book studio for two partners. This repository contains a .NET 10 modular monolith, a separate durable worker, and automated tests. The backend is under development. Review the [implementation report](docs/development/Implementation-Progress.md) before using it with personal data.

## Start locally

See the [backend candidate report](docs/development/OC-MASTER-004.md), [full verification runbook](docs/development/Runbook.md#full-backend-verification) and [integration guide](docs/api/Frontend-Integration.md).

Use a .NET 10 SDK, SQL Server, Docker with Linux containers, and PowerShell 7. The SDK and EF CLI are pinned in global.json and dotnet-tools.json. From the root, run the following in a fresh shell for a disposable local database.

```powershell
dotnet tool restore
dotnet restore
dotnet build -c Release --no-restore
$env:MSSQL_SA_PASSWORD = [guid]::NewGuid().ToString("N") + 'zA3!'
$env:OC_SIGNING_KEY = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
docker compose up -d sqlserver scanner
$env:ConnectionStrings__Database = "Server=localhost,14333;Database=OurChapterDev;User Id=sa;Password=$env:MSSQL_SA_PASSWORD;Encrypt=Optional"
# Wait for SQL Server to accept connections before applying migrations.
dotnet tool run dotnet-ef database update --project src/OurChapter.Infrastructure --configuration Release --no-build
docker compose up -d --build api worker
Invoke-RestMethod http://localhost:5188/health/ready
```

Keep the two generated values in a private secret store if reusing the volumes. Generating a new password does not change an existing SQL volume. Compose binds HTTP and SQL to loopback. SQL authentication as sa and optional encryption are for this isolated development setup only. Use managed credentials, encrypted connections and HTTPS in any shared environment. No host applies migrations on startup.

The worker requires STARTTLS SMTP for account delivery. Set the SMTP variables and EMAIL_ENABLED in an ignored .env before launching it. Verification cannot be bypassed. An operator must grant a verified account the catalog.manage permission and publish at least one approved category before space creation. See [configuration and tests](docs/development/Runbook.md). Automated integration tests exercise the workflows without delivering mail.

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
