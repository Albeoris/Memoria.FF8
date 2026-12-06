[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Directory,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{40}$')][string]$Source,
    [Parameter(Mandatory)][string]$Reference
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$bridgeTag = 'v0.10.3'
$indexName = 'updates-v2.json'
$pendingIndexName = 'updates-v2.next.json'
$previousIndexName = 'updates-v2.previous.json'
$manifestName = 'release-artifacts.json'
$rids = @('win-x64', 'linux-x64', 'osx-x64', 'osx-arm64')
$repository = $env:GITHUB_REPOSITORY
$repositoryApi = "repos/$repository"
$releaseRoot = "https://github.com/$repository/releases"
$utf8 = [Text.UTF8Encoding]::new($false)

function Invoke-Gh([string[]]$Arguments) {
    & gh @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw 'GitHub release operation failed.'
    }
}

function Invoke-GhJson([string[]]$Arguments, [System.Collections.IDictionary]$Body) {
    $inputPath = [IO.Path]::GetTempFileName()
    try {
        Write-Json $inputPath $Body
        Invoke-Gh ($Arguments + @('--input', $inputPath)) | ConvertFrom-Json -AsHashtable
    }
    finally {
        Remove-Item -LiteralPath $inputPath
    }
}

function Get-GhObject([string]$Path, [switch]$AllowMissing) {
    $response = & gh api $Path 2>&1
    if ($LASTEXITCODE -eq 0) {
        return $response | ConvertFrom-Json -AsHashtable
    }
    if ($AllowMissing -and ($response -join "`n") -match 'HTTP 404\b') {
        return $null
    }
    throw "Could not read $Path via GitHub: $($response -join ' ')"
}

function Assert-Release($Release, [string]$Tag) {
    if (!$Release -or $Release.tag_name -cne $Tag -or $Release.draft -ne $false -or $Release.prerelease -ne ($Tag -ceq 'nightly')) {
        throw "The published release does not match $Tag."
    }
}

function Get-Asset($Release, [string]$Name) {
    $assets = @($Release.assets | Where-Object { $_.name -ceq $Name })
    if ($assets.Count -gt 1) {
        throw "Release $($Release.tag_name) has duplicate assets named $Name."
    }
    if ($assets.Count -eq 1) {
        return $assets[0]
    }
}

function Get-ReleaseUrl([string]$Tag, [string]$Name) {
    return "$releaseRoot/download/$Tag/$Name"
}

function New-Asset([string]$Path, [string]$Label, [string]$Tag) {
    $file = Get-Item -LiteralPath $Path
    return [ordered]@{
        path = $file.FullName
        name = $file.Name
        label = $Label
        url = Get-ReleaseUrl $Tag $file.Name
        sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        size = $file.Length
    }
}

function Test-Asset($Release, $Expected) {
    $actual = Get-Asset $Release $Expected.name
    return $null -ne $actual -and $actual.state -ceq 'uploaded' -and $actual.label -ceq $Expected.label -and
        $actual.digest -ceq "sha256:$($Expected.sha256)" -and $actual.size -eq $Expected.size -and
        $actual.browser_download_url -ceq $Expected.url
}

function Assert-Assets($Release, $Expected) {
    foreach ($asset in $Expected) {
        if (!(Test-Asset $Release $asset)) {
            throw "The uploaded $($asset.name) does not match the validated file. The channel index was not changed."
        }
    }
}

function Send-Assets($Release, $Expected) {
    $pending = @($Expected | Where-Object { !(Test-Asset $Release $_) })
    if ($pending.Count -gt 0) {
        $upload = @('release', 'upload', $Release.tag_name, '--repo', $repository, '--clobber') + @($pending | ForEach-Object { $_.path + '#' + $_.label })
        $null = Invoke-Gh $upload
    }
}

function Write-Json([string]$Path, $Value) {
    [IO.File]::WriteAllText($Path, ($Value | ConvertTo-Json -Depth 12) + "`n", $utf8)
}

function Read-AssetJson($Release, $Asset) {
    if (!$Asset -or $Asset.state -cne 'uploaded' -or $Asset.digest -cnotmatch '^sha256:[0-9a-f]{64}$' -or
        $Asset.size -lt 1 -or $Asset.size -gt 131072 -or $Asset.browser_download_url -cne (Get-ReleaseUrl $Release.tag_name $Asset.name)) {
        throw "Invalid release metadata asset on $($Release.tag_name)."
    }
    $path = [IO.Path]::GetTempFileName()
    try {
        $null = Invoke-Gh @('release', 'download', $Release.tag_name, '--repo', $repository, '--pattern', $Asset.name, '--output', $path, '--clobber')
        $actual = New-Asset $path '' $Release.tag_name
        if ("sha256:$($actual.sha256)" -cne $Asset.digest -or $actual.size -ne $Asset.size) {
            throw "The downloaded $($Asset.name) differs from its GitHub asset metadata."
        }
        return Get-Content -LiteralPath $path -Raw | ConvertFrom-Json -AsHashtable
    }
    finally {
        Remove-Item -LiteralPath $path
    }
}

function Read-Index($Bridge) {
    if (!$Bridge) {
        return $null
    }
    $asset = Get-Asset $Bridge $indexName
    if (!$asset) {
        # A failed rename can leave the previous verified index in its recovery slot.
        $asset = Get-Asset $Bridge $previousIndexName
    }
    if (!$asset) {
        return $null
    }
    $index = Read-AssetJson $Bridge $asset
    if ($index.schemaVersion -ne 2 -or $index.channels -isnot [System.Collections.IDictionary] -or !$index.channels.Contains('release')) {
        throw 'The bridge channel index has an unsupported schema.'
    }
    foreach ($key in $index.channels.Keys) {
        $entry = $index.channels[$key]
        if ($key -cnotin @('release', 'nightly') -or ($key -ceq 'nightly' -and $entry.tag -cne 'nightly') -or
            ($key -ceq 'release' -and $entry.tag -cne $bridgeTag -and $entry.tag -cnotmatch '^v[1-9]\d*\.\d+\.\d+(?:\.\d+)?$') -or $entry.buildId -cnotmatch '^[0-9a-f]{40}$' -or
            $entry.sha256 -cnotmatch '^[0-9a-f]{64}$' -or $entry.manifestUrl -cne (Get-ReleaseUrl $entry.tag $manifestName)) {
            throw 'The bridge channel index contains invalid channel metadata.'
        }
    }
    return $index
}

function Remove-Asset($Release, [string]$Name) {
    $asset = Get-Asset $Release $Name
    if ($asset) {
        $null = Invoke-Gh @('api', '--method', 'DELETE', "$repositoryApi/releases/assets/$($asset.id)")
    }
}

function Rename-Asset($Asset, [string]$Name) {
    $null = Invoke-Gh @('api', '--method', 'PATCH', "$repositoryApi/releases/assets/$($Asset.id)", '-f', "name=$Name")
}

function Publish-Index($Bridge, $Index) {
    # GitHub changes bytes by replacing an asset. Stage and verify the replacement
    # before moving the last good copy into the recovery slot.
    $path = Join-Path $Directory $pendingIndexName
    Write-Json $path $Index
    $pending = New-Asset $path 'Memoria_Update_Channels' $bridgeTag
    $indexPath = Join-Path $Directory $indexName
    [IO.File]::Copy($path, $indexPath, $true)
    $expected = New-Asset $indexPath $pending.label $bridgeTag
    if (!(Test-Asset $Bridge $expected)) {
        Send-Assets $Bridge @($pending)
        $Bridge = Get-GhObject "$repositoryApi/releases/tags/$bridgeTag"
        Assert-Assets $Bridge @($pending)
        $current = Get-Asset $Bridge $indexName
        if ($current) {
            Remove-Asset $Bridge $previousIndexName
            Rename-Asset $current $previousIndexName
        }
        Rename-Asset (Get-Asset $Bridge $pendingIndexName) $indexName
        $Bridge = Get-GhObject "$repositoryApi/releases/tags/$bridgeTag"
        Assert-Assets $Bridge @($expected)
    }
    Remove-Asset $Bridge $previousIndexName
    Remove-Asset $Bridge $pendingIndexName
    return $expected
}

function New-ChannelEntry([string]$Tag, [string]$BuildId, [string]$Sha256) {
    return [ordered]@{ tag = $Tag; buildId = $BuildId; manifestUrl = Get-ReleaseUrl $Tag $manifestName; sha256 = $Sha256 }
}

function Read-PublishedNightly {
    $nightly = Get-GhObject "$repositoryApi/releases/tags/nightly" -AllowMissing
    if (!$nightly) {
        return $null
    }
    Assert-Release $nightly 'nightly'
    $asset = Get-Asset $nightly $manifestName
    if (!$asset -or $asset.label -cnotmatch '^Release_manifest_([0-9a-f]{40})$') {
        return $null
    }
    $build = $Matches[1]
    $nightlyTag = Get-GhObject "$repositoryApi/git/ref/tags/nightly" -AllowMissing
    if (!$nightlyTag -or $nightlyTag.object.sha -cne $build) {
        return $null
    }
    $manifest = Read-AssetJson $nightly $asset
    if ($manifest.schemaVersion -ne 2 -or $manifest.tag -cne 'nightly' -or $manifest.source -cne $build -or
        $manifest.minBootstrapProtocol -ne 2 -or $manifest.releasePage -cne "$releaseRoot/tag/nightly") {
        throw 'The staged nightly release manifest is invalid.'
    }
    foreach ($rid in $rids) {
        $layout = & $getLayout -RuntimeIdentifier $rid -DistributionFormat Modern
        $rows = @($manifest.artifacts | Where-Object { $_['rid'] -ceq $rid })
        if ($rows.Count -ne 1 -or $rows[0].name -cne $layout.Archive -or $rows[0].updater -cne $layout.Updater -or
            $rows[0].url -cne (Get-ReleaseUrl 'nightly' $layout.Archive) -or $rows[0].sha256 -cnotmatch '^[0-9a-f]{64}$' -or $rows[0].size -le 0) {
            throw "The staged nightly manifest is missing validated $rid metadata."
        }
        $rows[0].label = $layout.Label + $build
        Assert-Assets $nightly $rows
    }
    return New-ChannelEntry 'nightly' $build $asset.digest.Substring(7)
}

function Publish-LegacyBridgeFeed($Entry) {
    $reference = Get-GhObject "$repositoryApi/git/ref/heads/updates" -AllowMissing
    $feed = [ordered]@{ schemaVersion = 1; channels = [ordered]@{} }
    if ($reference) {
        $current = Get-GhObject "$repositoryApi/contents/updates-v1.json?ref=$($reference.object.sha)"
        $feed = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($current.content)) | ConvertFrom-Json -AsHashtable
        if ($feed.schemaVersion -ne 1 -or $feed.channels -isnot [System.Collections.IDictionary]) {
            throw 'The legacy update feed has an unsupported schema.'
        }
        if ($feed.channels.Contains('release') -and [version]$feed.channels.release.tag.Substring(1) -gt [version]$bridgeTag.Substring(1)) {
            throw 'The legacy feed already names a release newer than the bridge.'
        }
    }
    $feed.channels['release'] = $Entry
    $json = ($feed | ConvertTo-Json -Depth 10) + "`n"
    if ($reference) {
        $content = [Convert]::ToBase64String($utf8.GetBytes($json))
        if ($content -cne ($current.content -replace '\s', '')) {
            $null = Invoke-GhJson @('api', '--method', 'PUT', "$repositoryApi/contents/updates-v1.json") @{ branch = 'updates'; sha = $current.sha; message = "Publish $bridgeTag legacy update metadata"; content = $content }
        }
        return
    }
    $tree = Invoke-GhJson @('api', '--method', 'POST', "$repositoryApi/git/trees") @{ tree = @(@{ path = 'updates-v1.json'; mode = '100644'; type = 'blob'; content = $json }) }
    $commit = Invoke-GhJson @('api', '--method', 'POST', "$repositoryApi/git/commits") @{ message = "Publish $bridgeTag legacy update metadata"; tree = $tree.sha; parents = @() }
    $null = Invoke-GhJson @('api', '--method', 'POST', "$repositoryApi/git/refs") @{ ref = 'refs/heads/updates'; sha = $commit.sha }
}

$Directory = (Resolve-Path -LiteralPath $Directory).ProviderPath
$getLayout = Join-Path $PSScriptRoot 'packaging/Get-DistributionLayout.ps1'
$tag = if ($Reference -ceq 'main') { 'nightly' } else { $Reference }
$isNightly = $tag -ceq 'nightly'
$isBridge = $tag -ceq $bridgeTag
if (!$isNightly -and !$isBridge -and $tag -cnotmatch '^v[1-9]\d*\.\d+\.\d+(?:\.\d+)?$') {
    throw 'Only the bridge, modern version tags and main can publish distributions.'
}
if ($isNightly -and ($Reference -cne 'main' -or (Get-GhObject "$repositoryApi/git/ref/heads/main").object.sha -cne $Source)) {
    Write-Host 'Skipping nightly publication because this source is no longer current main.'
    return
}
if (!$isNightly) {
    $versionSource = & git rev-parse --verify "refs/tags/$tag^{commit}"
    if ($LASTEXITCODE -ne 0 -or $versionSource -cne $Source) {
        throw "Tag $tag does not point to the validated source."
    }
}

$format = if ($isBridge) { 'Bridge' } else { 'Modern' }
$archives = [ordered]@{}
$engineVersion = $null
foreach ($rid in $rids) {
    $layout = & $getLayout -RuntimeIdentifier $rid -DistributionFormat $format
    $receipt = Get-Content -LiteralPath (Join-Path $Directory "receipt-$rid.json") -Raw | ConvertFrom-Json -AsHashtable
    if ($receipt.source -cne $Source -or $receipt.rid -cne $rid -or $receipt.recipe -cnotmatch '^[0-9a-f]{64}$' -or
        $receipt.distributionFormat -cne $format -or $receipt.archive -cne $layout.Archive -or $receipt.updater -cne $layout.Updater -or $receipt.version -cne 'source') {
        throw "The validated $rid receipt does not match this source release."
    }
    if ($receipt.engineCompatibilityVersion -cnotmatch '^\d+\.\d+\.\d+(?:\.\d+)?(?:-[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?(?:\+[0-9A-Za-z-]+(?:\.[0-9A-Za-z-]+)*)?$' -or
        ($null -ne $engineVersion -and $receipt.engineCompatibilityVersion -cne $engineVersion)) {
        throw 'The platform receipts must declare the same engine compatibility version.'
    }
    $engineVersion = $receipt.engineCompatibilityVersion
    if ($rid -like 'osx-*' -and $receipt.macSignature -cne 'adhoc-v1') {
        throw "The $rid archive needs native signature validation."
    }
    $archive = New-Asset (Join-Path $Directory $layout.Archive) ($layout.Label + $Source) $tag
    if ($archive.size -le 0 -or $archive.sha256 -cne $receipt.sha256) {
        throw "The tested $rid artifact digest changed."
    }
    $archive.rid = $rid
    $archive.updater = $layout.Updater
    $archives[$rid] = $archive
}

$bridge = Get-GhObject "$repositoryApi/releases/tags/$bridgeTag" -AllowMissing
if ($bridge) {
    Assert-Release $bridge $bridgeTag
}
$latest = Get-GhObject "$repositoryApi/releases/latest" -AllowMissing
$bridgeIsLatest = $latest -and $latest.tag_name -ceq $bridgeTag
if (!$isNightly -and !$isBridge -and !$bridgeIsLatest) {
    throw "Publish and promote the verified bridge $bridgeTag before publishing a modern version tag."
}
$index = Read-Index $bridge
if ($bridgeIsLatest -and !$index) {
    throw 'The published bridge channel index is missing and could not be recovered.'
}

$installerPath = Join-Path $Directory 'install.sh'
$installerTemplate = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'packaging/install.sh')).Replace("`r`n", "`n")
$channelLines = [regex]::Matches($installerTemplate, '(?m)^[ \t]*channel=.*$')
if ($channelLines.Count -ne 1 -or $channelLines[0].Value -cne 'channel=release') {
    throw 'The installer template must contain exactly one standalone channel=release assignment.'
}
if ($isNightly) {
    $channelLine = $channelLines[0]
    $installerTemplate = $installerTemplate.Remove($channelLine.Index, $channelLine.Length).Insert($channelLine.Index, 'channel=nightly')
}
[IO.File]::WriteAllText($installerPath, $installerTemplate, $utf8)
$installer = New-Asset $installerPath ('Unix_installer_' + $Source) $tag
$manifest = [ordered]@{
    schemaVersion = 2
    source = $Source
    tag = $tag
    channel = $tag
    minBootstrapProtocol = 2
    releasePage = "$releaseRoot/tag/$tag"
    artifacts = @($archives.Values | ForEach-Object { [ordered]@{ rid = $_.rid; name = $_.name; url = $_.url; size = $_.size; sha256 = $_.sha256; updater = $_.updater } }) +
        @([ordered]@{ name = $installer.name; url = $installer.url; size = $installer.size; sha256 = $installer.sha256 })
}
$manifestPath = Join-Path $Directory $manifestName
Write-Json $manifestPath $manifest
$manifestAsset = New-Asset $manifestPath ('Release_manifest_' + $Source) $tag
$assets = @($archives.Values) + @($installer, $manifestAsset)

$release = Get-GhObject "$repositoryApi/releases/tags/$tag" -AllowMissing
if (!$release) {
    $create = @('release', 'create', $tag, '--repo', $repository, '--latest=false')
    if ($isNightly) {
        Invoke-Gh ($create + @('--target', $Source, '--prerelease', '--generate-notes'))
    }
    else {
        $notes = & (Join-Path $PSScriptRoot 'Get-ReleaseNotes.ps1') -Tag $tag -Source $Source -Repository $repository
        if ($isBridge) {
            $notes = "GitHub marks v0.10.3 as Latest so older Memoria launchers can install this updater bridge. For the current stable build on Windows x64, Linux x64, or macOS 26+ on Intel or Apple Silicon, choose the newest stable version from the [release list]($releaseRoot). On Linux or macOS, you can also use this release's [install.sh]($(Get-ReleaseUrl $tag 'install.sh')) to install current stable.`n`n$notes"
        }
        elseif ($tag -ceq 'v1.0.0') {
            $notes = 'The four platform ZIPs are the standard Memoria downloads and include a root `recomplauncher.json` profile for RecompLauncher.' + "`n`n$notes"
        }
        $notesFile = [IO.Path]::GetTempFileName()
        try {
            [IO.File]::WriteAllText($notesFile, $notes, $utf8)
            Invoke-Gh ($create + @('--verify-tag', '--notes-file', $notesFile))
        }
        finally {
            Remove-Item -LiteralPath $notesFile
        }
    }
    $release = Get-GhObject "$repositoryApi/releases/tags/$tag"
}
Assert-Release $release $tag
$existingManifest = Get-Asset $release $manifestName
if (!$isNightly -and $existingManifest -and $existingManifest.label -cmatch '^Release_manifest_[0-9a-f]{40}$' -and
    $existingManifest.label -cne $manifestAsset.label) {
    throw "The published tag $tag already records another validated source."
}
Send-Assets $release $assets
$release = Get-GhObject "$repositoryApi/releases/tags/$tag"
Assert-Release $release $tag
Assert-Assets $release $assets

if ($isNightly) {
    if ((Get-GhObject "$repositoryApi/git/ref/heads/main").object.sha -cne $Source) {
        Write-Host 'Main advanced during upload. Leaving the channel index and nightly tag for the newer run.'
        return
    }
    $nightlyTag = Get-GhObject "$repositoryApi/git/ref/tags/nightly"
    if ($nightlyTag.object.sha -cne $Source) {
        $null = Invoke-Gh @('api', '--method', 'PATCH', "$repositoryApi/git/refs/tags/nightly", '-f', "sha=$Source", '-F', 'force=true')
    }
    if ((Get-GhObject "$repositoryApi/git/ref/tags/nightly").object.sha -cne $Source) {
        throw 'The nightly tag does not match the verified nightly source.'
    }
    foreach ($rid in $rids) {
        $layout = & $getLayout -RuntimeIdentifier $rid -DistributionFormat Bridge
        Remove-Asset $release $layout.Archive
    }
    foreach ($obsolete in @('Memoria-FF8-RecompLauncher-windows-x64.zip', 'Memoria-FF8-RecompLauncher-macos-x64.zip', 'Memoria-FF8-RecompLauncher-macos-arm64.zip')) {
        Remove-Asset $release $obsolete
    }
    if (!$bridgeIsLatest) {
        Write-Host 'Nightly assets are verified and ready for the bridge to index.'
        return
    }
}

$entry = New-ChannelEntry $tag $Source $manifestAsset.sha256
if (!$index) {
    $index = [ordered]@{ schemaVersion = 2; channels = [ordered]@{ release = $entry } }
}
if ($isBridge) {
    $bridge = $release
    $nightlyEntry = Read-PublishedNightly
    if ($nightlyEntry) {
        $index.channels['nightly'] = $nightlyEntry
    }
}
if ($isNightly) {
    $index.channels['nightly'] = $entry
}
elseif ([version]$index.channels.release.tag.Substring(1) -le [version]$tag.Substring(1)) {
    $index.channels['release'] = $entry
}

$indexAsset = Publish-Index $bridge $index
if ($isBridge -and !$bridgeIsLatest) {
    Invoke-Gh @('release', 'edit', $bridgeTag, '--repo', $repository, '--latest=true')
}
$latest = Get-GhObject "$repositoryApi/releases/latest"
Assert-Release $latest $bridgeTag
Assert-Assets $latest @($indexAsset)

if ($isBridge) {
    $publishedAt = [DateTimeOffset]::MinValue
    $legacyAssets = [ordered]@{}
    foreach ($rid in $rids) {
        $archive = $archives[$rid]
        $published = Get-Asset $latest $archive.name
        $updatedAt = [DateTimeOffset]$published.updated_at
        if ($updatedAt -gt $publishedAt) {
            $publishedAt = $updatedAt
        }
        $legacyAssets[$rid] = @{ url = $archive.url; size = $archive.size; sha256 = $archive.sha256 }
    }
    $name = if ([string]::IsNullOrWhiteSpace($latest.name)) { $bridgeTag } else { $latest.name }
    Publish-LegacyBridgeFeed @{ tag = $bridgeTag; name = $name; buildId = $Source; engineCompatibilityVersion = $engineVersion; publishedAt = $publishedAt.ToUniversalTime().ToString('o'); artifacts = $legacyAssets }
}
