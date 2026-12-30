# Windows IIS & MonsterASP.NET Single-Host Deployment Runbook

This runbook documents portable Windows IIS deployment for OurChapter (.NET 10 API with Embedded background worker and optional co-hosted Angular SPA), covering both **Local Windows IIS** and **MonsterASP.NET Premium Windows Hosting** (Windows Server, IIS 10, .NET 10, SQL Server). Final hosting RAM allocation should be selected using measured application + media/PDF workload benchmarks (the optional `Worker:Profile=LowResource` profile reduces background concurrency on tighter plans without disabling approved features).

> Standalone `OurChapter.Worker` and Docker Compose remain supported for future VPS deployments by setting `Worker:Mode=Standalone`.

## 1. Portable Directory Layout (`App_Data` Beside `wwwroot`)

Relative paths configured for `Storage:Root`, `Keys:Path`, `Keys:CertificatePath`, `Tools:FfmpegPath`, `Tools:FfprobePath`, `Tools:ChromiumPath`, and `Tools:WorkingDirectory` resolve against `IHostEnvironment.ContentRootPath` (never against machine working directories). Relative paths that attempt traversal outside the application content root are rejected at startup. Existing valid absolute paths remain supported.

Place `App_Data` beside ASP.NET Core's internal `wwwroot/` directory—never inside `wwwroot/`:

```text
Publish/                           <- Application content root (e.g., C:\Sites\OurChapter\Publish)
├── OurChapter.Api.dll
├── appsettings.json
├── web.config
├── wwwroot/                       <- Internal ASP.NET Core public web root (Angular SPA files)
└── App_Data/
    └── OurChapter/
        ├── Certificates/          <- Keys:CertificatePath (App_Data/OurChapter/Certificates/ourchapter.pfx)
        ├── DataProtection/        <- Keys:Path (persistent ASP.NET Core Data Protection key ring)
        ├── Media/                 <- Storage:Root (private originals, derivatives, exports)
        ├── Temp/                  <- Tools:WorkingDirectory (isolated external tool scratch dir)
        └── Tools/
            ├── FFmpeg/            <- ffmpeg.exe + ffprobe.exe
            └── Chromium/          <- chrome.exe + complete Chromium companion files
```

On MonsterASP.NET, the provider's outer website directory may itself be named `wwwroot`. Do not confuse the provider's outer website directory with ASP.NET Core's internal public `wwwroot/` directory:

```text
ProviderWebsiteRoot/               <- Outer IIS site root assigned by provider
├── OurChapter.Api.dll
├── appsettings.json
├── web.config
├── App_Data/                      <- Private application data (blocked by IIS hiddenSegments and ASP.NET Core)
└── wwwroot/                       <- Internal ASP.NET Core public web root (Angular files)
```

Direct HTTP requests to `/App_Data/...` are blocked at both the IIS request-filtering layer (`web.config` `<hiddenSegments>`) and the ASP.NET Core middleware layer (returning `404` and never falling back to SPA `index.html`).

The API starts normally even before Angular files are copied into internal `wwwroot/`. Once Angular files are deployed into `wwwroot/` and the app pool restarts, SPA fallback, API routes (`/api/v1/*`), SignalR (`/api/v1/live`), and `/App_Data` access protection operate together.

## 2. Local Windows IIS Deployment Recommendations

The values below are recommended deployment settings for a local Windows IIS environment (none are hardcoded in application source code):

| Setting | Recommended Value |
|---|---|
| Website Name | `OurChapter` |
| Application Pool | `OurChapterPool` |
| Physical Path | `C:\Sites\OurChapter\Publish` (example; any physical root works) |
| Port | `8090` |
| Application Pool CLR Version | `No Managed Code` |
| Managed Pipeline Mode | `Integrated` |
| Start Mode | `AlwaysRunning` |
| Idle Time-out (minutes) | `0` |
| Maximum Worker Processes | `1` |
| Preload Enabled | `True` (where IIS Application Initialization is installed) |
| Enable 32-Bit Applications | `False` |
| Environment | `Production` (set in `web.config`) |
| Worker Mode | `Embedded` (`Worker:Mode = Embedded`) |
| Local HTTP | Allowed for local testing (`Hosting:RequireHttps = false`) |

> **IIS Recycling & Embedded Worker Recovery:** IIS application pool recycling and server restarts may interrupt active background media or export jobs. The Embedded Worker uses durable SQL job leases and staged outputs; verify lease-expiry recovery after an application pool recycle during deployment testing.

## 3. Control Panel Prerequisites (MonsterASP.NET)

1. **Hosting Runtime:** Select **.NET 10** (In-Process IIS via `AspNetCoreModuleV2`, `win-x64`).
2. **AlwaysRunning:** Open a MonsterASP.NET support ticket requesting **AlwaysRunning** on the website app pool so IIS does not shut down the embedded background worker and SignalR connections after idle timeouts.
3. **WebSockets:** Confirm proxy transport settings with the host. WebSockets are optional for the current Angular client. Both `src/OurChapter.Api/web.config` and `deploy/monsterasp/web.config` intentionally omit `<webSocket>` (and never use invalid `<webSockets>`) so IIS inherits the provider configuration without triggering locked-section `500.19` errors. The Angular client uses negotiated header-authenticated Long Polling. Verify that the proxy preserves `Authorization` on every poll, accepts `DELETE`, and allows long responses. No query token is needed.
4. **HTTPS Certificate:** Enable Free Let's Encrypt SSL (or custom TLS certificate), enforce HTTPS redirection, and keep `Hosting:RequireHttps = true` in the hosted configuration (as configured in `deploy/monsterasp/appsettings.MonsterAsp.template.json`).
5. **Hosted SQL Server:** Confirm the assigned database quota, encryption, and backup capabilities. Use the DNS hostname covered by the server certificate. Keep database credentials out of Git.
6. **Filesystem Permissions:** Confirm the IIS application pool identity has least-privilege permissions as listed in Section 7.

## 4. Database Configuration, Migrations & Automatic Seeding

SQL Server Authentication is supported through `ConnectionStrings:Database`. Example local SQL Server Express connection string (placeholder only—configure actual credentials per environment during deployment):

```text
Server=.\SQLEXPRESS;Database=OurChapter;User Id=OurChapterApp;Password=<CONFIGURED_PASSWORD>;Encrypt=True;TrustServerCertificate=True;
```

- **Automatic Startup Migrations & Seeding:** Controlled independently via `DatabaseInitialization:ApplyMigrationsOnStartup`, `DatabaseInitialization:ApplySeedingOnStartup`, and per-group switches under `DatabaseInitialization:Seeding` (`Admin`, `DefaultCategories`, `StudioCatalog`, `Fonts`, `SpaceThemes`, `PlatformSettings`). The API host owns database initialization and runs it under SQL Server `sp_getapplock` coordination before the embedded background worker starts, making it safe across IIS Application Pool recycles and overlapping worker processes.
- **Initial SuperAdmin Bootstrap (`InitialAdmin`):** Before the first startup with `Seeding:Admin = true`, configure a dedicated `InitialAdmin:Email`, strong `InitialAdmin:Password` (minimum 12 characters), and `InitialAdmin:DisplayName` in `appsettings.json`. Existing ordinary accounts are never promoted automatically (a matching email fails closed with a conflict error). After the initial administrator is provisioned, clear `InitialAdmin:Password` from `appsettings.json`; subsequent restarts preserve changed passwords, revoked permissions, suspensions, and catalog edits via `[system].[DatabaseSeeds]`.
- **Automatic Starter Catalog (48 records):** When all catalog seed groups are enabled, startup automatically provisions 20 bilingual default categories (with embedded static PNG artwork inside `OurChapter.Infrastructure.dll`, resolving `503 catalog.unavailable` on `POST /api/v1/space`), all 16 Memory Book Studio starter entries (reconciling any pre-existing `scripts/studio-catalog.sql` rows by stable ID), 3 fonts, 6 space themes, and 3 platform feature switches (`generation`, `import`, `bulk`). No manual execution of `scripts/studio-catalog.sql` is required.
- **Startup Failure Behavior:** If SQL Server is unreachable, authentication fails, schema is incompatible while `ApplyMigrationsOnStartup = false`, credentials are invalid on first bootstrap, or a seed group fails validation, startup fails closed and stops the host without logging sensitive credentials or base64 artwork. Fix configuration and restart to retry safely (even when zero migrations remain pending).
- **Manual SQL Migration Script:** You can also disable startup migrations (`ApplyMigrationsOnStartup = false`) and apply an idempotent script (`migrate-ourchapter.sql`) via SSMS, `sqlcmd`, or MonsterASP.NET WebMSSQL:

```powershell
sqlcmd -S "<db-host>" -d "<db-name>" -U "<db-user>" -N -I -b -i ".\artifacts\migrate-ourchapter.sql"
```

## 5. Manual Data Protection Certificate Provisioning

Production requires a manually provisioned Data Protection certificate (the application never generates or replaces certificates automatically and never falls back to unprotected key storage when a certificate path is configured). This certificate is independent of the IIS HTTPS TLS certificate.

- **Expected relative certificate path:** `App_Data/OurChapter/Certificates/ourchapter.pfx` (`Keys:CertificatePath`)
- **Persistent key ring directory:** `App_Data/OurChapter/DataProtection` (`Keys:Path`)
- **Certificate password:** `Keys:CertificatePassword` (in `appsettings.json` or optional environment override `Keys__CertificatePassword`)

Generate a self-signed PKCS#12 certificate manually on a trusted machine (never commit `.pfx` files to Git or include them in publish artifacts):

```powershell
$cert = New-SelfSignedCertificate -Subject "CN=OurChapter-DataProtection" -KeyAlgorithm RSA -KeyLength 2048 -NotAfter (Get-Date).AddYears(5) -CertStoreLocation "Cert:\CurrentUser\My"
$pw = Read-Host -AsSecureString "Enter strong PFX password"
Export-PfxCertificate -Cert $cert -FilePath ".\ourchapter.pfx" -Password $pw
```

Copy `ourchapter.pfx` into `<DeploymentRoot>\App_Data\OurChapter\Certificates\ourchapter.pfx` and set `Keys:CertificatePassword`.

- **Backup Requirement:** Securely back up **both** `ourchapter.pfx` (plus its password) **and** the entire `App_Data/OurChapter/DataProtection` key ring. Losing either prevents decrypting existing Identity tokens, push subscriptions, and queued protected email payloads.
- **Rotation:** Retain previous certificates in `Keys:AdditionalCertificates` during key rotation so existing persisted keys remain decryptable.
- **Permissions:** Grant the IIS application pool identity `Read` on `App_Data/OurChapter/Certificates` and `Modify` on `App_Data/OurChapter/DataProtection`.

## 6. Manual External Tool Provisioning (FFmpeg, FFprobe & Chromium)

External tools are provisioned manually once per environment. Do not commit binaries to Git, do not use Git LFS, do not rely on automatic downloads, and do not depend on the machine `PATH`.

| Tool | Approved Distribution | Required Files | Portable Relative Path | Config Key |
|---|---|---|---|---|
| **FFmpeg** | FFmpeg 9.0 Full Static Build (`win64`, with `libx264`, `aac`, `libmp3lame`, `hevc`/HEIC) | `ffmpeg.exe` | `App_Data/OurChapter/Tools/FFmpeg/ffmpeg.exe` | `Tools:FfmpegPath` |
| **FFprobe** | FFmpeg 9.0 Full Static Build (`win64`) | `ffprobe.exe` | `App_Data/OurChapter/Tools/FFmpeg/ffprobe.exe` | `Tools:FfprobePath` |
| **Chromium** | Complete Windows x64 Chromium distribution | `chrome.exe` + **all companion files and subdirectories** (DLLs, `.pak`, `locales/`, etc.) | `App_Data/OurChapter/Tools/Chromium/chrome.exe` | `Tools:ChromiumPath` |
| **Temp Scratch** | Writable private directory | Empty directory | `App_Data/OurChapter/Temp` | `Tools:WorkingDirectory` |
| **Arabic & Latin Fonts** | Windows system fonts (`Arial`, `Tahoma`, `Segoe UI`) or installed Noto Arabic | Verify Arabic RTL PDF rendering | Windows font store | Tested via PDF export |

Verify manually provisioned executables on the target server:

```powershell
& "C:\Sites\OurChapter\Publish\App_Data\OurChapter\Tools\FFmpeg\ffmpeg.exe" -version
& "C:\Sites\OurChapter\Publish\App_Data\OurChapter\Tools\FFmpeg\ffprobe.exe" -version
& "C:\Sites\OurChapter\Publish\App_Data\OurChapter\Tools\Chromium\chrome.exe" --version
```

- **Permissions:** Grant the IIS application pool identity `Read and Execute` on `App_Data/OurChapter/Tools` and `Modify` on `App_Data/OurChapter/Temp`.
- **Startup & Failure Isolation (`Tools:ValidateOnStartup`):**
  - Default `Tools:ValidateOnStartup = false`: startup does not require external tool binaries to be present and does not probe them on startup.
  - Optional `Tools:ValidateOnStartup = true`: logs non-fatal startup warnings for missing or inaccessible tool paths without terminating the API.
  - At runtime, if FFmpeg, FFprobe, Chromium, or the tool working directory is missing, restricted, or fails, only the affected media processing or PDF export operation/job fails safely with diagnostic logging and existing retry/failure handling. Unrelated API functionality continues normally, original user media is never deleted on derivative failure, and no partial invalid output is published.
- **Chromium Sandboxing:** `PrintRenderer` enforces `ChromiumSandbox = true` and never disables the browser sandbox automatically. Confirm hosting-environment compatibility for sandboxed Chromium execution during deployment testing.
- **Redistribution Licenses:** Operators provisioning FFmpeg, FFprobe, and Chromium must comply with each distribution's applicable redistribution license terms (such as GPL/LGPL for FFmpeg builds and Chromium license terms).

## 7. Least-Privilege Windows Directory Permissions

Configure least-privilege NTFS permissions for the IIS application pool identity (for example, `IIS AppPool\OurChapterPool`). Do **not** grant `Full Control` over the entire website root as a default configuration.

| Path | Required Access |
|---|---|
| Application binaries (`<DeploymentRoot>`) | Read and Execute |
| `appsettings.json` | Read |
| `App_Data/OurChapter/Certificates` | Read |
| `App_Data/OurChapter/DataProtection` | Modify |
| `App_Data/OurChapter/Media` | Modify |
| `App_Data/OurChapter/Temp` | Modify |
| `App_Data/OurChapter/Tools` | Read and Execute |
| Public `wwwroot` | Read |

Grant additional permissions only when specifically required by observed application behavior.

## 8. Build, Publish & Safe Non-Destructive Updates

### Standard Release Publish (Local IIS / Windows IIS)

Publish into a **clean, temporary staging directory** (never publish directly into the live IIS website folder):

```powershell
dotnet publish src/OurChapter.Api/OurChapter.Api.csproj -c Release -o C:\Staging\OurChapter-Release
```

MSBuild includes the six `App_Data/OurChapter/**/.gitkeep` directory placeholders and `web.config`, while excluding all local runtime media, Data Protection keys, `.pfx` certificates, temporary files, and external tool binaries under `App_Data`.

### Combined MonsterASP.NET Artifact (API + Angular SPA)

From the backend repository root:

```powershell
.\scripts\publish-monsterasp.ps1 -FrontendPath "..\OurChapter-Frontend"
```

With a prebuilt production bundle, pass `-SkipFrontendBuild` to reuse `dist/frontend/browser`. The script requires an empty staging directory (never deletes existing releases), generates an idempotent SQL script offline, removes `appsettings.Development*.json`, copies `deploy/monsterasp/web.config`, and verifies artifact hygiene.

### Safe Subsequent Application Updates

Because `appsettings.json` is the primary configuration source and `App_Data` holds persistent runtime state and manually provisioned tools:

1. **Back up first:** Back up the SQL Server database, `App_Data/OurChapter/Media`, `App_Data/OurChapter/DataProtection`, `App_Data/OurChapter/Certificates/ourchapter.pfx`, and the deployed `appsettings.json`.
2. **Publish to staging:** Generate a fresh Release Publish into an empty staging directory.
3. **Preserve or merge `appsettings.json`:** Do **not** blindly overwrite the live `appsettings.json`. Merge any new keys from the release while preserving the environment's `ConnectionStrings:Database`, `Security:SigningKey`, `Keys:CertificatePassword`, `Smtp`, `PublicOrigin`, `AllowedHosts`, `Cors:AllowedOrigins`, and `Hosting:RequireHttps`.
4. **Stop or recycle the App Pool:** Stop `OurChapterPool` (or place `app_offline.htm` in the site root) so in-process binaries are unlocked cleanly.
5. **Copy non-destructively:** Copy updated application binaries and `web.config` into the deployment root **without** deleting destination-only files.
   - **Never** use `robocopy /MIR` or any mirroring/clean-destination sync that deletes destination files.
   - Preserve `App_Data/OurChapter/Certificates`, `App_Data/OurChapter/DataProtection`, `App_Data/OurChapter/Media`, and `App_Data/OurChapter/Tools` across updates.
6. **Restart and verify:** Start `OurChapterPool` (or remove `app_offline.htm`) and verify health checks and application behavior (Section 10).

## 9. Hosted Configuration Notes

`appsettings.json` is the primary configuration source. [The sanitized MonsterASP.NET template](../../deploy/monsterasp/appsettings.MonsterAsp.template.json) uses the same portable `App_Data/OurChapter/...` paths with `Tools:ValidateOnStartup = false`, `Worker:Mode = Embedded`, `Worker:Profile = LowResource`, `Backup:Mode = ProviderManaged`, and `Hosting:RequireHttps = true`.

For installations that keep an optional override outside the site, `OURCHAPTER_CONFIG_FILE` (or `Configuration:ExternalFile`) remains supported but optional. Standard ASP.NET Core environment variables (such as `ConnectionStrings__Database`, `Security__SigningKey`, `Keys__CertificatePassword`, `Smtp__*`, `PublicOrigin`, `Hosting__RequireHttps`) continue to override JSON settings when provided. Keep `backups` accessible as an API route and all self-managed backup files outside the site.

### Malware Scanning Removal Notice

ClamAV has been removed completely from runtime and development infrastructure. Upload security relies on compensating controls: MIME/magic-byte signature verification, file size and duration bounds, pixel decompression caps, `ffprobe` codec verification, safe attachment XML/PDF/ZIP checks (entry count, expansion ratio, path traversal, macro blocking), private non-executable storage outside `wwwroot`, `X-Content-Type-Options: nosniff`, and bounded external process execution. **These controls do not provide equivalent antivirus or signature-based malware scanning coverage.**

## 10. Health Checks & Post-Deployment Verification

### Health Check Endpoints

- `GET /health/live` — liveness probe (`200 Healthy`).
- `GET /health/ready` — readiness probe (`200 Healthy` when SQL Server connectivity, zero pending migrations, and writable private storage pass). Missing optional external tools do **not** cause `/health/live` or `/health/ready` to fail, and health responses do not expose sensitive paths, credentials, or infrastructure details.

Local IIS PowerShell verification examples:

```powershell
Invoke-RestMethod "http://localhost:8090/health/live"
Invoke-RestMethod "http://localhost:8090/health/ready"
```

### General Post-Deployment Checks

1. `GET /health/live` -> `200 Healthy`
2. `GET /health/ready` -> `200 Healthy`
3. `GET /App_Data/OurChapter/Certificates/ourchapter.pfx` and `GET /App_Data/OurChapter/Media` -> `404` (never private file contents and never SPA `index.html`)
4. `GET /api/v1/does-not-exist` -> `404 application/problem+json` (not SPA HTML)
5. `GET /openapi/v1.json` and `GET /swagger` -> `404` in Production (`OpenApi:Enabled = false`; Swagger UI is Development-only)
6. After deploying Angular into internal `wwwroot/`: `GET /` and `GET /app/media` -> `200 text/html` (`Cache-Control: no-store`)
7. End-to-end check: register -> verify email via SMTP -> create space -> invite partner -> upload photo & video -> verify playback & download -> verify Arabic/English PDF export -> verify authorized Dynamic QR access.

### MonsterASP.NET Live Hosting Verification Checklist (Unverified Until Tested on Target Host)

The following hosting capabilities depend on the live MonsterASP.NET runtime policy and **must be verified directly on the target hosting environment** before production launch (they are not claimed as verified by local builds):

- [ ] External process execution permissions under the IIS app pool identity (`ffmpeg.exe`, `ffprobe.exe`, `chrome.exe`).
- [ ] Sandboxed Chromium execution compatibility (`ChromiumSandbox = true`) and Playwright driver launch.
- [ ] Available CPU and peak memory during video transcoding and batch PDF rendering.
- [ ] Disk storage quota and free-space reserve behavior.
- [ ] Request upload size limits (512 MiB ceiling / chunked uploads).
- [ ] Persistent private directory access and survival of `App_Data/OurChapter/*` across app pool recycles and redeployments.
- [ ] Embedded Worker behavior during idle periods, AlwaysRunning configuration, and lease recovery after app pool recycling.
- [ ] SignalR compatibility (WebSockets or header-authenticated Long Polling through the provider proxy).
- [ ] HTTPS enforcement (`Hosting:RequireHttps = true`, forwarded headers, HSTS).
- [ ] Authorized Dynamic QR resolution and print QR links.

## 11. Backup & Rollback Strategy (`Backup:Mode = ProviderManaged`)

Shared hosted SQL Server does not grant `BACKUP DATABASE TO DISK` / `RESTORE DATABASE` filesystem permissions.

- **Database:** Confirm provider backup frequency, retention, restore procedure, and manual exports before launch. Obtain and validate a recovery point before each migration or release.
- **Private Media, Keys & Certificate:** Run `scripts/backup-private-assets.ps1` periodically (and before upgrades) to archive `App_Data/OurChapter/Media` and `App_Data/OurChapter/DataProtection`, back up `App_Data/OurChapter/Certificates/ourchapter.pfx` securely, encrypt archives offline, and store key/certificate backups independently from media and database backups.
- **Rollback:** Set `RecoveryHold=true` before restoring any historical backup, restore the matching SQL `.bak` and media archive, reconcile post-backup deletions/privacy holds/revocations, and redeploy the previous release artifact before lifting `RecoveryHold`.
