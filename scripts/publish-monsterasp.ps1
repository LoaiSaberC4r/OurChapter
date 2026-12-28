param(
    [Parameter(Mandatory)][string]$FrontendPath,
    [string]$OutputDir = "",
    [string]$NodeBinDir = "",
    [switch]$SkipFrontendBuild
)
$ErrorActionPreference = "Stop"
Remove-Item Env:Platform -ErrorAction SilentlyContinue

$backendRoot = (Resolve-Path (Split-Path -Parent $PSScriptRoot)).Path
$frontendRoot = (Resolve-Path $FrontendPath).Path
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $backendRoot "artifacts/monsterasp-publish"
}
$publishDir = [IO.Path]::GetFullPath($OutputDir)

if (-not [string]::IsNullOrWhiteSpace($NodeBinDir)) {
    $env:PATH = "$((Resolve-Path $NodeBinDir).Path);$env:PATH"
}

Write-Host "1/5 Preparing Angular production frontend..." -ForegroundColor Cyan
if (-not $SkipFrontendBuild) {
    Push-Location $frontendRoot
    try {
        npm run build:prod
        if ($LASTEXITCODE -ne 0) { throw "Frontend production build failed." }
    } finally { Pop-Location }
}
$browserOut = Join-Path $frontendRoot "dist/frontend/browser"
if (-not (Test-Path (Join-Path $browserOut "index.html"))) {
    throw "Expected compiled Angular browser output at $browserOut"
}
if (Get-ChildItem -LiteralPath $browserOut -Recurse -File -Force | Where-Object {
    $_.Name -match '^\.env($|\.)|^secrets\.json$|^appsettings.*\.json'
}) { throw 'Private configuration files must never be staged under wwwroot.' }

Write-Host "2/5 Publishing OurChapter.Api (framework-dependent .NET 10 for Windows IIS)..." -ForegroundColor Cyan
if (Test-Path -LiteralPath $publishDir) {
    if (Get-ChildItem -LiteralPath $publishDir -Force | Select-Object -First 1) {
        throw "Choose a clean, empty staging directory. Existing releases are never deleted."
    }
} else { New-Item -ItemType Directory -Path $publishDir | Out-Null }

Push-Location $backendRoot
try {
    dotnet publish src/OurChapter.Api/OurChapter.Api.csproj `
        -c Release `
        -r win-x64 `
        --self-contained false -p:DebugType=None -p:DebugSymbols=false `
        -o $publishDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }
    if (!(Test-Path -LiteralPath (Join-Path $publishDir "appsettings.json") -PathType Leaf)) {
        throw "Required appsettings.json is missing from the site root."
    }

    Write-Host "3/5 Staging Angular SPA assets into wwwroot and copying IIS web.config..." -ForegroundColor Cyan
    $wwwroot = Join-Path $publishDir "wwwroot"
    if ((Test-Path -LiteralPath $wwwroot) -and (Get-ChildItem -LiteralPath $wwwroot -Force | Select-Object -First 1)) {
        throw "Unexpected server static assets before Angular staging."
    }
    New-Item -ItemType Directory -Path $wwwroot -Force | Out-Null
    Copy-Item -Path (Join-Path $browserOut "*") -Destination $wwwroot -Recurse -Force
    Copy-Item -Path (Join-Path $backendRoot "deploy/monsterasp/web.config") -Destination (Join-Path $publishDir "web.config") -Force
    Copy-Item -Path (Join-Path $backendRoot "deploy/monsterasp/appsettings.MonsterAsp.template.json") -Destination (Join-Path $publishDir "appsettings.MonsterAsp.template.json") -Force
    # Remove development settings from the production artifact
    Get-ChildItem -Path $publishDir -Filter "appsettings.Development*.json" -File -ErrorAction SilentlyContinue | Remove-Item -Force

    Write-Host "4/5 Generating idempotent EF Core SQL migration script..." -ForegroundColor Cyan
    $sqlOut = Join-Path (Split-Path -Parent $publishDir) "migrate-ourchapter.sql"
    dotnet ef migrations script --idempotent `
        --project src/OurChapter.Infrastructure `
        --startup-project src/OurChapter.Api `
        --configuration Release `
        -o $sqlOut -- --environment Production --ConnectionStrings:Database "Server=offline.invalid;Database=ScriptOnly;Integrated Security=True"
    if ($LASTEXITCODE -ne 0) { throw "EF migration script generation failed." }

    Write-Host "5/5 Verifying combined artifact hygiene and IIS web.config..." -ForegroundColor Cyan
    $indexHtml = Get-Content -LiteralPath (Join-Path $wwwroot "index.html") -Raw
    if ($indexHtml -match "ocProof|localhost:5188") {
        throw "Development marker detected in published wwwroot/index.html."
    }
    $appConfig = Get-Content -LiteralPath (Join-Path $wwwroot "app-config.json") -Raw | ConvertFrom-Json
    if ($appConfig.apiBase -ne "/api/v1") {
        throw "Expected same-origin apiBase '/api/v1' in wwwroot/app-config.json."
    }
    foreach ($forbidden in @(".env", "appsettings.Production.json", "appsettings.Development.json")) {
        if (Test-Path (Join-Path $publishDir $forbidden)) {
            throw "Forbidden file $forbidden must not be present in publish output."
        }
    }
    $testArtifacts = Get-ChildItem -Path $publishDir -Recurse -File -Force | Where-Object {
        $_.Name -match '^appsettings\..*\.(local|private)\.json' -or
        $_.Name -match '\.(map|pdb|dmp|nettrace|gcdump|har|trx|log|pfx|pem|key|sql|bak|tmp|render|original|pdf|heic|mp4|wav)$|^\.env($|\.)|^secrets\.json$|^appsettings\.(Development|Production)' -or (
            $_.FullName -notlike "*\.playwright\*" -and $_.Name -match 'Tests\.dll$|xunit|\.spec\.'
        )
    }
    if ($testArtifacts) {
        throw "Unexpected test or source-map artifacts in publish output: $($testArtifacts.Name -join ', ')"
    }
    $worker = Join-Path $wwwroot "push-worker.js"
    if (!(Test-Path -LiteralPath $worker) -or (Get-Content -LiteralPath $worker -Raw) -match "caches\.|addEventListener\(['`"]fetch") {
        throw "Push worker missing or unexpectedly intercepting requests."
    }
    [xml]$webConfigXml = Get-Content -LiteralPath (Join-Path $publishDir "web.config") -Raw
    if ($webConfigXml.SelectNodes("//webSockets").Count -gt 0) {
        throw "Invalid IIS <webSockets> section detected in published web.config."
    }
    if ($webConfigXml.SelectNodes("//hiddenSegments/add[@segment='backups']").Count -gt 0) {
        throw "Published web.config must not block the 'backups' segment (/api/v1/admin/backups)."
    }
    $appDataNodes = @($webConfigXml.SelectNodes("//hiddenSegments/*[@segment='App_Data']") | ForEach-Object { $_.LocalName })
    if ($appDataNodes.Count -lt 2 -or $appDataNodes[0] -ne "remove" -or $appDataNodes[1] -ne "add") {
        throw "Published web.config must remove App_Data before re-adding it to prevent IIS 500.19 duplicates."
    }
    $aspNetCore = $webConfigXml.SelectSingleNode("//aspNetCore")
    if (-not $aspNetCore -or $aspNetCore.GetAttribute("hostingModel") -ne "inprocess") {
        throw "Published web.config must configure AspNetCoreModuleV2 with hostingModel='inprocess'."
    }
    if (-not (Test-Path $sqlOut) -or (Get-Item $sqlOut).Length -lt 512) {
        throw "Generated EF Core migration script is missing or unexpectedly empty."
    }

    Write-Host ""
    Write-Host "Combined MonsterASP.NET publish artifact ready:" -ForegroundColor Green
    Write-Host "  Site root:        $publishDir"
    Write-Host "  SPA wwwroot:      $wwwroot"
    Write-Host "  Migration script: $sqlOut"
} finally { Pop-Location }
