param([Parameter(Mandatory)][string]$Document)
$ErrorActionPreference = "Stop"
$directory = Join-Path (Split-Path -Parent $PSScriptRoot) "docs/api"
$json = Get-Content -LiteralPath $Document -Raw -Encoding utf8
$spec = $json | ConvertFrom-Json -AsHashtable
foreach ($match in [regex]::Matches($json, '"\$ref"\s*:\s*"([^"]+)"')) {
    $pointer = $match.Groups[1].Value
    if (!$pointer.StartsWith('#/')) {throw "Unexpected external reference $pointer"}
    $item = $spec
    foreach ($part in $pointer.Substring(2).Split('/')) {
        $item = $item[$part.Replace('~1','/').Replace('~0','~')]
        if ($null -eq $item) {throw "Unresolved reference $pointer"}
    }
}
function Get-OperationAccess([string]$method,[string]$path) {
    switch -Regex ($path) {
        '/auth/(register|login|refresh|verify/|reset/)' {return "Anonymous"}
        '/admin/(permissions|accounts/\{id\}/permissions)' {return "permissions.manage"}
        '/admin/backups' {return "backup.manage"}
        '/admin/search' {return "search.manage"}
        '/admin/security' {return "security.read"}
        '/admin/storage' {return "storage.manage"}
        '/admin/accounts' {return "accounts.manage"}
        '/admin/catalog' {return "catalog.manage"}
        '/admin/support' {return "support.manage"}
        '/admin/couples' {return "couples.read"}
        '/admin/settings' {return "settings.manage"}
        '/admin/(stats|statistics|health)' {return "platform.read"}
        '/admin/audit' {return "audit.read"}
        '/admin/jobs/\{id\}/retry' {return "jobs.retry"}
        '/admin/jobs' {return "jobs.manage"}
        '/(imports|search/saved|books/generation/jobs|memories/(bulk-operations|filters))' {return "Requester and active membership"}
        '/notifications/\{id\}/target$' {return "Recipient and current target access"}
        '/privacy/\{id\}' {return "Claimant only"}
        '/(account|auth/logout|locale|catalog|notifications|support|me/(permissions|features)$)' {return "Account"}
        '/books/playback$' {return "Account"}
        '/media/\{id\}/dependencies$' {return "Space member"}
        '^/api/v1/media' {return "Owner or authorized member"}
        '/exports' {return "Requester and source access"}
        '/invitations/(accept|reject)' {return "Matching verified account"}
        '/space$' {if ($method -eq 'post') {return "Unpaired account"}}
        '/capsules' {return "Member and capsule policy"}
    }
    return "Active membership or pending founder"
}
function Get-ContractLabel($schema) {
    if (!$schema) {return "—"}
    if ($schema.'$ref') {return $schema.'$ref'.Split('/')[-1]}
    if ($schema.items) {return (Get-ContractLabel $schema.items)+'[]'}
    if ($schema.type) {return $schema.type -join ' or '}
    return "JSON"
}
$rows = foreach ($path in $spec.paths.Keys | Sort-Object) {
    foreach ($verb in $spec.paths[$path].Keys) {
        $op = $spec.paths[$path][$verb]
        $access = Get-OperationAccess $verb $path
        $body = Get-ContractLabel $op.requestBody.content.'application/json'.schema
        $parameters = ($op.parameters | ForEach-Object {$_.name}) -join ', '
        if ($parameters) {$body += " ($parameters)"}
        $status = @($op.responses.Keys | Where-Object {$_ -match '^2\d\d$'})[0]
        if (!$status) {throw "Missing success response for $verb $path"}
        $output = Get-ContractLabel $op.responses[$status].content.'application/json'.schema
        if ($verb -eq 'put' -and $path -match '/uploads/') {$body = "bytes (id, offset)"}
        if ($verb -eq 'post' -and $path -eq '/api/v1/imports') {$body = "bytes (operation, format)"}
        if ($verb -eq 'post' -and $path -eq '/api/v1/admin/catalog/assets') {$body = "bytes (kind, rightsConfirmed, fileName)"}
        if ($verb -eq 'get' -and $path -match '(/download|/image|/media/\{id\}|/media/\{file\}|/catalog/assets/\{id\})$') {$output = "stream"}
        if ($path -eq '/api/v1/categories/default-image') {$output = "image/svg+xml"}
        if ($op.responses.Contains("206")) {$status = "200/206"}
        "| $($verb.ToUpperInvariant()) | $path | $access | $body | $status $output |"
    }
}
if ($rows.Count -ne 226) {throw "Unexpected v1 operation count $($rows.Count)"}
@("# REST operation inventory", "", "The $($rows.Count) operations below are generated from the test host. Parameter names appear in parentheses. See README.md for validation, errors, visibility, transport and lifecycle rules.", "", "| Method | Route | Required access | Input | Success |","|---|---|---|---|---|") + $rows |
    Set-Content (Join-Path $directory 'Operations.md') -Encoding utf8
$target = Join-Path $directory 'openapi-v1.json'
if ((Resolve-Path -LiteralPath $Document).Path -ne $target) {Copy-Item -LiteralPath $Document -Destination $target}
