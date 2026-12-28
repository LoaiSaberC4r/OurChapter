# MonsterASP.NET Premium Single Deployment Runbook

This runbook documents deploying OurChapter (Angular frontend + .NET 10 API with Embedded background worker) as a single HTTPS IIS site on **MonsterASP.NET Premium Windows Hosting** (Windows Server, IIS 10, .NET 10, hosted SQL Server). Final hosting RAM allocation should be selected using measured application + media/PDF workload benchmarks (the optional `Worker:Profile=LowResource` profile reduces background concurrency on tighter plans without disabling approved features).

> Standalone `OurChapter.Worker` and Docker Compose remain supported for future VPS deployments by setting `Worker:Mode=Standalone`.

## 1. Control Panel Prerequisites (MonsterASP.NET)

1. **Hosting Runtime:** Select **.NET 10** (In-Process IIS via `AspNetCoreModuleV2`, `win-x64`).
2. **AlwaysRunning:** Open a MonsterASP.NET support ticket requesting **AlwaysRunning** on the website app pool so IIS does not shut down the embedded background worker and SignalR connections after idle timeouts.
3. **WebSockets:** Confirm proxy transport settings with the host. WebSockets are optional for the current Angular client. `deploy/monsterasp/web.config` intentionally omits `<webSocket>` (and never uses invalid `<webSockets>`) so IIS inherits the provider configuration without triggering locked-section `500.19` errors. The Angular client uses negotiated header-authenticated Long Polling. Verify that the proxy preserves Authorization on every poll, accepts DELETE and allows long responses. No query token is needed.
4. **HTTPS Certificate:** Enable Free Let's Encrypt SSL (or custom TLS certificate) and enforce HTTPS redirection.
5. **Hosted SQL Server:** Confirm the assigned database quota, encryption and backup capabilities. Use the DNS hostname covered by the server certificate. Keep database credentials in the private configuration.
6. **Filesystem Permissions:** Confirm the IIS application pool identity has **Read/Write/Modify** access ONLY to the private directories outside `wwwroot`.

## 2. Private Directory Layout (Outside `wwwroot`)

Never place uploaded media, Data Protection keys, certificates, temp workspaces, or tool binaries inside `wwwroot`:

```text
h:\root\home\<ACCOUNT>\
  site\                      <- IIS site root (published OurChapter.Api + wwwroot\ + web.config)
  private\
    storage\                 <- Storage:Root (private originals, derivatives, exports)
    tmp\                     <- Tools:WorkingDirectory (isolated external tool scratch dir)
    keys\                    <- Keys:Path (persistent ASP.NET Core Data Protection key ring)
    certs\                   <- Keys:CertificatePath (private PKCS#12 .pfx for DP key encryption)
    tools\
      ffmpeg\                <- ffmpeg.exe + ffprobe.exe
      chromium\              <- Chromium / chrome-headless-shell binary + runtime files
```

Generate a self-signed PKCS#12 certificate for Data Protection key encryption locally (never commit it):

```powershell
$cert = New-SelfSignedCertificate -Subject "CN=OurChapter-DataProtection" -KeyAlgorithm RSA -KeyLength 2048 -NotAfter (Get-Date).AddYears(5) -CertStoreLocation "Cert:\CurrentUser\My"
$pw = Read-Host -AsSecureString "Enter strong PFX password"
Export-PfxCertificate -Cert $cert -FilePath ".\ourchapter-dp.pfx" -Password $pw
```

Upload `ourchapter-dp.pfx` to `private\certs\` and set its password in the Keys section of appsettings.json or through the environment override `Keys__CertificatePassword`. Retain previous certificates in `Keys:AdditionalCertificates` during key rotation.

## 3. Required External Tool Binaries (Windows x64)

Do not commit binaries to Git and do not run automatic downloads at production startup.

| Tool | Supported Version | Required Files | Deployment Path | Config Key |
|---|---|---|---|---|
| **FFmpeg & FFprobe** | 8.x or 9.x Essentials/GPL (`win64`, with `libx264`, `aac`, `libmp3lame`, `hevc`/HEIC) | `ffmpeg.exe`, `ffprobe.exe` | `private\tools\ffmpeg\` | `Tools:FfmpegPath`, `Tools:FfprobePath` |
| **Chromium (Playwright)** | Playwright-matched Windows x64 Chromium / `chrome-headless-shell` | Full browser directory | `private\tools\chromium\` | `Tools:ChromiumPath` |
| **Arabic & Latin Fonts** | Windows system fonts (`Arial`, `Tahoma`, `Segoe UI`) or installed Noto Arabic | Verify Arabic RTL PDF rendering | Windows font store | Tested via PDF export |

> **Provider-specific verification required:** Confirm on the live MonsterASP.NET Premium instance that IIS app-pool sandboxing permits spawning `ffmpeg.exe`, `ffprobe.exe`, and sandboxed Chromium (`ChromiumSandbox = true`), and verify actual peak memory during video transcoding and PDF export (see memory measurements in the verification report).

## 4. Database Migration

You can apply the generated idempotent script (`migrate-ourchapter.sql`) via SSMS, `sqlcmd`, or MonsterASP.NET WebMSSQL against the hosted database, or explicitly enable `"DatabaseInitialization": { "ApplyMigrationsOnStartup": true }` on the API host when automatic startup migrations are desired (defaults to `false` when omitted):

```powershell
sqlcmd -S "<db-host>" -d "<db-name>" -U "<db-user>" -N -I -b -i ".\artifacts\migrate-ourchapter.sql"
```

## 5. Build and Publish the Combined Artifact

From the backend repository root:

```powershell
.\scripts\publish-monsterasp.ps1 -FrontendPath "..\OurChapter-Frontend"
```

With a prebuilt production bundle, pass `-SkipFrontendBuild` to reuse `dist/frontend/browser`. The publish script generates an idempotent SQL script offline and checks the IIS configuration, required settings file and web assets. It copies the current `src/OurChapter.Api/appsettings.json` to the site root. Treat the artifact as private. Review all values before publishing and never put settings in `wwwroot`.

## 6. Hosted configuration

Use the published `appsettings.json` directly. [The sanitized MonsterASP.NET template](../../deploy/monsterasp/appsettings.MonsterAsp.template.json) shows the production settings. Apply the hosted values to the site root file, including the domain in `AllowedHosts`, `PublicOrigin` and `Cors:AllowedOrigins`. Set `Worker:Mode=Embedded` for one IIS host. Preserve the signing key, Data Protection keys and private storage across releases. Never commit actual credentials.

For an existing installation that keeps an override outside the site, `OURCHAPTER_CONFIG_FILE` can still point to `h:\root\home\<ACCOUNT>\private\config\appsettings.Production.json`. Alternatively use `Configuration:ExternalFile`. An explicitly configured path must exist. Environment variables override JSON and CLI options have highest priority. Keep `backups` accessible as an API route and all backup files outside the site.

The optional environment forms are

- `ConnectionStrings__Database` — hosted SQL Server connection string with `Encrypt=True;TrustServerCertificate=False;Max Pool Size=25`
- `Security__SigningKey` — random 48-byte Base64 JWT signing key
- `Keys__CertificatePassword` — password for `private\certs\ourchapter-dp.pfx`
- `Smtp__Host`, `Smtp__Port` (`587` StartTls or `465` SslOnConnect), `Smtp__From`, `Smtp__User`, `Smtp__Password`
- `PublicOrigin` — exact `https://<domain>` (or `http://<host>` when `Hosting:RequireHttps=false`)
- `Hosting__RequireHttps` — `true` to enforce HTTPS redirection, HSTS, and HTTPS `PublicOrigin` (defaults to `false`)

### Malware Scanning Removal Notice

ClamAV has been removed completely from runtime and development infrastructure. Upload security relies on compensating controls: MIME/magic-byte signature verification, file size and duration bounds, pixel decompression caps, `ffprobe` codec verification, safe attachment XML/PDF/ZIP checks (entry count, expansion ratio, path traversal, macro blocking), private non-executable storage outside `wwwroot`, `X-Content-Type-Options: nosniff`, and bounded external process execution. **These controls do not provide equivalent antivirus or signature-based malware scanning coverage.**

## 6.1 Release and capacity gates

Use a new empty staging directory for each invocation of `scripts/publish-monsterasp.ps1`. Keep its sibling SQL script outside the site. Verify backups and apply that idempotent script before switching binaries. Never place private configuration or diagnostic samples in the site. Environment variables override optional external JSON and the site root settings. Ensure the configured values, persistent Data Protection certificate and private key ring survive an app pool restart.

Use the SQL endpoint name covered by the certificate SAN and a chain trusted by the worker. Verify the encrypted connection from the intended worker identity before enabling traffic. A chain rejection on developer SQL Express blocks a local Production startup. The Data Protection certificate cannot establish database trust. Require explicit evidence of private volume and database encryption. Never copy simulated fixture flags to a host.

Start with Embedded / LowResource and measure the provider's private byte and aggregate child limits separately. Verify permission to start the sandboxed Chromium executable, bundled Playwright driver, FFmpeg and FFprobe. The worker needs a writable private temp directory and enough free space for in-flight exports, retained downloads and derivatives. Verify app-pool preload, idle timeout, recycle overlap, CPU, request timeouts, upload limits and outbound provider access. Recheck worker registration and cache headers for `/push-worker.js` after an upgrade. Verify API and hub errors remain outside the SPA fallback.

## 7. Post-Deployment Verification

1. `GET https://<domain>/health/live` -> `200 Healthy`
2. `GET https://<domain>/health/ready` -> `200 Healthy` (confirms SQL connectivity, zero pending migrations, writable private storage)
3. `GET https://<domain>/` and `GET https://<domain>/app/media` -> `200 text/html` (`Cache-Control: no-store`)
4. `GET https://<domain>/api/v1/does-not-exist` -> `404 application/problem+json` (not SPA HTML)
5. `GET https://<domain>/openapi/v1.json` and `GET https://<domain>/swagger` -> `404` in Production (`OpenApi:Enabled=false`; Swagger UI is Development-only)
6. Complete one end-to-end test: register -> verify email via SMTP -> create space -> invite partner (`https://<domain>/invite#token=...`) -> upload photo & video -> verify playback & download -> verify Arabic/English PDF export.

## 8. Backup & Rollback Strategy (`Backup:Mode = ProviderManaged`)

Shared hosted SQL Server does not grant `BACKUP DATABASE TO DISK` / `RESTORE DATABASE` filesystem permissions.

- **Database:** Confirm provider backup frequency, retention, restore procedure and manual exports before launch. Obtain and validate a recovery point before each migration or release.
- **Private Media & Keys:** Run `scripts/backup-private-assets.ps1` periodically (and before upgrades) to archive `Storage:Root` and `Keys:Path`, encrypt the archives offline, and store the key archive independently from media and database backups.
- **Rollback:** Set `RecoveryHold=true` before restoring any historical backup, restore the matching SQL `.bak` and media archive, reconcile post-backup deletions/privacy holds/revocations, and redeploy the previous release artifact before lifting `RecoveryHold`.
