param([switch]$IncludeSqlServerIntegration)
$ErrorActionPreference = "Stop"
Push-Location (Split-Path -Parent $PSScriptRoot)
function Invoke-DotnetChecked {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args[0]) failed" }
}
try {
    Invoke-DotnetChecked --info
    Invoke-DotnetChecked tool restore
    Invoke-DotnetChecked restore
    Invoke-DotnetChecked build --configuration Release --no-restore
    Invoke-DotnetChecked ef migrations has-pending-model-changes --project src/OurChapter.Infrastructure --configuration Release --no-build '--' --ConnectionStrings:Database "Server=offline.invalid;Database=ModelOnly;Integrated Security=True"
    if ($IncludeSqlServerIntegration) {
        Invoke-DotnetChecked test --configuration Release --no-build
    } else {
        Invoke-DotnetChecked test --configuration Release --no-build --filter "Category!=SqlServerIntegration"
    }
} finally { Pop-Location }
