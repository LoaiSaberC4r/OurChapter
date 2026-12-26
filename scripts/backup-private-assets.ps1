param(
    [Parameter(Mandatory)][string]$StorageRoot,
    [Parameter(Mandatory)][string]$KeysPath,
    [Parameter(Mandatory)][string]$OutputDirectory
)
$ErrorActionPreference = "Stop"

$storage = (Resolve-Path $StorageRoot).Path
$keys = (Resolve-Path $KeysPath).Path
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$dest = (Resolve-Path $OutputDirectory).Path

$stamp = (Get-Date).ToUniversalTime().ToString("yyyyMMdd-HHmmssZ")
$storageZip = Join-Path $dest "ourchapter-storage-$stamp.zip"
$keysZip = Join-Path $dest "ourchapter-keys-$stamp.zip"

Write-Host "Archiving private media objects (excluding volatile .tmp/.render/.part files)..." -ForegroundColor Cyan
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$archive = [IO.Compression.ZipFile]::Open($storageZip, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($file in Get-ChildItem -LiteralPath $storage -File) {
        if ($file.Extension -in @(".tmp", ".render", ".part")) { continue }
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $file.Name, [IO.Compression.CompressionLevel]::NoCompression) | Out-Null
    }
} finally { $archive.Dispose() }

Write-Host "Archiving Data Protection key ring (escrow separately from storage and DB backups)..." -ForegroundColor Cyan
[IO.Compression.ZipFile]::CreateFromDirectory($keys, $keysZip, [IO.Compression.CompressionLevel]::Optimal, $false)

Write-Host "Done:" -ForegroundColor Green
Write-Host "  Media archive: $storageZip"
Write-Host "  Keys archive:  $keysZip"
Write-Host "  Reminder: Download the corresponding SQL Server .bak from MonsterASP.NET Control Panel and encrypt archives offline before off-site storage."
