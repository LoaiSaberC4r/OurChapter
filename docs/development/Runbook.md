# Development and validation

## Native hosts

Open `OurChapter.sln` with the .NET 10 SDK. The API, Worker and EF Core share [src/OurChapter.Api/appsettings.json](../../src/OurChapter.Api/appsettings.json). Edit this one tracked file. The checked-in `appsettings.Development.json` only clears `Keys:CertificatePath` so Development hosts run without requiring a Production Data Protection `.pfx` file. No setup script, Docker, User Secrets setup or shell variables are needed for native development.

| Setting | Local value |
|---|---|
| `ConnectionStrings:Database` | An explicit server and catalog. For SQL Express with Windows authentication, the JSON string is `"Server=.\\SQLEXPRESS;Database=OurChapterDev;Integrated Security=True;Encrypt=Optional"`. Use optional encryption only on an isolated local machine. |
| `Security:SigningKey` | Reuse the existing Base64 key. On a new installation generate at least 32 random bytes once. For example, use a password manager to generate 48 random bytes in Base64. Keep the same key across restarts. |
| `Storage:Root` | Portable relative private path (`"App_Data/OurChapter/Media"`) resolved against `ContentRootPath`, or an explicit absolute private writable directory. |
| `Keys:Path` | Separate portable relative private key ring (`"App_Data/OurChapter/DataProtection"`) or an explicit absolute private writable directory. Preserve all existing keys. |

Keep storage and keys outside web roots and the repository. Do not commit your populated settings. Builds and publishes copy the file, including its values. Review staged changes and protect build output. Restart hosts after edits. The standard environment override syntax uses double underscores, for example `Worker__Mode`. Command-line settings have highest priority. The existing API User Secrets integration remains optional. Check for stale overrides if a process targets an unexpected server.

### Visual Studio and EF Core

Select `OurChapter.Api` as the startup project and `OurChapter.Infrastructure` as the Package Manager Console default project. The API project references the EF Core console tools. Check the selected server and database before applying changes.

```powershell
Get-DbContext -Context OurChapterDbContext
Update-Database
```

Use `Add-Migration NameOfChange` only when authoring an intentional schema change. Ordinary setup uses existing migrations. Press F5 with the `OurChapter.Api` launch profile. The API listens on HTTP 5188 and HTTPS 7188 and opens `/swagger` in Development. Check `/health/live`, `/health/ready`, `/swagger`, and Development `/openapi/v1.json`. When `DatabaseInitialization:ApplyMigrationsOnStartup` and/or `DatabaseInitialization:ApplySeedingOnStartup` are `true`, the API executes enabled migrations and seeding on startup under a SQL Server `sp_getapplock` lock before background workers start. The standalone worker (`OurChapter.Worker`) never runs automatic migrations or seeding.

The CLI equivalents from the solution root are

```powershell
dotnet tool restore
dotnet restore OurChapter.sln
dotnet build OurChapter.sln -c Release --no-restore
dotnet ef dbcontext info --project src/OurChapter.Infrastructure --startup-project src/OurChapter.Api --configuration Release --no-build
dotnet ef database update --project src/OurChapter.Infrastructure --startup-project src/OurChapter.Api --configuration Release --no-build
dotnet run --project src/OurChapter.Api -c Release --no-build --launch-profile OurChapter.Api
```

### Worker, delivery and media

The default `Worker:Mode` is `Embedded`. The API schedules jobs, mail and housekeeping. To use `Standalone`, change the shared value, restart the API and run `dotnet run --project src/OurChapter.Worker` in a second terminal. Only the Worker schedules work in this mode. `Disabled` turns off scheduling in both hosts. Use a single worker per database and keep the same storage and Data Protection keys across hosts.

Email defaults to off. For delivery set `EmailOutbox:Enabled` to `true` and fill in `Smtp:Host`, integer `Port`, `From`, `Security` (`StartTls` or `SslOnConnect`) and optional `User` and `Password`. Use a disposable sink for testing. `None` is allowed only on non-production loopback. Verification codes are never returned in HTTP or logs.

Set `PublicOrigin` to the canonical HTTP or HTTPS origin for QR and invitation links (`HTTPS` is required when `Hosting:RequireHttps` is `true`). Configure `Tools:FfmpegPath`, `Tools:FfprobePath` and `Tools:ChromiumPath` for media and rendering. FFmpeg and ffprobe default to PATH. Chromium requires a working sandbox. Upload validation does not provide antivirus coverage.

### Optional Compose

Compose mounts the same API settings file read-only into both hosts and keeps it out of the image layers. Set `ConnectionStrings:Database` to a connection reachable from the containers or supply `ConnectionStrings__Database` as an override. The bundled SQL service uses `sqlserver,1433` inside Compose and `127.0.0.1,14333` from Windows. Use the same catalog and credentials at both endpoints. Preserve `OurChapterDev` and the existing SQL password when reusing a development volume. Native connections are never rewritten.

Supply `MSSQL_SA_PASSWORD` to the SQL container through the invoking shell or CI. The application credentials still come from the configured connection string. The optional stack runs Standalone by default. `WORKER_MODE` selects the mode for both services. `Security__SigningKey`, `EmailOutbox__Enabled` and `Smtp__*` are optional overrides. Do not print expanded Compose settings.

```powershell
$env:COMPOSE_DISABLE_ENV_FILE = '1'
docker compose config --quiet
docker compose up -d sqlserver
# Wait for SQL login and run the EF commands above against the host endpoint.
# Set the connection for the container endpoint before starting the stack.
docker compose up -d --build api worker
Invoke-RestMethod http://localhost:5188/health/ready
docker compose down
```

The `ourchapter` project keeps `sqlserver-data`, `private` and `keys`. Containers use `/private` and `/keys` on the shared volumes. Stop other hosts using the same database first and preserve the matching objects and key ring. Never reset a volume to fix a login failure.

## Chromium process isolation

The non-root worker uses the [Playwright Docker guidance](https://playwright.dev/dotnet/docs/docker) for running Chromium with its sandbox. Only the worker uses the [upstream seccomp profile](https://github.com/microsoft/playwright/blob/main/utils/docker/seccomp_profile.json), blob fddc05fb520affb145404e6f6f647ca96af8087d, in deploy/playwright-seccomp.json. It permits user namespace operations needed by the browser. See deploy/PLAYWRIGHT-LICENSE.txt. Review this development profile against the target host policy before any release. Do not disable the browser sandbox.

## Automatic database initialization & seeding

Database initialization is owned exclusively by `OurChapter.Api` (`DatabaseInitializationHostedService`) and executes before any embedded background worker starts. Standalone workers never execute migrations or seeding.

### Configuration switches (`appsettings.json`)

```json
{
  "DatabaseInitialization": {
    "ApplyMigrationsOnStartup": true,
    "ApplySeedingOnStartup": true,
    "Seeding": {
      "Admin": true,
      "DefaultCategories": true,
      "StudioCatalog": true,
      "Fonts": true,
      "SpaceThemes": true,
      "PlatformSettings": true
    }
  },
  "InitialAdmin": {
    "Email": "",
    "Password": "",
    "DisplayName": "OurChapter Admin"
  }
}
```

Both primary switches operate independently (and default to `false` when omitted in legacy configuration):

| `ApplyMigrationsOnStartup` | `ApplySeedingOnStartup` | Behavior |
|---|---|---|
| `true` | `true` | Create database if missing, apply pending migrations, then execute enabled seeders (even when 0 migrations are pending) |
| `true` | `false` | Apply pending migrations only; skip all seeders and do not require `InitialAdmin` credentials |
| `false` | `true` | Confirm database exists and schema/migrations are up to date, then execute enabled seeders without applying migrations |
| `false` | `false` | Skip automatic initialization completely (zero database queries or writes) |

Disabling an individual switch under `DatabaseInitialization:Seeding` skips only that group without requiring its configuration and without deleting previously seeded data. Changes take effect on application restart without recompiling.

### Execution order & concurrency protection

1. Respect `RecoveryHold` (fails closed if `RecoveryHold` is `true`).
2. Skip immediately if both primary switches are disabled (or migrations are disabled and all seed groups are disabled).
3. Coordinate across multiple IIS worker processes / overlapping app-pool recycles using SQL Server `sp_getapplock` (`Exclusive`, `Session` owner, 60-second bounded timeout) on a dedicated non-pooled connection. If the target database does not exist yet and `ApplyMigrationsOnStartup` is `true`, a brief `master` lock (`OurChapter:DatabaseCreate:<DB>`) serializes EF Core database creation before acquiring `OurChapter:DatabaseInitialization` on the target database.
4. Apply pending EF Core migrations when `ApplyMigrationsOnStartup` is `true`, or verify database reachability, zero pending migrations, and required schema tables when `ApplyMigrationsOnStartup` is `false`.
5. Execute enabled seeders in deterministic dependency order, each inside an execution-strategy-compatible SQL transaction:
   1. `Admin` (`InitialAdminSeeder`): provisions one dedicated initial SuperAdmin account (`EmailConfirmed = true`, active, no Couple Space, no verification mail) with all 14 permissions from `AdminPermissions.All` (including `permissions.manage`).
   2. `DefaultCategories` (`DefaultCategorySeeder`): seeds 20 bilingual default categories (`Kind = "category"`), each with a distinct embedded 128x128 static PNG illustration validated through `CategoryStyle.Parse` and `CatalogArtwork.Verify`.
   3. `StudioCatalog` (`StudioCatalogSeeder`): seeds the 16 Memory Book Studio starter items (6 themes, 6 templates, 1 frame, 1 decoration, 1 sticker, 1 background) sharing the exact stable IDs and definitions of `scripts/studio-catalog.sql`.
   4. `Fonts` (`FontSeeder`): seeds 3 supported font catalog entries (`sans-serif`, `serif`, `monospace`).
   5. `SpaceThemes` (`SpaceThemeSeeder`): seeds 6 Couple Space personalization themes (`Kind = "space-theme"`).
   6. `PlatformSettings` (`PlatformSettingsSeeder`): seeds 3 feature switches (`generation`, `import`, `bulk`, all `enabled: true` matching current absent behavior).
6. Record structured completion summary with counts and elapsed duration (never logging passwords, password hashes, connection strings, tokens, or base64 artwork).

### Initial catalog counts & audit summary

After fresh initialization with all groups enabled:

- **Initial SuperAdmin**: `1` account with `14` permission claims (`accounts.manage`, `couples.read`, `platform.read`, `settings.manage`, `audit.read`, `support.manage`, `catalog.manage`, `jobs.retry`, `jobs.manage`, `storage.manage`, `backup.manage`, `permissions.manage`, `security.read`, `search.manage`).
- **Catalog (`administration.Catalog`)**: `48` total published records (`20` Default Categories, `6` Book Templates, `6` Book Themes, `1` Frame, `1` Sticker, `1` Decoration, `1` Background, `3` Fonts, `6` Space Themes, `3` Platform Settings).
- **Additional reference data audit**: Reviewing all 18 backend modules confirmed no other tables require initial reference rows; operational entities (ordinary users, Couple Spaces, memories, media, books, notifications, jobs, sessions) remain runtime/user-generated only.
- **Durable tracking**: Migration `20261230173410_DatabaseSeedingTracking` adds `[system].[DatabaseSeeds]` so bootstrap identity and catalog reconciliation survive renames, edits, unpublishing, revocations, suspensions, and intentional deletions without adding metadata columns to business tables.

### Fresh vs. existing databases & administrator conflict handling

- **Fresh database**: Set `ConnectionStrings:Database`, set `InitialAdmin:Email` and `InitialAdmin:Password` (length `Security:MinPassword`..128, default 12–128 characters), keep `ApplyMigrationsOnStartup = true` and `ApplySeedingOnStartup = true`, and start the API.
- **Existing database (with verified users and/or `scripts/studio-catalog.sql`)**: Configure a **distinct** `InitialAdmin:Email` that does not belong to any existing ordinary user. Startup applies pending migrations, creates the dedicated SuperAdmin without modifying existing users, reconciles existing `studio-catalog.sql` rows by stable ID (and equivalent rows by normalized name or setting key) without duplicating or overwriting them, and inserts only genuinely missing records.
- **Existing administrator email conflict**: If `InitialAdmin:Email` matches an existing account prior to bootstrap completion, startup fails closed with a conflict error and never promotes or modifies that ordinary account. Choose a distinct email for the dedicated initial administrator or set `DatabaseInitialization:Seeding:Admin` to `false`.
- **Preserving administrator edits**: Once recorded in `[system].[DatabaseSeeds]`, subsequent restarts never reset changed passwords, restore revoked permissions, reactivate suspended admins, recreate deleted admins, overwrite renamed/edited catalog records, or republish unpublished items. Changing `InitialAdmin:Email` after initial bootstrap logs a warning and does not create a second privileged account. If all default categories are intentionally unpublished, startup preserves that choice and logs a warning that `POST /api/v1/space` will return `503 catalog.unavailable`.
- **Post-deployment hardening**: After first successful bootstrap, clear `InitialAdmin:Password` (and optionally `InitialAdmin:Email`) from `appsettings.json`, and disable `ApplySeedingOnStartup` and/or `ApplyMigrationsOnStartup` if you prefer explicit manual release execution.

### Published assets, Arabic rendering fonts & adding future seed data

- **Published resources**: All 20 default category PNGs live under `src/OurChapter.Infrastructure/Persistence/Seeding/Data/CategoryArtwork/` and are compiled into `OurChapter.Infrastructure.dll` as manifest embedded resources. No source repository files, external URLs, FFmpeg, Chromium, or working-directory paths are needed at runtime or after `dotnet publish`.
- **Arabic PDF typography**: Seeded `font` catalog entries use the supported CSS generic families (`sans-serif`, `serif`, `monospace`). Windows IIS hosts must retain standard Arabic-capable Windows system fonts (`Arial`, `Tahoma`, `Segoe UI`, `Times New Roman`, or installed Noto Arabic), and Linux container hosts require `fonts-noto-core` so Chromium shapes Arabic glyphs cleanly during PDF export.
- **Compatibility with `scripts/studio-catalog.sql`**: Standard deployments no longer require manual execution of `scripts/studio-catalog.sql`. The script remains preserved for manual SQL recovery workflows and stays 1:1 aligned with `StudioCatalogSeedData`.
- **Adding future seed records safely**: Assign a new constant deterministic UUID and unique `SeedKey`, validate definitions through `CatalogSeedSupport.ValidateAndBuild` (never EF Core `HasData` for mutable catalog or admin rows), keep assets offline/embedded, and test both fresh and existing databases.
- **Diagnosing failed initialization**: Initialization failures stop host startup and log structured errors (lock timeout, pending migrations with migrations disabled, invalid admin config, account conflict, or affected catalog `SeedKey`). Fix the configuration or schema and restart; completed migrations do not block retrying failed seeders.

## Manual permission bootstrap (fallback when automatic admin seeding is disabled)

When `DatabaseInitialization:ApplySeedingOnStartup` or `DatabaseInitialization:Seeding:Admin` is `false`, an authorized database operator can still grant individual permission claims to a verified account on a disposable database:

```sql
INSERT INTO [identity].[AspNetUserClaims] ([UserId], [ClaimType], [ClaimValue])
SELECT Id, N'permission', N'catalog.manage'
FROM [identity].[AspNetUsers] WHERE Id = @operatorId AND EmailConfirmed = 1
AND Suspended = 0 AND ErasureRequested = 0
AND NOT EXISTS (SELECT 1 FROM [identity].[AspNetUserClaims] WHERE UserId = @operatorId
AND ClaimType = N'permission' AND ClaimValue = N'catalog.manage')
```

## SQL upgrades

For environments that disable `DatabaseInitialization:ApplyMigrationsOnStartup`, generate and review the [idempotent SQL script](../database/Schema.md) for the intended release. Exercise it on a disposable restore before applying it with a separate migration account. Use a client that honors GO and enables quoted identifiers, for example ODBC sqlcmd with `-I -b -N -d <database> -i <script>` and trusted SQL server authentication. Stop on error. Use `-C` only for a disposable server with a self-signed certificate. Check the history table, constraints and application readiness afterwards. Escrow and test recovery of the SQL Server TDE certificate and private key independently of database and object backups.

## Production startup safeguards

Production hosts require disjoint private paths outside `wwwroot` (either portable relative paths within `ContentRootPath` such as `App_Data/OurChapter/*` or explicit absolute private paths; relative path traversal is rejected), a valid `PublicOrigin` (`HTTPS` when `Hosting:RequireHttps=true`, or `HTTP`/`HTTPS` when `Hosting:RequireHttps=false`), and Data Protection certificate protection (`Keys__CertificateThumbprint` or `Keys__CertificatePath` + `Keys__CertificatePassword`). External tools (`Tools:FfmpegPath`, `Tools:FfprobePath`, `Tools:ChromiumPath`, `Tools:WorkingDirectory`) are optional at startup: `Tools:ValidateOnStartup=false` skips startup probing, `true` logs non-fatal warnings, and runtime failures stay isolated to the affected operation or background job. When self-managed backups are configured (`Backup__Mode=SelfManagedSql`), supply an independent backup certificate. SMTP configuration with TLS is required when the outbox is enabled. See [Windows IIS & MonsterASP.NET deployment runbook](../deployment/monsterasp-premium-single.md).

## Worker, recovery and maintenance

Configure both processes with the same private `Keys__Path`. Keep the key ring on an independently protected volume. Never discard old keys while any protected Identity token, push subscription or queued email depends on them. New Identity tokens use a user and token specific purpose. Housekeeping protects up to 100 legacy tokens per pass using a conditional write so it cannot undo a concurrent reset.

Use `Jobs__<kind>__LeaseSeconds`, `RenewSeconds`, `DeadlineSeconds`, `Attempts`, `BackoffSeconds` and `Concurrency` to tune a job kind. Defaults are in JobPolicies.cs. Workers claim SQL rows across replicas, renew in separate scopes and reject stale completions. Inspect the status and sanitized code before using jobs.retry. A user losing their rights can require a fresh request. For a publication failure, check its expiry and source. After interruption, allow the lease to expire. Never clear a lease by hand or treat files in staging as published.

Every 15 minutes the worker evaluates backup scheduling, incomplete uploads, orphaned staging, expired publications, reminders, retention, usage and checksum sampling. Use storage.manage to request a full reconciliation. The worker inventories older assets in batches and marks missing or mismatched objects. Regenerate derived photos only from a valid original and the current asset version. Search reads current permissions and computed SQL columns. A search.manage operator can recompute and compare those columns in batches of 100 for one unrestricted space. The security.read grant provides counts over the last 24 hours. Grant strings are lowercase and case sensitive.

Set `Retention__ActivityDays` (365), `Retention__AuditDays` (730), `Books__MaximumProposals` (1–3, default 3), `Security__SignalMinutes` (30) and `Security__SignalThreshold` (3) as needed. See [the decision log](../business/Decisions.md) for holds, withdrawals and final erasure. Review failed disposal jobs alongside storage integrity alerts. Removing a database row alone does not remove private files.

## Encrypted backup and isolated verification

1. Provision disjoint `Backup__Root`, `Backup__Exchange`, `Backup__Keys`, application keys and private storage. The exchange contains transient **plaintext** SQL, log and object files. Use an encrypted, restricted filesystem shared only with the worker and SQL Server. Root and exchange must support an atomic directory rename between them. Set `Backup__SqlExchange` to SQL Server's path for the exchange mount when different. Escrow the backup key ring independently and encrypt it at rest. Do not put it inside a set.
2. SQL Server needs access to its mounted exchange. The verification worker requires backup and isolated database creation, restore, CHECKDB and removal rights. Restrict this to a dedicated environment and service identity. Configure `Backup__EveryHours` from 1 to 720 to schedule, or 0 for operator initiation only. Default retention is 30 days. Set `Backup__RetentionDays` between 1 and 365. Housekeeping retires up to ten eligible sets per pass, preserving the record and queuing retryable disposal.
3. With backup.manage, POST `/api/v1/admin/backups?operation=<new UUID>`. Poll GET `/api/v1/admin/backups/{id}` for the full copy. POST its `/verify` route to verify authenticated blocks, restore into an isolated restricted database and compare its inventory. Check verification status, failure and timestamp independently of backup completion. An interrupted verification may leave a restricted scratch database. Cleanup checks the generated name, SQL file location, marker and retired lease before removing it.
4. For a point after the set completed, pass a URL-encoded UTC instant as `until` to verification. Requires SQL Server 2022 on UTC, FULL recovery with an established log chain, and a copy-only active log that covers the interval. Verification checks log coverage and SQL continuity, applies STOPAT, checks for absence of a later committed audit and compares storage. A gap, a missing key or a changed object inventory fails verification. This workflow does not assemble externally archived intervening logs. Do not use a failed verification as a recovery point.
5. No restore endpoint promotes a copy. Use `RecoveryHold=true` on both hosts for any out-of-band recovery. Keep the environment isolated. Sessions, challenges, deliveries and jobs from a historical snapshot are unsafe. Treat all restored spaces as restricted. Never serve the copy without an independent current deletion and restriction record, credential invalidation and a separate release process.

## Full backend verification

Use a fresh shell at the repository root, Docker with Linux containers, PowerShell 7, .NET 10, Python 3.13 in a disposable virtual environment, FFmpeg and ffprobe 8 or later with HEIC support, and a browser with a working sandbox. Use test credentials only. The SQL fixtures create and remove their own SQL Server 2022 containers. Do not point tests at an application database. Keep actual email delivery disabled. Reserve several GB for synthetic media, images, SQL and the backup exchange.

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$env:DOTNET_PROCESSOR_COUNT = '4'
$env:MSBUILDDISABLENODEREUSE = '1'
dotnet tool restore
dotnet restore
dotnet build OurChapter.sln -c Release --no-restore
dotnet ef migrations has-pending-model-changes --project src/OurChapter.Infrastructure --configuration Release --no-build -- --ConnectionStrings:Database "Server=offline.invalid;Database=ModelOnly;Integrated Security=True"
dotnet list OurChapter.sln package --vulnerable --include-transitive --no-restore
python -m pip install python-docx==1.2.0 pillow-heif==1.4.0 PyMuPDF==1.26.7 zxing-cpp==2.3.0
$work = New-Item -ItemType Directory -Path (Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString()))
$env:OC_BROWSER = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
$env:OC_MEDIA_FIXTURES = Join-Path $work.FullName 'fixtures'
$env:OC_REPORT_DIR = (New-Item -ItemType Directory -Path (Join-Path $work.FullName 'reports')).FullName
$env:OC_OPENAPI = Join-Path $env:OC_REPORT_DIR 'openapi-v1.json'
$env:OC_BACKUP_CHECK = '1'
$env:COMPOSE_DISABLE_ENV_FILE = '1'
$env:OC_TEST_COMPOSE_PROJECT = 'oc004check'
$env:EmailOutbox__Enabled = 'false'
$env:MSSQL_SA_PASSWORD = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24)) + 'Az1!'
python scripts/media-fixtures.py $env:OC_MEDIA_FIXTURES --large
docker compose -p $env:OC_TEST_COMPOSE_PROJECT config --quiet
docker compose -p $env:OC_TEST_COMPOSE_PROJECT build api worker
try {
    $results = Join-Path $work.FullName 'results'
    dotnet test OurChapter.sln -c Release --no-build --logger trx --results-directory $results
    python scripts/check-results.py $results
    python scripts/inspect-print.py
    ./scripts/update-api.ps1 -Document $env:OC_OPENAPI
    git diff --exit-code -- docs/api
    foreach ($run in 1,2) {
        dotnet test tests/OurChapter.IntegrationTests -c Release --no-build --filter FullyQualifiedName~WorkerProcessDeath --logger trx --results-directory "$results/recovery-$run"
    }
} finally {
    docker compose -p $env:OC_TEST_COMPOSE_PROJECT down --volumes
}
```

Reserve a fresh Compose project name. Cleanup removes that test project's volumes. On memory-limited machines run one suite at a time. Each disposable SQL instance has a 2,048 MB memory limit and the isolated backup test starts a second instance. On Linux follow [the workflow](../../.github/workflows/ci.yml) with google-chrome, fonts-noto-core and acl. The Linux Compose override maps host.docker.internal to host-gateway. Only the scratch exchange mounts into SQL Server. The fixture grants SQL UID 10001 inherited access there. Do not run the suite as root or disable the Chromium sandbox.

The full gate requires all four TRX files, no skipped cases, all workload reports and the synthetic photo set. Missing prerequisites, missing measurements and P95 at or above 500 ms on regular sample groups fail the check. Retain TRX and sanitized measurements privately. The separate inspection script verifies PDFs and decodes the QR. Keep media, SQL plans, restores and credentials out of Git. A run without OC_* prerequisites or the faster scripts/verify.ps1 is useful during development and leaves release checks outstanding.

The 500,000,000-byte MP4 test uses container padding to measure transport and file-size limits separately from duration. Keep these settings aligned with Storage__PhotoBytes, VideoBytes, AudioBytes, AttachmentBytes, VoiceSeconds, ChunkBytes, QuotaBytes, ReserveFreeBytes and Batch. Storage__IdleHours defaults to 48 (12 recommended in low-resource hosting). The operator storage check visits 250 objects at a time.

Collect the OurChapter meter and activity source through an approved OpenTelemetry exporter. jobs.processed counts attempts by kind and outcome. jobs.duration and jobs.queue.delay are in seconds. Queue delay measures creation to first claim, including scheduled waiting. jobs.retries counts subsequent claims. Use correlation IDs for troubleshooting and never add payloads, tokens, identifiers or file paths as metric dimensions. Configure collector access, retention and alerts separately.


For Web Push provide Push__AllowedHosts__0 and any additional exact HTTPS hosts, Push__Subject, Push__PublicKey and Push__PrivateKey from protected configuration to both processes. Use a VAPID key pair in URL-safe base64 format. Never put private keys in source control. Opt-in remains disabled with incomplete configuration. A 404 or 410 from the provider retires the subscription. Other transport failures follow the durable job retry policy. The provider test intercepts the HTTP request locally.
