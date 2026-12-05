using namespace System.IO.Compression

[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('win-x64', 'osx-x64', 'osx-arm64')][string]$RuntimeIdentifier,
    [Parameter(Mandatory)][string]$PackageRoot,
    [Parameter(Mandatory)][string]$NativeArchive,
    [Parameter(Mandatory)][string]$ArchivePath,
    [string]$ManifestPath = (Join-Path $PSScriptRoot '../../recomplauncher.json')
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$manifestName = 'recomplauncher.json'
$ManifestPath = [IO.Path]::GetFullPath($ManifestPath)
$ArchivePath = [IO.Path]::GetFullPath($ArchivePath)
if ([IO.Path]::GetFileName($ManifestPath) -cne $manifestName) {
    throw "The RecompLauncher manifest must be named $manifestName."
}
$program = switch ($RuntimeIdentifier) {
    'win-x64' { 'Data/Memoria.FF8.exe' }
    default { 'Memoria.FF8.app/Contents/Resources/Data/Memoria.FF8' }
}
$manifest = Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json
if ($manifest.format -ne 1 -or $manifest.start.program -cnotcontains $program -or !(Test-Path -LiteralPath (Join-Path $PackageRoot $program) -PathType Leaf)) {
    throw "The RecompLauncher manifest or $RuntimeIdentifier payload is missing the launch program $program."
}

if ($RuntimeIdentifier -eq 'win-x64') {
    # Frozen Windows updaters reject root JSON.
    [IO.File]::Copy($NativeArchive, $ArchivePath)
    $zip = [ZipFile]::Open($ArchivePath, [ZipArchiveMode]::Update)
    try {
        $null = [ZipFileExtensions]::CreateEntryFromFile($zip, $ManifestPath, $manifestName)
    }
    finally {
        $zip.Dispose()
    }
}
else {
    & /usr/bin/tar --no-mac-metadata -a -cf $ArchivePath -C $PackageRoot 'Memoria.FF8.app' -C ([IO.Path]::GetDirectoryName($ManifestPath)) $manifestName
    if ($LASTEXITCODE -ne 0) {
        throw 'Creating the RecompLauncher macOS ZIP failed.'
    }
}

$zip = [ZipFile]::OpenRead($ArchivePath)
try {
    $programEntry = $zip.GetEntry($program)
    if ($null -eq $zip.GetEntry($manifestName) -or $null -eq $programEntry) {
        throw "The RecompLauncher ZIP is missing $manifestName or $program."
    }
    if ($RuntimeIdentifier -like 'osx-*' -and (($programEntry.ExternalAttributes -shr 16) -band 0x1ff) -ne 493) {
        throw "The RecompLauncher ZIP did not preserve the executable mode for $program."
    }
}
finally {
    $zip.Dispose()
}
