# OurChapter backend

OurChapter is a private memory library and book studio for two partners. This repository contains a .NET 10 modular monolith, a separate durable worker, and automated tests. The backend is under development. Review the [implementation report](docs/development/Implementation-Progress.md) before using it with personal data.

## Start locally

1. Open `OurChapter.sln` in Visual Studio with the .NET 10 SDK. Select `OurChapter.Api` as the startup project.
2. Edit [src/OurChapter.Api/appsettings.json](src/OurChapter.Api/appsettings.json). Set `ConnectionStrings:Database` to your development SQL Server and catalog. Fill in `Security:SigningKey` with a stable Base64 key of at least 32 random bytes and set `Storage:Root` and `Keys:Path` to absolute, writable private directories.
3. In Package Manager Console, select `OurChapter.Infrastructure` as the default project. Check the target with `Get-DbContext -Context OurChapterDbContext`, then run `Update-Database`.
4. Press F5 using the `OurChapter.Api` profile. The embedded worker runs inside the API. Check [readiness](http://localhost:5188/health/ready) and [OpenAPI](http://localhost:5188/openapi/v1.json).

Keep your configured values out of commits. The file is tracked and copied to build and publish output. Review it before sharing any artifact. Reuse existing keys and private storage. The [runbook](docs/development/Runbook.md#native-hosts) includes a SQL Express example, CLI equivalents, standalone mode, optional Compose and SMTP.

Email delivery defaults to off. Use a local SMTP sink to verify disposable accounts. An operator must grant a verified account the `catalog.manage` permission and publish an approved category before space creation. No host applies migrations on startup.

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
