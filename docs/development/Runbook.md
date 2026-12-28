# Development and validation

## Native hosts

Open `OurChapter.sln` with .NET 10. The only private development file is `<backend root>/appsettings.Development.local.json` (for example `E:\OurChapter\appsettings.Development.local.json`). Keep it readable only by your account. Never put it under a project, build directory, or web root. The API, Worker and EF use it directly in Development. Native development needs SQL Server and no Docker daemon, environment setup, User Secrets initialization or second process.

For a **new installation**, run `pwsh -NoProfile -File scripts/setup-development.ps1 -New` from the root with PowerShell 7.4+. It uses [the example](../../appsettings.Development.local.example.json), generates 48 random bytes in Base64 once and sets absolute paths under the user's local application data directory (`OurChapter/objects` and `OurChapter/keys`). Re-running cannot rotate the key. Keep any existing signing key (at least 32 decoded bytes), private objects, shared Data Protection key ring and SQL password. Preserve existing settings manually if you already use User Secrets. Startup never generates credentials.

Set `ConnectionStrings:Database` to the intended SQL Server and catalog. For example, this private JSON fragment uses Windows authentication with a local SQL Express instance.

```json
{
  "ConnectionStrings": {
    "Database": "Server=.\\SQLEXPRESS;Database=OurChapterDev;Integrated Security=True;Encrypt=Optional"
  }
}
```

Use optional encryption only on an isolated local machine. Use trusted TLS in shared environments. Use absolute, private, writable directories for `Storage:Root` and `Keys:Path` in both processes. Set `PublicOrigin` to the canonical HTTPS origin used for QR links. Install ffprobe and ffmpeg on PATH or configure `Tools:FfmpegPath` and `Tools:FfprobePath`. Configure a sandbox-capable Chromium with `Tools:ChromiumPath` or `Rendering:Browser`. Malware scanning was removed previously. The remaining validation controls do not provide equivalent antivirus coverage.

### Precedence and startup

From lowest to highest priority, the shared settings in `src/OurChapter.Api/appsettings.json` and environment JSON (`appsettings.Development.json` in Development) are followed by optional Development User Secrets (`OurChapter.Api`), the root Development-only private file, explicit external JSON, environment variables using double underscores, and command-line arguments. For example, `Worker__Mode` overrides JSON and `--Worker:Mode Disabled` overrides both. Keep secrets out of command arguments. Restart processes after changing private settings.

`OURCHAPTER_CONFIG_FILE` selects the external path ahead of `Configuration:ExternalFile` (environment form `Configuration__ExternalFile`). Use an absolute path outside the site. Relative external paths resolve from the process working directory. Explicit missing files fail startup. Production uses its own content and output roots and the supplied external file. It never discovers the repository's Development file. Both EF and the runtime require an explicit server and catalog. There is no LocalDB fallback.

Run these commands at the solution root. Verify the reported target before applying the existing migrations. EF does not use the launch profile, so explicitly select Development. Use `--configuration` for EF, where `-c` means context.

```powershell
dotnet tool restore
dotnet restore OurChapter.sln
dotnet build OurChapter.sln -c Release --no-restore
dotnet ef dbcontext info --project src/OurChapter.Infrastructure --startup-project src/OurChapter.Api --configuration Release --no-build -- --environment Development
dotnet ef database update --project src/OurChapter.Infrastructure --startup-project src/OurChapter.Api --configuration Release --no-build -- --environment Development
dotnet run --project src/OurChapter.Api --launch-profile OurChapter.Api -c Release --no-build
```

In Visual Studio select `OurChapter.Api` as the single startup project, choose profile `OurChapter.Api`, then press F5. The API project restores the EF Core Package Manager Console tools. Run the following from that solution.

```powershell
Get-DbContext -Context OurChapterDbContext -Project OurChapter.Infrastructure -StartupProject OurChapter.Api -Args '--environment Development'
Update-Database -Project OurChapter.Infrastructure -StartupProject OurChapter.Api -Args '--environment Development'
```

Check `http://localhost:5188/health/live`, `/health/ready` and `/openapi/v1.json`. The launch profile also binds HTTPS on 7188. Native Development defaults to `Worker:Mode=Embedded`. For `Standalone`, set that mode in the same file, restart the API and run `dotnet run --project src/OurChapter.Worker --launch-profile OurChapter.Worker -c Release --no-build`. Only that process then schedules jobs, mail and housekeeping. `Disabled` schedules none. Stop the old topology before changing modes or switching between native and container hosts.

Email defaults to disabled. To enable delivery, set `EmailOutbox:Enabled` to JSON `true`, configure `Smtp:Host`, integer `Smtp:Port`, `Smtp:Security` (`StartTls` or `SslOnConnect`), `Smtp:From` and optional `Smtp:User` with `Smtp:Password`. Use only a disposable sink in tests. `None` is limited to non-production loopback. Codes are never returned over HTTP or logged.

### Existing local installation

If the original backend checkout contains a legacy `.env`, run the migration **in that checkout**. The one-time converter uses the Docker Compose v2 CLI parser with an inert input model. It needs no running services. The native hosts, EF, CI and launcher do not read this file.

```powershell
pwsh -NoProfile -File scripts/setup-development.ps1 -Migrate
# Verify the target, health, sign-in, storage and worker with JSON alone in a fresh shell.
# Only then run the verification and deletion pass.
pwsh -NoProfile -File scripts/setup-development.ps1 -Migrate -RemoveSource
```

The converter merges atomically and keeps unrelated private JSON. The second pass requires the parsed values to match the saved JSON. It removes only the original backend file. Unknown or duplicate entries, unresolved interpolation, invalid values and conflicting private settings stop the operation. Resolve the reported keys privately and repeat. Rerun the health and sign-in checks in a new process after removal.

| Legacy entry | Private JSON destination |
|---|---|
| `MSSQL_SA_PASSWORD` | `LocalDocker:SqlSaPassword` |
| `OC_SIGNING_KEY` | `Security:SigningKey` |
| `PUBLIC_ORIGIN` | `PublicOrigin` |
| `EMAIL_ENABLED` | `EmailOutbox:Enabled` (boolean) |
| `SMTP_HOST`, `SMTP_PORT`, `SMTP_USER`, `SMTP_PASSWORD`, `SMTP_FROM`, `SMTP_SECURITY` | Corresponding `Smtp` properties (integer port) |
| `WORKER_MODE` | `LocalDocker:Worker:Mode` for the Compose profile |
| `ConnectionStrings__Database`, `Storage__Root`, `Keys__Path` | `ConnectionStrings:Database`, `Storage:Root`, `Keys:Path` |

### Optional Compose

Use the existing `LocalDocker:SqlSaPassword` for an initialized SQL volume. Changing the file cannot change its password. For a fresh volume, choose a strong unique SQL password privately. The launcher passes values only to the child process, disables automatic dotenv discovery, and runs detached. Avoid expanded configuration and container environment output. Direct CI injection still works.

```powershell
./scripts/compose.ps1 config
./scripts/compose.ps1 up -Services sqlserver
# Wait for SQL login, check the EF target and apply migrations as above.
./scripts/compose.ps1 up -Build
Invoke-RestMethod http://localhost:5188/health/ready
./scripts/compose.ps1 down
```

For the local Compose database leave `ConnectionStrings:Database` empty or absent. The hosts build a SQL login using the single password and `OurChapterDev`, with `localhost,14333` from Windows and `sqlserver,1433` inside Compose. If Windows resolves localhost only over IPv6, set `LocalDocker:Server` to `127.0.0.1,14333` to match Docker's IPv4 loopback binding. `LocalDocker:Database` overrides the catalog for both. An explicit native connection always wins locally and is never rewritten or forwarded into the stack. Check it before running EF against a Compose database.

Project `ourchapter` keeps `sqlserver-data`, `private` and `keys`. Both container hosts share `/private` and `/keys`. Preserve those volumes and ensure access to the matching objects and key ring when changing topology. Compose defaults to `LocalDocker:Worker:Mode=Standalone`. The launcher forwards this mode and mail settings to both hosts. Use `-Project` consistently for isolated checks and verify that ports 14333 and 5188 are available. Never reset volumes to fix an authentication failure.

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

Production hosts require absolute disjoint private paths outside `wwwroot`, an HTTPS public origin, encrypted SQL transport with a trusted certificate, SQL database encryption (`Database__AtRestEncryption=SqlTde` by default, or explicit `ProviderManaged` with `Database__ProviderManagedEncryptionConfirmed=true`), and Data Protection certificate protection (`Keys__CertificateThumbprint` or `Keys__CertificatePath` + `Keys__CertificatePassword`). When self-managed backups are configured (`Backup__Mode=SelfManagedSql`), supply an independent backup certificate. Verify encryption and permissions on the actual object, staging, exchange and key volumes before setting `Storage__EncryptedVolumes=true`. SMTP configuration with TLS is required when the outbox is enabled. See [MonsterASP.NET Premium Single deployment runbook](../deployment/monsterasp-premium-single.md).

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
$env:EMAIL_ENABLED = 'false'
$env:EmailOutbox__Enabled = 'false'
$env:MSSQL_SA_PASSWORD = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24)) + 'Az1!'
$env:OC_SIGNING_KEY = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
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
