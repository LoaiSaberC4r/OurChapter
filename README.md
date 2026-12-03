# OurChapter technical foundation

OurChapter is a private collaborative couple memory platform. The Phase 0 solution contains a domain-neutral .NET 10 and C# 14 foundation for future product development.

## Solution layout

| Location | Purpose |
| --- | --- |
| `OurChapter.sln` | Product layers, reusable projects, and OurChapter unit, integration, and architecture tests |
| `BuildingBlock.sln` | Standalone reusable projects and their test suite |
| `src/OurChapter` | Product Domain, Application, Infrastructure, SQL Server persistence, and API composition root |
| `src/BuildingBlock` | Reusable CQRS and validation, results, specifications, persistence, transactions, auditing, soft delete, concurrency, caching, API middleware, logging, localization, and email delivery |
| `tests` | Product technical foundation, outbox integration, and dependency boundary checks |

Package versions are managed centrally in `Directory.Packages.props`. The SDK and local EF tool are selected by `global.json` and `.config/dotnet-tools.json`.

## Local configuration

Use a .NET 10 SDK and SQL Server. The checked-in connection uses Windows LocalDB with the logical database name `OurChapterDb`. Override it with `ConnectionStrings__Database` in the environment, `ConnectionStrings:Database` in development User Secrets for `OurChapter.Api`, or an ignored local `.env` file where supported. Use `.env.example` as the starting point for local settings. Supply passwords and connection credentials through local configuration or environment variables.

The optional Compose file provides SQL Server for local use. Set `MSSQL_SA_PASSWORD` in the local environment before starting that service and configure the application connection separately.

`DatabaseInitialization:ApplyMigrationsOnStartup` and `EmailOutbox:Enabled` are disabled in the shipped API settings. The generic outbox is the only application table in the initial migration. `QueueAsync` stages an email in the caller's context. The caller owns the commit or rollback and can persist the message in the same transaction as other changes. The worker uses the SMTP abstraction after commit and retains the existing claim, retry, and idempotency behavior.

## Build and test

Run from the solution directory.

```powershell
dotnet --info
dotnet tool restore
dotnet restore OurChapter.sln
dotnet build OurChapter.sln --configuration Release --no-restore
dotnet test OurChapter.sln --configuration Release --no-build

dotnet restore BuildingBlock.sln
dotnet build BuildingBlock.sln --configuration Release --no-restore
dotnet test BuildingBlock.sln --configuration Release --no-build
```

The BuildingBlock SQL Server integration category uses Docker and Testcontainers by default. For a dedicated test instance, set `BUILDINGBLOCK_SQLSERVER_CONNECTION_STRING` and `BUILDINGBLOCK_SQLSERVER_ALLOW_DATABASE_CREATE=true`. The fixture creates and removes an isolated database on that instance.

## Database and API

For local verification, point `ConnectionStrings__Database` at a fresh disposable SQL Server database before applying migrations.

```powershell
$apiProject = 'src/OurChapter/OurChapter.Api'
$sqlProject = 'src/OurChapter/OurChapter.Infrastructure.EntityFrameworkCore.SqlServer'
$efOptions = @('--project', $sqlProject, '--startup-project', $apiProject,
    '--context', 'OurChapterDbContext', '--configuration', 'Release', '--no-build')

dotnet tool run dotnet-ef migrations list --no-connect @efOptions
dotnet tool run dotnet-ef migrations has-pending-model-changes @efOptions
dotnet tool run dotnet-ef database update @efOptions
dotnet run --project $apiProject --configuration Release --no-build
```

Use the address printed by the API. `/health` checks SQL Server connectivity. OpenAPI is available at `/swagger/v1/swagger.json` with a browser UI at `/swagger`.
