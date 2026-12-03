param(
    [switch]$IncludeSqlServerIntegration
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    dotnet --info
    dotnet tool restore
    dotnet restore OurChapter.sln
    dotnet build OurChapter.sln --configuration Release --no-restore

    if ($IncludeSqlServerIntegration) {
        dotnet test OurChapter.sln --configuration Release --no-build
    }
    else {
        dotnet test OurChapter.sln `
            --configuration Release `
            --no-build `
            --filter "Category!=SqlServerIntegration"
    }

    dotnet tool run dotnet-ef migrations list `
        --project src/OurChapter/OurChapter.Infrastructure.EntityFrameworkCore.SqlServer `
        --startup-project src/OurChapter/OurChapter.Api `
        --no-connect
}
finally {
    Pop-Location
}
