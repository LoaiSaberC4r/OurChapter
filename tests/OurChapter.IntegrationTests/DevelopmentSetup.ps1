#requires -Version 7.4
# Exercise the actual setup script in a disposable directory. No daemon or running services needed.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$scratch = [IO.Directory]::CreateTempSubdirectory('oc-setup-')
try {
    $scripts = New-Item -ItemType Directory -Path (Join-Path $scratch.FullName 'scripts')
    $script = Join-Path $scripts 'setup-development.ps1'
    Copy-Item -LiteralPath (Join-Path $root 'scripts/setup-development.ps1') -Destination $script
    Copy-Item -LiteralPath (Join-Path $root 'appsettings.Development.local.example.json') -Destination $scratch.FullName
    $file = Join-Path $scratch.FullName 'appsettings.Development.local.json'
    $source = Join-Path $scratch.FullName '.env'

    function Test-Rejected([hashtable]$Arguments) {
        $before = [IO.File]::ReadAllText($file)
        $rejected = $false
        try { & $script @Arguments } catch { $rejected = $true }
        if (!$rejected -or $before -cne [IO.File]::ReadAllText($file)) { throw 'Unsafe overwrite.' }
    }

    # Do not consult a developer's actual secrets file on first run.
    $start = [Diagnostics.ProcessStartInfo]::new('pwsh')
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.Environment['APPDATA'] = $scratch.FullName
    $start.Environment['HOME'] = $scratch.FullName
    foreach ($key in 'Security__SigningKey','OC_SIGNING_KEY','OURCHAPTER_CONFIG_FILE','Configuration__ExternalFile') {
        $null = $start.Environment.Remove($key)
    }
    foreach ($arg in '-NoProfile','-File',$script,'-New') { $start.ArgumentList.Add($arg) }
    $process = [Diagnostics.Process]::Start($start)
    $process.WaitForExit()
    if ($process.ExitCode) { throw 'First run failed.' }
    $first = Get-Content -Raw -LiteralPath $file | ConvertFrom-Json
    if ([Convert]::FromBase64String($first.Security.SigningKey).Length -ne 48) { throw 'Invalid generated key.' }
    Test-Rejected @{ New=$true }
    [IO.File]::WriteAllText($file, '{"Other":{"Preserve":[1,2,3]},"Worker":{"Mode":"Embedded"}}')
    $original = @'
MSSQL_SA_PASSWORD='  $test;=one#  '
EMAIL_ENABLED=true
SMTP_PORT=2525
SMTP_HOST=localhost
SMTP_FROM=test@example.test
SMTP_USER='it\'s=me'
SMTP_PASSWORD=" double$$dollar;=\"quoted\" "
PUBLIC_ORIGIN=https://example.test
WORKER_MODE=Disabled
Storage__Root='/private folder/objects'
Keys__Path='/private folder/keys'
ConnectionStrings__Database='Server=offline.invalid;Database=Synthetic;Integrated Security=True'
'@
    $original += [Environment]::NewLine + "OC_SIGNING_KEY=$($first.Security.SigningKey)"
    [IO.File]::WriteAllText($source, $original)
    & $script -Migrate
    & $script -Migrate
    $json = Get-Content -Raw -LiteralPath $file | ConvertFrom-Json
    if ($json.Other.Preserve.Count -ne 3 -or $json.Worker.Mode -cne 'Embedded' -or
        $json.LocalDocker.Worker.Mode -cne 'Disabled' -or $json.Security.SigningKey -cne $first.Security.SigningKey -or
        $json.LocalDocker.SqlSaPassword -cne '  $test;=one#  ' -or $json.Smtp.Password -cne ' double$dollar;="quoted" ' -or
        $json.Smtp.User -cne "it's=me" -or $json.Smtp.Host -cne 'localhost' -or $json.Smtp.From -cne 'test@example.test' -or
        $json.PublicOrigin -cne 'https://example.test' -or $json.Smtp.Port -isnot [long] -or $json.Smtp.Port -ne 2525 -or
        $json.EmailOutbox.Enabled -isnot [bool] -or !$json.EmailOutbox.Enabled -or
        $json.Keys.Path -cne '/private folder/keys' -or $json.Storage.Root -cne '/private folder/objects' -or
        $json.ConnectionStrings.Database -cne 'Server=offline.invalid;Database=Synthetic;Integrated Security=True') {
        throw 'Incorrect round trip.'
    }

    foreach ($bad in 'UNKNOWN_SETTING=1','SMTP_PORT=123','SMTP_HOST="unterminated') {
        [IO.File]::WriteAllText($source, $original + [Environment]::NewLine + $bad)
        Test-Rejected @{ Migrate=$true; RemoveSource=$true }
        if (![IO.File]::Exists($source)) { throw 'Unsafe deletion.' }
    }
    [IO.File]::WriteAllText($source, $original.Replace('localhost','different'))
    Test-Rejected @{ Migrate=$true; RemoveSource=$true }
    if (![IO.File]::Exists($source)) { throw 'Conflicting source deleted.' }
    [IO.File]::WriteAllText($source, $original)
    & $script -Migrate -RemoveSource
    if ([IO.File]::Exists($source) -or ![IO.File]::Exists($file)) { throw 'Removal failed.' }
    Write-Host 'Setup and migration checks passed.'
} finally {
    $scratch.Delete($true)
}
