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

Use `Add-Migration NameOfChange` only when authoring an intentional schema change. Ordinary setup uses existing migrations. Press F5 with the `OurChapter.Api` launch profile. The API listens on HTTP 5188 and HTTPS 7188 and opens `/swagger` in Development. Check `/health/live`, `/health/ready`, `/swagger`, and Development `/openapi/v1.json`. When `DatabaseInitialization:ApplyMigrationsOnStartup` is `true`, the API applies pending EF Core migrations on startup before background workers start; when `false` or omitted, migrations are skipped.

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

## Local permission bootstrap

There is no default administrator or sign-up permission switch. For a test installation, register and verify the intended operator. An authorized database operator can assign individual permission claims to that account. This SQL is an example for a disposable local database. Bind @operatorId to the verified account GUID after checking its identity.

```sql
INSERT INTO [identity].[AspNetUserClaims] ([UserId], [ClaimType], [ClaimValue])
SELECT Id, N'permission', N'catalog.manage'
FROM [identity].[AspNetUsers] WHERE Id = @operatorId AND EmailConfirmed = 1
AND Suspended = 0 AND ErasureRequested = 0
AND NOT EXISTS (SELECT 1 FROM [identity].[AspNetUserClaims] WHERE UserId = @operatorId
AND ClaimType = N'permission' AND ClaimValue = N'catalog.manage')
```

Use the authorized POST /api/v1/admin/catalog endpoint with kind category and approved english and arabic names. No production category names or admin identities were assumed.

## SQL upgrades

Generate and review the [idempotent SQL script](../database/Schema.md) for the intended release. Exercise it on a disposable restore before applying it with a separate migration account. Use a client that honors GO and enables quoted identifiers, for example ODBC sqlcmd with `-I -b -N -d <database> -i <script>` and trusted SQL server authentication. Stop on error. Use `-C` only for a disposable server with a self-signed certificate. Check the history table, constraints and application readiness afterwards. Neither service migrates automatically. Escrow and test recovery of the SQL Server TDE certificate and private key independently of database and object backups.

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
