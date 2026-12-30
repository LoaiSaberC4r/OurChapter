# OurChapter backend

OurChapter is a private memory library and book studio for two partners. This repository contains a .NET 10 modular monolith, a separate durable worker, and automated tests. The backend is under development. Review the [implementation report](docs/development/Implementation-Progress.md) before using it with personal data.

## Start locally

1. Open `OurChapter.sln` in Visual Studio with the .NET 10 SDK. Select `OurChapter.Api` as the startup project.
2. Edit [src/OurChapter.Api/appsettings.json](src/OurChapter.Api/appsettings.json). Set `ConnectionStrings:Database` to your development SQL Server and catalog, configure `InitialAdmin:Email` and `InitialAdmin:Password` (at least 12 characters) for first-time administrator bootstrap, fill in `Security:SigningKey` with a stable Base64 key of at least 32 random bytes, and set `Storage:Root` and `Keys:Path` to writable private directories outside `wwwroot`.
3. Press F5 using the `OurChapter.Api` profile. When `DatabaseInitialization:ApplyMigrationsOnStartup` and `DatabaseInitialization:ApplySeedingOnStartup` are `true`, the API automatically applies pending EF Core migrations and seeds the initial SuperAdmin (14 permissions) and starter catalog (48 records, including 20 bilingual default categories with embedded artwork) before background workers start. You can also run migrations manually in Package Manager Console (`Update-Database` against `OurChapter.Infrastructure`) when `ApplyMigrationsOnStartup` is `false`.
4. The embedded worker runs inside the API. Check [readiness](http://localhost:5188/health/ready), [Swagger UI](http://localhost:5188/swagger), and [OpenAPI](http://localhost:5188/openapi/v1.json).

Keep your configured secrets out of commits (`InitialAdmin:Email` and `InitialAdmin:Password` must remain empty in source control). The file is tracked and copied to build and publish output. Review it before sharing any artifact. Reuse existing keys and private storage. The [runbook](docs/development/Runbook.md#native-hosts) covers automatic database initialization switches, SQL Express setup, CLI equivalents, standalone worker mode, optional Compose, and SMTP.

Email delivery can be configured through `EmailOutbox` and `Smtp`; use a disposable local SMTP sink for testing. Manual SQL permission grants and `scripts/studio-catalog.sql` are no longer required for standard deployments when automatic seeding is enabled, though both remain supported when automatic initialization is disabled.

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
