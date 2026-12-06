[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$RuntimeIdentifier,
    [Parameter(Mandatory)][ValidateSet('Bridge', 'Modern')][string]$DistributionFormat,
    [string]$PreviousSource,
    [switch]$RequireBridge
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$product = Join-Path $PSScriptRoot '../..'
$getLayout = Join-Path $product 'tools/packaging/Get-DistributionLayout.ps1'
$layout = & $getLayout -RuntimeIdentifier $RuntimeIdentifier -DistributionFormat $DistributionFormat
$driverArguments = @{
    ArchivePath = Join-Path $product "artifacts/$($layout.Archive)"
    RuntimeIdentifier = $RuntimeIdentifier
    DistributionFormat = $DistributionFormat
    ExpectedBuildId = $env:GITHUB_SHA
}
if ($DistributionFormat -eq 'Modern') {
    $driverArguments.Updater = $layout.Updater
    $bridge = & $getLayout -RuntimeIdentifier $RuntimeIdentifier -DistributionFormat Bridge
    $baseline = Join-Path $product 'artifacts/transition-baseline'
    $previous = Join-Path $baseline $bridge.Archive
    $expectedDigest = $null
    if ($PreviousSource) {
        $receiptPath = Join-Path $baseline "receipt-$RuntimeIdentifier.json"
        $receipt = Get-Content -LiteralPath $receiptPath -Raw | ConvertFrom-Json -AsHashtable
        if ($receipt.source -cne $PreviousSource -or $receipt.source -ceq $env:GITHUB_SHA -or $receipt.rid -cne $RuntimeIdentifier -or
            $receipt.version -cne 'source' -or $receipt.recipe -cnotmatch '^[0-9a-f]{64}$' -or
            $receipt.distributionFormat -cne 'Bridge' -or $receipt.archive -cne $bridge.Archive -or $receipt.updater -cne $bridge.Updater -or
            ($RuntimeIdentifier -like 'osx-*' -and $receipt.macSignature -cne 'adhoc-v1')) {
            throw 'The downloaded bridge receipt does not match the selected validation run.'
        }
        $expectedDigest = $receipt.sha256
    }
    else {
        $repository = 'Albeoris/Memoria.FF8'
        $tag = 'v0.10.3'
        $result = & gh api "repos/$repository/releases/latest" 2>&1
        $release = $null
        if ($LASTEXITCODE -eq 0) {
            $release = $result | ConvertFrom-Json -AsHashtable
        }
        elseif (($result -join "`n") -notmatch 'HTTP 404\b') {
            throw "Could not read the public bridge release: $($result -join ' ')"
        }
        if ($release -and $release.tag_name -ceq $tag) {
            $assets = @($release.assets | Where-Object { $_.name -ceq $bridge.Archive })
            $labelPattern = '^' + [regex]::Escape($bridge.Label) + '([0-9a-f]{40})$'
            if ($release.draft -ne $false -or $release.prerelease -ne $false -or
                $assets.Count -ne 1 -or $assets[0].state -cne 'uploaded' -or $assets[0].label -cnotmatch $labelPattern -or
                $assets[0].digest -cnotmatch '^sha256:[0-9a-f]{64}$') {
                throw 'The published bridge archive does not have verified platform metadata.'
            }
            $PreviousSource = $assets[0].label.Substring($bridge.Label.Length)
            $expectedDigest = $assets[0].digest.Substring(7)
            [IO.Directory]::CreateDirectory($baseline) | Out-Null
            & gh release download $tag --repo $repository --pattern $bridge.Archive --output $previous --clobber
            if ($LASTEXITCODE -ne 0) {
                throw 'Could not download the verified bridge archive.'
            }
        }
        elseif ($RequireBridge) {
            throw 'A distinct, verified bridge build is required before validating this modern release.'
        }
    }
    if ($expectedDigest) {
        if ($PreviousSource -cnotmatch '^[0-9a-f]{40}$' -or $PreviousSource -ceq $env:GITHUB_SHA -or
            (Get-FileHash -LiteralPath $previous -Algorithm SHA256).Hash.ToLowerInvariant() -cne $expectedDigest) {
            throw 'The bridge baseline must have a verified digest and a distinct source identity.'
        }
        $manifestEntry = if ($RuntimeIdentifier -like 'osx-*') { 'Memoria.FF8.app/Contents/Resources/Data/distribution.json' } else { 'Data/distribution.json' }
        if ($RuntimeIdentifier -eq 'win-x64') {
            $zip = [IO.Compression.ZipFile]::OpenRead($previous)
            try {
                $reader = [IO.StreamReader]::new($zip.GetEntry($manifestEntry).Open())
                try {
                    $manifest = $reader.ReadToEnd() | ConvertFrom-Json -AsHashtable
                }
                finally {
                    $reader.Dispose()
                }
            }
            finally {
                $zip.Dispose()
            }
        }
        else {
            $result = & tar -xOf $previous $manifestEntry
            if ($LASTEXITCODE -ne 0) {
                throw 'Could not read the bridge archive inventory.'
            }
            $manifest = $result -join "`n" | ConvertFrom-Json -AsHashtable
        }
        if ($manifest.BuildId -cne $PreviousSource -or $manifest.RuntimeIdentifier -cne $RuntimeIdentifier) {
            throw 'The bridge archive inventory does not match the selected baseline.'
        }
        $driverArguments.PreviousArchivePath = $previous
    }
}

& (Join-Path $product 'tools/packaging/tests/Test-UpdateTransition.ps1') @driverArguments
