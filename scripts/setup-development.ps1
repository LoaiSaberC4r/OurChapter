#requires -Version 7.4
using namespace System.Text.Json.Nodes
using namespace System.IO
param(
    [Parameter(Mandatory, ParameterSetName='New')][switch]$New,
    [Parameter(Mandatory, ParameterSetName='Migration')][switch]$Migrate,
    [Parameter(ParameterSetName='Migration')][switch]$RemoveSource
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$target = Join-Path $root 'appsettings.Development.local.json'
$source = Join-Path $root '.env'
$options = [JsonNodeOptions]@{ PropertyNameCaseInsensitive = $true }
$paths = @{
    MSSQL_SA_PASSWORD = 'LocalDocker:SqlSaPassword'
    OC_SIGNING_KEY = 'Security:SigningKey'
    PUBLIC_ORIGIN = 'PublicOrigin'
    EMAIL_ENABLED = 'EmailOutbox:Enabled'
    SMTP_HOST = 'Smtp:Host'
    SMTP_PORT = 'Smtp:Port'
    SMTP_USER = 'Smtp:User'
    SMTP_PASSWORD = 'Smtp:Password'
    SMTP_FROM = 'Smtp:From'
    SMTP_SECURITY = 'Smtp:Security'
    WORKER_MODE = 'LocalDocker:Worker:Mode'
    ConnectionStrings__Database = 'ConnectionStrings:Database'
    Storage__Root = 'Storage:Root'
    Keys__Path = 'Keys:Path'
}

function Read-LegacySettings {
    # Let Compose itself handle quoting, multiline values, escapes and expansion.
    # Only parse the explicit file in a fixed, inert model. Never start a container.
    $start = [Diagnostics.ProcessStartInfo]::new('docker')
    $start.WorkingDirectory = $root
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.StandardOutputEncoding = [Text.Encoding]::UTF8
    $start.Environment.Clear()
    foreach ($key in 'SystemRoot','PATH','HOME','USERPROFILE','ProgramFiles','LOCALAPPDATA','TEMP','TMP') {
        $value = [Environment]::GetEnvironmentVariable($key)
        if ($value) { $start.Environment[$key] = $value }
    }
    $start.Environment['COMPOSE_DISABLE_ENV_FILE'] = '1'
    foreach ($arg in 'compose','-p','ocmigration','-f','-','config','--format','json') {
        $start.ArgumentList.Add($arg)
    }
    $p = [Diagnostics.Process]::Start($start)
    $stdout = $p.StandardOutput.ReadToEndAsync()
    $stderr = $p.StandardError.ReadToEndAsync()
    $p.StandardInput.WriteLine('services: {values: {image: scratch, env_file: [.env]}}')
    $p.StandardInput.Close()
    $p.WaitForExit()
    if ($p.ExitCode -or $stderr.Result.Trim()) { throw 'Ambiguous expansion or parse failure.' }
    $values = [JsonNode]::Parse($stdout.Result)['services']['values']['environment']
    $entries = @{}
    foreach ($entry in $values.GetEnumerator()) {
        $name = $entry.Key
        if ($name -cnotmatch '^[A-Za-z_][A-Za-z0-9_]*$') { throw 'Unknown assignment.' }
        $script:affected = $name
        # Compose escapes literal dollars for re-interpolation in its rendered model.
        $assignments = [regex]::Matches($original, "(?m)^\s*(?:export\s+)?$name\s*[:=]")
        if ($assignments.Count -ne 1 -or $null -eq $entry.Value -or $name -cnotin $paths.Keys) {
            throw 'Unmapped or ambiguous entry.'
        }
        $value = $entry.Value.GetValue[string]().Replace('$$','$')
        switch -CaseSensitive ($name) {
            EMAIL_ENABLED {
                if ($value -notmatch '^(true|false)$') { throw 'Invalid boolean.' }
                $value = [bool]::Parse($value)
            }
            SMTP_PORT {
                if ($value -notmatch '^[0-9]+$' -or [int]$value -lt 1 -or [int]$value -gt 65535) { throw 'Invalid port.' }
                $value = [int]$value
            }
            WORKER_MODE {
                if ($value -notin 'Standalone','Disabled','Embedded') { throw 'Invalid worker mode.' }
            }
        }
        $entries[$paths[$name]] = $value
    }
    if (!$entries.Count) { throw 'Empty source.' }
    return $entries
}

function Merge-Setting([string]$path, $value, [switch]$Default) {
    $script:affected = $path
    $parent = $settings
    $segments = $path.Split(':')
    foreach ($segment in ($segments | Select-Object -SkipLast 1)) {
        if (!$parent.ContainsKey($segment)) { $parent[$segment] = [JsonObject]::new($options) }
        $parent = $parent[$segment]
        if ($parent -isnot [JsonObject]) { throw 'Ambiguous section.' }
    }
    $key = $segments[-1]
    $node = [JsonValue]::Create($value)
    if ($parent.ContainsKey($key)) {
        if (!$Default -and ![JsonNode]::DeepEquals($node, $parent[$key])) { throw 'Conflicting value.' }
    } else {
        $parent[$key] = $node
    }
}

function Test-UniqueKeys($node) {
    if ($node -is [JsonObject]) {
        # Force case-insensitive materialization, including nested sections.
        foreach ($entry in $node.GetEnumerator()) {
            if ($entry.Key.Contains(':')) { throw 'Flattened key.' }
            Test-UniqueKeys $entry.Value
        }
    } elseif ($node -is [JsonArray]) {
        foreach ($item in $node) { Test-UniqueKeys $item }
    }
}

$affected = 'private configuration'
$temp = "$target.$([guid]::NewGuid().ToString('N')).tmp"
try {
    foreach ($path in $source,$target) {
        if ((Test-Path -LiteralPath $path) -and ((Get-Item -Force -LiteralPath $path).Attributes -band [FileAttributes]::ReparsePoint)) {
            throw 'Unexpected link.'
        }
    }
    $existing = if ([File]::Exists($target)) { [File]::ReadAllText($target) }
    $base = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'OurChapter'
    if ($New) {
        $affected = 'Security:SigningKey'
        $secrets = if ($IsWindows) { Join-Path $env:APPDATA 'Microsoft/UserSecrets/OurChapter.Api/secrets.json' }
                   else { Join-Path $HOME '.microsoft/usersecrets/OurChapter.Api/secrets.json' }
        if ([File]::Exists($target) -or [File]::Exists($source) -or [File]::Exists($secrets) -or
            $env:Security__SigningKey -or $env:OC_SIGNING_KEY -or $env:OURCHAPTER_CONFIG_FILE -or $env:Configuration__ExternalFile) {
            throw 'Existing configuration.'
        }
        $settings = [JsonNode]::Parse([File]::ReadAllText((Join-Path $root 'appsettings.Development.local.example.json')), $options)
        $settings['Security']['SigningKey'] = [JsonValue]::Create([Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48)))
        $settings['Storage']['Root'] = [JsonValue]::Create((Join-Path $base 'objects'))
        $settings['Keys']['Path'] = [JsonValue]::Create((Join-Path $base 'keys'))
    } else {
        $settings = [JsonNode]::Parse(($existing ?? '{}'), $options)
        if ($settings -isnot [JsonObject]) { throw 'Invalid settings.' }
        Test-UniqueKeys $settings
        $affected = '.env'
        $original = [File]::ReadAllText($source, [Text.UTF8Encoding]::new($false, $true))
        $entries = Read-LegacySettings
        foreach ($entry in $entries.GetEnumerator()) { Merge-Setting $entry.Key $entry.Value }
        Merge-Setting 'Storage:Root' (Join-Path $base 'objects') -Default
        Merge-Setting 'Keys:Path' (Join-Path $base 'keys') -Default
        $affected = 'Storage:Root / Keys:Path'
        if ([string]::IsNullOrWhiteSpace($settings['Storage']['Root'].GetValue[string]()) -or
            [string]::IsNullOrWhiteSpace($settings['Keys']['Path'].GetValue[string]())) { throw 'Missing private paths.' }
        $affected = 'Security:SigningKey'
        if ([Convert]::FromBase64String($settings['Security']['SigningKey'].GetValue[string]()).Length -lt 32) { throw 'Invalid key.' }
        $affected = 'ConnectionStrings:Database / LocalDocker:SqlSaPassword'
        if ([string]::IsNullOrWhiteSpace($settings['ConnectionStrings']?['Database']?.GetValue[string]()) -and
            [string]::IsNullOrWhiteSpace($settings['LocalDocker']?['SqlSaPassword']?.GetValue[string]())) {
            throw 'Missing database.'
        }
    }

    $affected = 'private configuration'
    if ($RemoveSource) {
        # Separate, verification-only pass after the developer has tested the hosts.
        if (!$existing -or ![JsonNode]::DeepEquals($settings, [JsonNode]::Parse([File]::ReadAllText($target), $options)) -or
            !$original.Equals([File]::ReadAllText($source), [StringComparison]::Ordinal)) { throw 'Source or destination changed.' }
        Remove-Item -LiteralPath $source -Force
        Write-Host 'Verified migrated values and removed the original .env.'
        return
    }
    $json = $settings.ToJsonString([Text.Json.JsonSerializerOptions]@{WriteIndented=$true})
    $create = [FileStreamOptions]@{Mode='CreateNew'; Access='Write'; Share='None'}
    if (!$IsWindows) { $create.UnixCreateMode = [UnixFileMode]'UserRead, UserWrite' }
    $stream = [File]::Open($temp, $create)
    try {
        $bytes = [Text.Encoding]::UTF8.GetBytes($json)
        $stream.Write($bytes, 0, $bytes.Length)
        $stream.Flush($true)
    } finally { $stream.Dispose() }
    if (![JsonNode]::DeepEquals($settings, [JsonNode]::Parse([File]::ReadAllText($temp), $options))) { throw 'Round trip failed.' }
    if ($null -ne $existing) {
        if (!$existing.Equals([File]::ReadAllText($target), [StringComparison]::Ordinal)) { throw 'Concurrent edit.' }
        [File]::Replace($temp, $target, [NullString]::Value)
    } else { [File]::Move($temp, $target) }
    Write-Host 'Created or verified appsettings.Development.local.json. Check your SQL target before running EF.'
} catch {
    throw "Setup stopped. Check $affected for missing, ambiguous or conflicting settings. No source was removed."
} finally {
    if ([File]::Exists($temp)) { Remove-Item -LiteralPath $temp -Force }
}
