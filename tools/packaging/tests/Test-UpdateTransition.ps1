[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ArchivePath,
    [Parameter(Mandatory)][ValidateSet('win-x64', 'linux-x64', 'osx-x64', 'osx-arm64')][string]$RuntimeIdentifier,
    [Parameter(Mandatory)][ValidateSet('Bridge', 'Modern')][string]$DistributionFormat,
    [Parameter(Mandatory)][string]$ExpectedBuildId,
    [string]$PreviousArchivePath,
    [string]$Updater
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$archive = (Get-Item -LiteralPath $ArchivePath).FullName
$work = [IO.Directory]::CreateTempSubdirectory('memoria-update-transition-').FullName
$mac = $RuntimeIdentifier.StartsWith('osx-', [StringComparison]::Ordinal)
$windows = $RuntimeIdentifier -ceq 'win-x64'
$historical = @{
    'win-x64' = 'a051f95cab599c2d9df75505bd1583ec8235c6e06795c5f44bd94a9f81cae2fa'
    'linux-x64' = '20f2cc5f285bc3c5cbf4d192bbc1302847e1128f5de041c0d34bd73591a847ca'
    'osx-x64' = '77ed6422938d5683ff270829cb51a4528a717831367f996419dc3b2962e24c5c'
    'osx-arm64' = '338dc26c1a822952874d92cc1d55a4810a05156a2030072f86eaa9c0388a80cc'
}

function Expand-TestPackage([string]$File, [string]$Directory) {
    $null = [IO.Directory]::CreateDirectory($Directory)
    if ($windows) {
        [IO.Compression.ZipFile]::ExtractToDirectory($File, $Directory)
    }
    elseif ($File.EndsWith('.zip', [StringComparison]::OrdinalIgnoreCase)) {
        & unzip -q $File -d $Directory
        if ($LASTEXITCODE) { throw "Cannot extract test ZIP: $File" }
    }
    else {
        & tar -xzf $File -C $Directory
        if ($LASTEXITCODE) { throw "Cannot extract test tarball: $File" }
    }
}

try {
    $previous = $PreviousArchivePath
    if (!$previous) {
        $extension = if ($windows) { 'zip' } else { 'tar.gz' }
        $name = "Memoria-FF8-$RuntimeIdentifier.$extension"
        $previous = Join-Path $work $name
        & curl --fail --location --silent --show-error --retry 3 --output $previous "https://github.com/Albeoris/Memoria.FF8/releases/download/v0.10.2/$name"
        if ($LASTEXITCODE) { throw "Cannot download v0.10.2 for $RuntimeIdentifier." }
    }
    $previous = (Get-Item -LiteralPath $previous).FullName
    if (($DistributionFormat -ceq 'Bridge' -or !$PreviousArchivePath) -and (Get-FileHash -LiteralPath $previous).Hash -ne $historical[$RuntimeIdentifier]) {
        throw 'Historical release fixture digest mismatch.'
    }
    $installed = Join-Path $work 'previous install'
    Expand-TestPackage $previous $installed
    $root = if ($mac) { Join-Path $installed 'Memoria.FF8.app' } else { $installed }
    $inventory = if ($mac) { Join-Path $root 'Contents/Resources/Data/distribution.json' } else { Join-Path $root 'Data/distribution.json' }
    $oldBuild = (Get-Content -Raw -LiteralPath $inventory | ConvertFrom-Json).BuildId
    if ($oldBuild -ceq $ExpectedBuildId) { throw 'The transition fixture and candidate need different build IDs.' }

    $userFile = if ($mac) { Join-Path $installed 'player-note.txt' } else { Join-Path $root 'Mods/player-note.txt' }
    $null = [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($userFile))
    [IO.File]::WriteAllText($userFile, 'player file survives upgrade')
    if ($DistributionFormat -ceq 'Bridge' -or $PreviousArchivePath) {
        $sdkVersion = (& dotnet --version).Trim()
        $sdkEntry = & dotnet --list-sdks | Where-Object { $_.StartsWith("$sdkVersion [", [StringComparison]::Ordinal) } | Select-Object -First 1
        if (!$sdkEntry) { throw "Cannot find .NET SDK $sdkVersion." }
        $sdkDirectory = $sdkEntry.Substring($sdkVersion.Length + 2).TrimEnd(']')
        $hostModel = Join-Path $sdkDirectory "$sdkVersion/Microsoft.NET.HostModel.dll"
    }
    if ($DistributionFormat -ceq 'Bridge') {
        $layout = & (Join-Path $PSScriptRoot '../Get-DistributionLayout.ps1') -RuntimeIdentifier $RuntimeIdentifier -DistributionFormat Bridge
        & dotnet run --file (Join-Path $PSScriptRoot 'Run-ReleasedUpdater.cs') -- $root $archive $RuntimeIdentifier $hostModel $ExpectedBuildId $layout.Label $work $DistributionFormat
        if ($LASTEXITCODE) { throw 'The shipped v0.10.2 updater rejected or failed to install the bridge.' }
    }
    else {
        if (!$Updater) { throw 'The modern package receipt must supply its updater entry.' }
        $source = Join-Path $work 'extracted candidate'
        if ($PreviousArchivePath) {
            & dotnet run --file (Join-Path $PSScriptRoot 'Run-ReleasedUpdater.cs') -- $root $archive $RuntimeIdentifier $hostModel $ExpectedBuildId $Updater $source $DistributionFormat
            if ($LASTEXITCODE) { throw 'The packaged bridge could not verify and extract the modern updater.' }
        }
        else {
            # The first modern nightly can precede publication of the bridge.
            Expand-TestPackage $archive $source
        }
        $executable = [IO.Path]::GetFullPath((Join-Path $source $Updater))
        if (![IO.Path]::GetRelativePath($source, $executable).Equals($Updater.Replace('/', [IO.Path]::DirectorySeparatorChar), [StringComparison]::Ordinal) -or $Updater.StartsWith('..')) {
            throw 'Invalid updater path in package receipt.'
        }
        $start = [Diagnostics.ProcessStartInfo]::new($executable)
        $start.UseShellExecute = $false
        $start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
        foreach ($argument in @('--install-update-v2', $root, $RuntimeIdentifier, $ExpectedBuildId)) {
            $start.ArgumentList.Add($argument)
        }
        $process = [Diagnostics.Process]::Start($start)
        try {
            if (!$process.WaitForExit(300000)) {
                $process.Kill($true)
                $process.WaitForExit()
                throw 'Timed out waiting for the packaged updater.'
            }
            if ($process.ExitCode) { throw "The packaged updater exited with code $($process.ExitCode)." }
        }
        finally {
            $process.Dispose()
        }
    }
    if ((Get-Content -Raw -LiteralPath $inventory | ConvertFrom-Json).BuildId -cne $ExpectedBuildId -or [IO.File]::ReadAllText($userFile) -cne 'player file survives upgrade') {
        throw 'The installed build or retained user file does not match the requested transition.'
    }
    if ($mac) {
        & /usr/bin/codesign --verify --deep --strict $root
        if ($LASTEXITCODE) { throw 'The installed bundle failed signature verification.' }
    }
    Write-Host "Verified native $RuntimeIdentifier update $oldBuild -> $ExpectedBuildId ($DistributionFormat)."
}
finally {
    [IO.Directory]::Delete($work, $true)
}
