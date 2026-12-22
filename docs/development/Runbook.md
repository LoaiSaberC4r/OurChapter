# Development and validation

## Native hosts

Set ConnectionStrings__Database for a dedicated SQL Server database, Storage__Root for a private absolute directory, Security__SigningKey for an externally generated base64 key of at least 32 random bytes, and Keys__Path for a shared, access-controlled Data Protection key directory. Never use a web root, repository path or shared public folder for objects or keys. Both processes require the same database, object root and key ring. The signing key is needed by the API. Set PublicOrigin to the canonical HTTPS origin for QR images. Set Scanner__Host and optionally Scanner__Port (3310). The process expects clamd on a trusted private network.

For native Windows development with an isolated LocalDB instance, use the following after restoring and building as in the README. Keep the same environment in both terminals. Replace the database and filesystem settings with your own when they should persist.

```powershell
$env:ConnectionStrings__Database='Server=(localdb)\MSSQLLocalDB;Database=OurChapterDev;Integrated Security=true;Encrypt=Optional'
$env:Security__SigningKey=[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
$env:Storage__Root=Join-Path $env:LOCALAPPDATA 'OurChapter/objects'
$env:Keys__Path=Join-Path $env:LOCALAPPDATA 'OurChapter/keys'
$env:Scanner__Host='127.0.0.1'
$env:PublicOrigin='https://localhost:7188'
$env:Rendering__Browser='C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
$env:EmailOutbox__Enabled='false'
dotnet tool run dotnet-ef database update --project src/OurChapter.Infrastructure -c Release --no-build
dotnet run --project src/OurChapter.Api -c Release --no-build
# Second terminal with the same database, storage and key settings
dotnet run --project src/OurChapter.Worker -c Release --no-build
```

Install ffprobe and ffmpeg on PATH. Use a sandbox-capable Chromium runtime. For SMTP set EmailOutbox__Enabled=true, Smtp__Host, Smtp__Port, Smtp__From, and optional Smtp__User and Smtp__Password. Delivery requires STARTTLS. Development does not display codes in HTTP or logs. Compose reads .env, whereas native hosts use environment variables and standard .NET configuration. Do not expose clamd externally.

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

## Verification

```powershell
dotnet --info
dotnet tool restore
dotnet restore
dotnet build --configuration Release --no-restore
dotnet tool run dotnet-ef migrations has-pending-model-changes --project src/OurChapter.Infrastructure --configuration Release --no-build
$env:OC_BROWSER='C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
$env:OC_SCANNER='127.0.0.1'
$env:OC_OPENAPI=Join-Path $PWD 'docs/api/openapi-v1.json'
dotnet test --configuration Release --no-build
./scripts/update-api.ps1 -Document $env:OC_OPENAPI
dotnet list OurChapter.sln package --vulnerable --include-transitive --no-restore
```

Set OC_BROWSER and OC_SCANNER only when the native browser, FFmpeg and a running trusted ClamAV server are available. A standalone local test scanner can be started with `docker run --rm -d --name oc-test-scanner -p 127.0.0.1:3310:3310 clamav/clamav:1.5.4` if the port is free. Wait for the scanner to become healthy. Compose keeps its scanner on an internal network. Without the opt-ins, the browser experiment and/or full library workflow are skipped. Testcontainers creates a separate SQL Server 2022 container for the integration fixture. The fixture never targets the configured application database. Use scripts/verify.ps1 for a faster run without SQL Server and -IncludeSqlServerIntegration to include it.

CI restores tools and packages, builds Release, checks model drift, runs tests, publishes TRX and builds both images. CI does not deploy. Run docker compose config --quiet after setting the two required variables. Use docker compose down to stop local services without removing volumes. See [OC-MASTER-002 results](OC-MASTER-002.md) for local measurements.

## Additional opt-in checks

Use a separate temporary directory for synthetic fixtures. Install python-docx, pillow-heif, PyMuPDF and zxing-cpp in a development virtual environment. Run FFmpeg on PATH. In PowerShell with OC_BROWSER and OC_SCANNER set, run the following from the repository root.

```powershell
$env:OC_MEDIA_FIXTURES = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
python scripts/media-fixtures.py $env:OC_MEDIA_FIXTURES
$env:OC_REPORT_DIR = $env:OC_MEDIA_FIXTURES
$env:OC_TEST_COMPOSE_PROJECT = "oc002check"
docker compose -p $env:OC_TEST_COMPOSE_PROJECT build api worker scanner
dotnet test --configuration Release --no-build
python scripts/inspect-print.py
```

The Compose smoke test requires Docker Desktop with host.docker.internal. It uses one-off containers, binds a random loopback port and uses a separate database on the SQL Testcontainer. It stops the containers after probing readiness. The load test writes development-only plan XML and timings to OC_REPORT_DIR. Keep these outside version control.

The scanner image raises the stream and single-file ceilings to 512 MiB for the 500 MB video limit. Keep scanner limits in step with Storage__PhotoBytes, VideoBytes, AudioBytes, AttachmentBytes, VoiceSeconds, ChunkBytes and Batch. Storage__IdleHours controls incomplete upload cleanup, initially 48 hours. Terminal processing failures stay unavailable for retry. The health endpoint for platform operators checks batches of 250 objects.

For Web Push provide Push__AllowedHosts__0 and any additional exact HTTPS hosts, Push__Subject, Push__PublicKey and Push__PrivateKey from protected configuration to both processes. Use a VAPID key pair in URL-safe base64 format. Never put private keys in source control. Opt-in remains disabled with incomplete configuration. A 404 or 410 from the provider retires the subscription. Other transport failures follow the durable job retry policy. The provider test intercepts the HTTP request locally.
