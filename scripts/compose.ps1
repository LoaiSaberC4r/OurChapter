#requires -Version 7.4
param(
    [ValidateSet('up', 'down', 'build', 'stop', 'ps', 'config')][string]$Action = 'up',
    [string]$Project = 'ourchapter',
    [ValidateSet('sqlserver', 'api', 'worker')][string[]]$Services,
    [switch]$Build
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$file = Join-Path $root 'appsettings.Development.local.json'
try {
    # Keep strings literal, including credentials that look like ISO timestamps.
    $settings = [Text.Json.Nodes.JsonNode]::Parse([IO.File]::ReadAllText($file),
        [Text.Json.Nodes.JsonNodeOptions]@{ PropertyNameCaseInsensitive = $true })
} catch { throw 'Cannot read appsettings.Development.local.json.' }

# Only the child inherits these overrides. Allow direct CI injection to win.
$start = [Diagnostics.ProcessStartInfo]::new('docker')
$start.WorkingDirectory = $root
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.Environment['COMPOSE_DISABLE_ENV_FILE'] = '1'
$null = $start.Environment.Remove('COMPOSE_ENV_FILES')
$values = @{
    MSSQL_SA_PASSWORD = $settings['LocalDocker']?['SqlSaPassword']
    OC_SIGNING_KEY = $settings['Security']?['SigningKey']
    LOCAL_SQL_DATABASE = $settings['LocalDocker']?['Database']
    WORKER_MODE = $settings['LocalDocker']?['Worker']?['Mode']
    PUBLIC_ORIGIN = $settings['PublicOrigin']
    EMAIL_ENABLED = $settings['EmailOutbox']?['Enabled']
    SMTP_HOST = $settings['Smtp']?['Host']
    SMTP_PORT = $settings['Smtp']?['Port']
    SMTP_SECURITY = $settings['Smtp']?['Security']
    SMTP_FROM = $settings['Smtp']?['From']
    SMTP_USER = $settings['Smtp']?['User']
    SMTP_PASSWORD = $settings['Smtp']?['Password']
}
foreach ($key in $values.Keys) {
    if (!$start.Environment.ContainsKey($key) -and $null -ne $values[$key]) {
        $start.Environment[$key] = [string]$values[$key]
    }
}
foreach ($arg in 'compose', '-f', 'docker-compose.yml', '-p', $Project, $Action) {
    $start.ArgumentList.Add($arg)
}
if ($Action -eq 'up') {
    $start.ArgumentList.Add('-d')
    if ($Build) { $start.ArgumentList.Add('--build') }
}
if ($Action -eq 'config') { $start.ArgumentList.Add('--quiet') }
foreach ($service in $Services) { $start.ArgumentList.Add($service) }
$process = [Diagnostics.Process]::Start($start)
$process.WaitForExit()
exit $process.ExitCode
