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

Write-Host "1/5 Building Angular production frontend..." -ForegroundColor Cyan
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

Write-Host "2/5 Publishing OurChapter.Api (framework-dependent .NET 10 for Windows IIS)..." -ForegroundColor Cyan
if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }
New-Item -ItemType Directory -Path $publishDir -Force | Out-Null

Push-Location $backendRoot
try {
    dotnet publish src/OurChapter.Api/OurChapter.Api.csproj `
        -c Release `
        -r win-x64 `
        --self-contained false `
        -o $publishDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

    Write-Host "3/5 Staging Angular SPA assets into wwwroot and copying IIS web.config..." -ForegroundColor Cyan
    $wwwroot = Join-Path $publishDir "wwwroot"
    New-Item -ItemType Directory -Path $wwwroot -Force | Out-Null
    Copy-Item -Path (Join-Path $browserOut "*") -Destination $wwwroot -Recurse -Force
    Copy-Item -Path (Join-Path $backendRoot "deploy/monsterasp/web.config") -Destination (Join-Path $publishDir "web.config") -Force
    Copy-Item -Path (Join-Path $backendRoot "deploy/monsterasp/appsettings.MonsterAsp.template.json") -Destination (Join-Path $publishDir "appsettings.MonsterAsp.template.json") -Force
    # Remove development settings from the production artifact
    Remove-Item -LiteralPath (Join-Path $publishDir "appsettings.Development.json") -Force -ErrorAction SilentlyContinue

    Write-Host "4/5 Generating idempotent EF Core SQL migration script..." -ForegroundColor Cyan
    $sqlOut = Join-Path (Split-Path -Parent $publishDir) "migrate-ourchapter.sql"
    dotnet tool run dotnet-ef migrations script --idempotent `
        --project src/OurChapter.Infrastructure `
        --startup-project src/OurChapter.Api `
        --configuration Release `
        --no-build `
        -o $sqlOut
    if ($LASTEXITCODE -ne 0) { throw "EF migration script generation failed." }

    Write-Host "5/5 Verifying combined artifact hygiene..." -ForegroundColor Cyan
    $indexHtml = Get-Content -LiteralPath (Join-Path $wwwroot "index.html") -Raw
    if ($indexHtml -match "ocProof|localhost:5188") {
        throw "Development marker detected in published wwwroot/index.html."
    }
    $appConfig = Get-Content -LiteralPath (Join-Path $wwwroot "app-config.json") -Raw | ConvertFrom-Json
    if ($appConfig.apiBase -ne "/api/v1") {
        throw "Expected same-origin apiBase '/api/v1' in wwwroot/app-config.json, got '$($appConfig.apiBase)'."
    }
    foreach ($forbidden in @(".env", "appsettings.Production.json")) {
        if (Test-Path (Join-Path $publishDir $forbidden)) {
            throw "Secret file $forbidden must not be present in publish output."
        }
    }

    Write-Host ""
    Write-Host "Combined MonsterASP.NET publish artifact ready:" -ForegroundColor Green
    Write-Host "  Site root:        $publishDir"
    Write-Host "  SPA wwwroot:      $wwwroot"
    Write-Host "  Migration script: $sqlOut"
} finally { Pop-Location }
