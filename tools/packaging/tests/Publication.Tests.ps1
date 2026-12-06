[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$product = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$temporary = Join-Path ([IO.Path]::GetTempPath()) ('memoria-publication-tests-' + [Guid]::NewGuid().ToString('N'))
$publisher = Join-Path $product 'tools/Publish-Distributions.ps1'
$getLayout = Join-Path $product 'tools/packaging/Get-DistributionLayout.ps1'
$rids = @('win-x64', 'linux-x64', 'osx-x64', 'osx-arm64')
$repository = 'owner/repo'
$releaseRoot = "https://github.com/$repository/releases"
$model = @{
    calls = [Collections.Generic.List[string[]]]::new()
    releases = @{}
    latest = 'v0.10.2'
    main = ''
    nightlyTag = ''
    nextId = 0
    feed = '{"schemaVersion":1,"channels":{"nightly":{"tag":"nightly","retained":true}}}'
    generatedNotes = @{}
    corruptUpload = $null
    failIndexRename = $false
    advanceMainOnUpload = $false
}
$pastRepository = $env:GITHUB_REPOSITORY
$pastServer = $env:GITHUB_SERVER_URL

function Add-TestRelease([string]$Tag) {
    $model.releases[$Tag] = @{ tag_name = $Tag; name = $Tag; draft = $false; prerelease = $Tag -ceq 'nightly'; assets = @{} }
}

function Set-TestAsset([string]$Tag, [string]$Name, [string]$Label, [byte[]]$Bytes) {
    $model.nextId++
    $model.releases[$Tag].assets[$Name] = @{
        id = $model.nextId
        name = $Name
        label = $Label
        state = 'uploaded'
        size = $Bytes.Length
        digest = 'sha256:' + [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($Bytes)).ToLowerInvariant()
        browser_download_url = "$releaseRoot/download/$Tag/$Name"
        updated_at = '2026-12-01T12:00:00Z'
        bytes = $Bytes
    }
}

function Read-TestAsset([string]$Tag, [string]$Name) {
    return [Text.Encoding]::UTF8.GetString($model.releases[$Tag].assets[$Name].bytes) | ConvertFrom-Json -AsHashtable
}

function Get-GhArgument([string[]]$Arguments, [string]$Option) {
    $index = [Array]::IndexOf($Arguments, $Option)
    if ($index -lt 0 -or $index + 1 -ge $Arguments.Count) {
        throw "Expected GitHub test argument $Option."
    }
    return $Arguments[$index + 1]
}

# Offline GitHub model with independently stored releases and immutable uploaded bytes.
function gh {
    $model.calls.Add([string[]]$args)
    $global:LASTEXITCODE = 0
    if ($args[0] -ceq 'release') {
        $command = $args[1]
        $tag = $args[2]
        switch ($command) {
            'create' {
                if ($model.releases.ContainsKey($tag) -or $args -cnotcontains '--latest=false') {
                    throw 'Every new release must be created once and explicitly left out of Latest.'
                }
                Add-TestRelease $tag
                if ($tag -ceq 'nightly') {
                    if ($args -cnotcontains '--prerelease') { throw 'Nightly must be a prerelease.' }
                    $model.nightlyTag = Get-GhArgument $args '--target'
                }
                else {
                    if ($args -cnotcontains '--verify-tag' -or $args -contains '--target') { throw 'A stable release must verify its existing tag.' }
                    $model.generatedNotes[$tag] = Get-Content -LiteralPath (Get-GhArgument $args '--notes-file') -Raw
                }
                return
            }
            'upload' {
                foreach ($entry in ($args | Where-Object { $_ -clike '*#*' })) {
                    $path, $label = $entry.Split('#', 2)
                    $name = [IO.Path]::GetFileName($path)
                    Set-TestAsset $tag $name $label ([IO.File]::ReadAllBytes($path))
                    if ($model.corruptUpload -ceq $name) {
                        $model.releases[$tag].assets[$name].digest = 'sha256:' + ('0' * 64)
                    }
                }
                if ($model.advanceMainOnUpload -and $tag -ceq 'nightly') {
                    $model.main = '9' * 40
                }
                return 'Uploaded assets'
            }
            'download' {
                $name = Get-GhArgument $args '--pattern'
                $path = Get-GhArgument $args '--output'
                [IO.File]::WriteAllBytes($path, $model.releases[$tag].assets[$name].bytes)
                return
            }
            'edit' {
                if ($tag -cne 'v0.10.3' -or $args -cnotcontains '--latest=true' -or !$model.releases[$tag].assets.ContainsKey('updates-v2.json')) {
                    throw 'Only the bridge with a verified channel index can be marked Latest.'
                }
                $model.latest = $tag
                return
            }
        }
    }

    if ($args[0] -ceq 'api') {
        if ($args[1] -ceq '--paginate') {
            if ($args[2] -clike '*/releases?per_page=100') {
                return @($model.releases.Values | Where-Object { !$_.prerelease } | ForEach-Object tag_name)
            }
            if ($args[2] -clike "*/commits/$squash/pulls?per_page=100") {
                return '42'
            }
            return
        }
        if ($args[1] -ceq '--method') {
            $endpoint = $args[3]
            if ($endpoint -clike '*/releases/generate-notes') {
                return "## What's Changed`n* Squashed change by @contributor in https://github.com/$repository/pull/42"
            }
            if ($endpoint -clike '*/git/refs/tags/nightly') {
                $model.nightlyTag = (Get-GhArgument $args '-f').Substring(4)
                return '{}'
            }
            if ($endpoint -clike '*/contents/updates-v1.json') {
                $body = Get-Content -LiteralPath (Get-GhArgument $args '--input') -Raw | ConvertFrom-Json -AsHashtable
                if ($body.branch -cne 'updates' -or $body.sha -cne 'test-feed-blob') {
                    throw 'Legacy writes must compare with the previous feed blob.'
                }
                $model.feed = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($body.content))
                return '{}'
            }
            if ($endpoint -clike '*/releases/assets/*') {
                $id = [int]($endpoint -split '/')[-1]
                foreach ($release in $model.releases.Values) {
                    $asset = @($release.assets.Values | Where-Object id -eq $id)
                    if ($asset.Count -ne 1) { continue }
                    $oldName = $asset[0].name
                    if ($args[2] -ceq 'DELETE') {
                        $release.assets.Remove($oldName)
                        return '{}'
                    }
                    $newName = (Get-GhArgument $args '-f').Substring(5)
                    if ($model.failIndexRename -and $newName -ceq 'updates-v2.json') {
                        $model.failIndexRename = $false
                        $global:LASTEXITCODE = 1
                        return
                    }
                    if ($release.assets.ContainsKey($newName)) {
                        throw 'An index promotion tried to replace an occupied asset name.'
                    }
                    $release.assets.Remove($oldName)
                    $asset[0].name = $newName
                    $asset[0].browser_download_url = "$releaseRoot/download/$($release.tag_name)/$newName"
                    $release.assets[$newName] = $asset[0]
                    return '{}'
                }
                throw "No GitHub fixture asset with ID $id."
            }
        }
        $endpoint = $args[1]
        if ($endpoint -clike '*/git/ref/heads/main') {
            return @{ object = @{ sha = $model.main } } | ConvertTo-Json
        }
        if ($endpoint -clike '*/git/ref/tags/nightly' -and $model.nightlyTag) {
            return @{ object = @{ sha = $model.nightlyTag } } | ConvertTo-Json
        }
        if ($endpoint -clike '*/git/ref/heads/updates') {
            return '{"object":{"sha":"test-feed-commit"}}'
        }
        if ($endpoint -clike '*/contents/updates-v1.json?ref=*') {
            return @{ content = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($model.feed)); sha = 'test-feed-blob' } | ConvertTo-Json
        }
        if ($endpoint -clike '*/releases/latest' -or $endpoint -clike '*/releases/tags/*') {
            $tag = ($endpoint -split '/')[-1]
            if ($tag -ceq 'latest') { $tag = $model.latest }
            if ($model.releases.ContainsKey($tag)) {
                $release = $model.releases[$tag].Clone()
                $release.assets = @($release.assets.Values | ForEach-Object { $copy = $_.Clone(); $copy.Remove('bytes'); $copy })
                return $release | ConvertTo-Json -Depth 7
            }
        }
        $global:LASTEXITCODE = 1
        return 'gh: Not Found (HTTP 404)'
    }
    throw "Unexpected GitHub fixture command $($args -join ' ')."
}

function Invoke-TestGit([string[]]$Arguments) {
    $output = & git -C $temporary -c user.name='Publication Test' -c user.email='test@example.invalid' @Arguments
    if ($LASTEXITCODE -ne 0) { throw 'Could not construct test release history.' }
    return $output
}

function New-ReceiptFixture([string]$Name, [string]$Source, [string]$Format) {
    $directory = Join-Path $temporary $Name
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    foreach ($rid in $rids) {
        $layout = & $getLayout -RuntimeIdentifier $rid -DistributionFormat $Format
        $archive = Join-Path $directory $layout.Archive
        [IO.File]::WriteAllText($archive, "Validated archive $Source $rid $Format")
        @{
            source = $Source
            rid = $rid
            distributionFormat = $Format
            recipe = 'f' * 64
            version = 'source'
            engineCompatibilityVersion = '0.8.10'
            macSignature = 'adhoc-v1'
            archive = $layout.Archive
            updater = $layout.Updater
            sha256 = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
        } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $directory "receipt-$rid.json") -Encoding utf8NoBOM
    }
    return $directory
}

function Assert-Index([string]$Stable, [string]$NightlySource) {
    if ($model.latest -cne 'v0.10.3') { throw 'The verified bridge must remain GitHub Latest.' }
    $index = Read-TestAsset 'v0.10.3' 'updates-v2.json'
    if ($index.schemaVersion -ne 2 -or $index.channels.release.tag -cne $Stable -or $index.channels.nightly.buildId -cne $NightlySource) {
        throw 'The channel index has the wrong stable or nightly source.'
    }
    foreach ($channel in $index.channels.Values) {
        $asset = $model.releases[$channel.tag].assets['release-artifacts.json']
        $manifest = Read-TestAsset $channel.tag 'release-artifacts.json'
        if ($asset.browser_download_url -cne $channel.manifestUrl -or $asset.digest -cne "sha256:$($channel.sha256)" -or $manifest.source -cne $channel.buildId) {
            throw 'The channel index must bind to verified release bytes and the source identity.'
        }
    }
}

function Assert-Assets([string]$Tag, [string]$Source, [string]$Format, [int]$Count) {
    $assets = $model.releases[$Tag].assets
    $manifest = Read-TestAsset $Tag 'release-artifacts.json'
    if ($assets.Count -ne $Count -or $manifest.artifacts.Count -ne 5 -or $manifest.source -cne $Source -or $manifest.schemaVersion -ne 2 -or
        $manifest.minBootstrapProtocol -ne 2 -or $manifest.tag -cne $Tag -or $manifest.channel -cne $Tag -or $manifest.releasePage -cne "$releaseRoot/tag/$Tag") {
        throw "The $Tag manifest or release asset set is incorrect."
    }
    foreach ($rid in $rids) {
        $layout = & $getLayout -RuntimeIdentifier $rid -DistributionFormat $Format
        $rows = @($manifest.artifacts | Where-Object { $_['rid'] -ceq $rid })
        if ($rows.Count -ne 1 -or $rows[0].name -cne $layout.Archive -or $rows[0].updater -cne $layout.Updater -or
            $rows[0].sha256 -cne $assets[$layout.Archive].digest.Substring(7) -or $rows[0].url -cne $assets[$layout.Archive].browser_download_url -or
            $rows[0].size -ne $assets[$layout.Archive].size) {
            throw "The $rid release manifest metadata does not match the reviewed archive."
        }
    }
    $installer = [Text.Encoding]::UTF8.GetString($assets['install.sh'].bytes)
    $expectedInstaller = [IO.File]::ReadAllText((Join-Path $product 'tools/packaging/install.sh')).Replace("`r`n", "`n")
    $expectedChannel = if ($Tag -ceq 'nightly') { 'channel=nightly' } else { 'channel=release' }
    $installerLines = $installer.Split("`n")
    $assignments = @($installerLines | Where-Object { $_ -cmatch '^\s*channel=' })
    if ($assignments.Count -ne 1 -or $assignments[0] -cne $expectedChannel) {
        throw "The published $Tag installer does not select its expected update channel."
    }
    $installerLines[[Array]::IndexOf($installerLines, $expectedChannel)] = 'channel=release'
    if (($installerLines -join "`n") -cne $expectedInstaller -or !$installer.StartsWith('#!') -or $installer.Contains("`r")) {
        throw 'The published installer must use the shared bootstrap code and LF encoding with only the channel rendered.'
    }
}

function Assert-Rejected([scriptblock]$Action, [string]$Pattern) {
    try { & $Action }
    catch {
        if ($_.Exception.Message -like $Pattern) { return }
        throw
    }
    throw "Publication should have been rejected with $Pattern."
}

try {
    New-Item -ItemType Directory -Path $temporary | Out-Null
    $env:GITHUB_REPOSITORY = $repository
    $env:GITHUB_SERVER_URL = 'https://github.com'
    $null = Invoke-TestGit @('init', '--quiet', '--object-format=sha1')
    $tree = Invoke-TestGit @('write-tree')
    $old = Invoke-TestGit @('commit-tree', $tree, '-m', 'Previous compatibility release')
    $bridgeSource = Invoke-TestGit @('commit-tree', $tree, '-p', $old, '-m', 'Bridge bootstrap')
    $direct = Invoke-TestGit @('commit-tree', $tree, '-p', $old, '-m', 'Direct change with [brackets] & a <tag>')
    $squash = Invoke-TestGit @('commit-tree', $tree, '-p', $direct, '-m', 'Squash subject already covered by PR')
    $modernSource = Invoke-TestGit @('commit-tree', $tree, '-p', $squash, '-p', $bridgeSource, '-m', 'Version publication merge')
    $nextSource = Invoke-TestGit @('commit-tree', $tree, '-p', $modernSource, '-m', 'Next engine')
    $unrelated = Invoke-TestGit @('commit-tree', $tree, '-p', $old, '-m', 'Unrelated release')
    Invoke-TestGit @('tag', 'v0.10.2', $old)
    Invoke-TestGit @('tag', 'v0.10.3', $bridgeSource)
    Invoke-TestGit @('tag', 'v0.11.0', $unrelated)
    Invoke-TestGit @('tag', 'v1.0.0', $modernSource)
    Invoke-TestGit @('tag', 'v1.2.10', $nextSource)
    Add-TestRelease 'v0.10.2'
    Add-TestRelease 'v0.11.0'
    Set-TestAsset 'v0.10.2' 'Memoria-FF8-win-x64.zip' "Windows_x64_$old" ([byte[]]@(1, 2, 3))
    $oldDigest = $model.releases['v0.10.2'].assets['Memoria-FF8-win-x64.zip'].digest
    $bridgeFixture = New-ReceiptFixture 'bridge' $bridgeSource Bridge
    $modernFixture = New-ReceiptFixture 'modern' $modernSource Modern
    $nextFixture = New-ReceiptFixture 'next' $nextSource Modern

    Push-Location -LiteralPath $temporary
    try {
        Assert-Rejected { & $publisher -Directory $modernFixture -Source $modernSource -Reference 'v1.0.0' } '*promote the verified bridge*'
        if ($model.releases.ContainsKey('v1.0.0')) { throw 'A modern stable release was created before the bridge.' }

        Add-TestRelease 'nightly'
        foreach ($rid in $rids) {
            $legacy = & $getLayout -RuntimeIdentifier $rid -DistributionFormat Bridge
            Set-TestAsset 'nightly' $legacy.Archive 'legacy' ([byte[]]@(1))
        }
        Set-TestAsset 'nightly' 'Memoria-FF8-RecompLauncher-windows-x64.zip' 'legacy companion' ([byte[]]@(1))
        $model.main = $modernSource
        $model.nightlyTag = $old
        & $publisher -Directory $modernFixture -Source $modernSource -Reference main
        Assert-Assets 'nightly' $modernSource Modern 6
        if ($model.nightlyTag -cne $modernSource -or $model.latest -cne 'v0.10.2') {
            throw 'A pre-bridge nightly must verify and remain independent of Latest.'
        }

        & $publisher -Directory $bridgeFixture -Source $bridgeSource -Reference 'v0.10.3'
        Assert-Assets 'v0.10.3' $bridgeSource Bridge 7
        Assert-Index 'v0.10.3' $modernSource
        if ($model.generatedNotes['v0.10.3'] -notlike 'GitHub marks v0.10.3 as Latest*' -or
            $model.generatedNotes['v0.10.3'] -notlike '*/releases/download/v0.10.3/install.sh*') {
            throw 'The bridge release notes must explain how to get current stable.'
        }
        $legacy = $model.feed | ConvertFrom-Json -AsHashtable
        if ($legacy.channels.release.tag -cne 'v0.10.3' -or !$legacy.channels.nightly.retained -or $legacy.channels.release.artifacts.Count -ne 4) {
            throw 'Only the bridge should enter the legacy stable feed.'
        }
        $legacyFeed = $model.feed

        & $publisher -Directory $modernFixture -Source $modernSource -Reference 'v1.0.0'
        Assert-Assets 'v1.0.0' $modernSource Modern 6
        Assert-Index 'v1.0.0' $modernSource
        $notes = $model.generatedNotes['v1.0.0']
        if (!$notes.Contains('root `recomplauncher.json` profile') -or $notes -notlike "*$($direct.Substring(0, 8))*" -or !$notes.Contains('Direct change with \[brackets\] &amp; a &lt;tag&gt;') -or
            $notes -notlike '*/pull/42*' -or $notes -match 'Squash subject|Bridge bootstrap|Version publication merge' -or
            !($model.calls | Where-Object { $_ -ccontains 'previous_tag_name=v0.10.3' })) {
            throw 'Release notes must include direct changes and PRs since the preceding published ancestor.'
        }

        $model.corruptUpload = 'Memoria-FF8-windows-x64.zip'
        Assert-Rejected { & $publisher -Directory $nextFixture -Source $nextSource -Reference 'v1.2.10' } '*does not match the validated file*'
        Assert-Index 'v1.0.0' $modernSource
        $model.corruptUpload = $null

        $model.failIndexRename = $true
        Assert-Rejected { & $publisher -Directory $nextFixture -Source $nextSource -Reference 'v1.2.10' } '*release operation failed*'
        $anchorAssets = $model.releases['v0.10.3'].assets
        if ($anchorAssets.ContainsKey('updates-v2.json') -or !$anchorAssets.ContainsKey('updates-v2.previous.json') -or !$anchorAssets.ContainsKey('updates-v2.next.json')) {
            throw 'Interrupted index promotion must leave a verified recovery copy and staged replacement.'
        }
        & $publisher -Directory $nextFixture -Source $nextSource -Reference 'v1.2.10'
        Assert-Index 'v1.2.10' $modernSource
        Assert-Assets 'v0.10.3' $bridgeSource Bridge 7
        & $publisher -Directory $modernFixture -Source $modernSource -Reference 'v1.0.0'
        & $publisher -Directory $bridgeFixture -Source $bridgeSource -Reference 'v0.10.3'
        Assert-Index 'v1.2.10' $modernSource

        $model.main = $nextSource
        $model.advanceMainOnUpload = $true
        & $publisher -Directory $nextFixture -Source $nextSource -Reference main
        if ($model.nightlyTag -cne $modernSource -or (Read-TestAsset 'v0.10.3' 'updates-v2.json').channels.nightly.buildId -cne $modernSource) {
            throw 'A superseded nightly upload must leave the published tag and index alone.'
        }
        $model.advanceMainOnUpload = $false
        $model.main = $nextSource
        & $publisher -Directory $nextFixture -Source $nextSource -Reference main
        Assert-Index 'v1.2.10' $nextSource
        Assert-Assets 'nightly' $nextSource Modern 6
        if ($model.nightlyTag -cne $nextSource -or $model.feed -cne $legacyFeed -or
            $model.releases['v0.10.2'].assets['Memoria-FF8-win-x64.zip'].digest -cne $oldDigest -or
            @($model.calls | Where-Object { $_[0] -ceq 'release' -and $_[1] -ceq 'edit' }).Count -ne 1) {
            throw 'Nightly and stable retries must preserve the bridge Latest selection, legacy feed and historical releases.'
        }

        $receiptPath = Join-Path $nextFixture 'receipt-osx-arm64.json'
        $receipt = Get-Content -LiteralPath $receiptPath -Raw | ConvertFrom-Json -AsHashtable
        foreach ($property in @('distributionFormat', 'macSignature', 'engineCompatibilityVersion', 'updater', 'sha256')) {
            $invalid = $receipt.Clone()
            $invalid[$property] = 'invalid'
            $invalid | ConvertTo-Json | Set-Content -LiteralPath $receiptPath -Encoding utf8NoBOM
            Assert-Rejected { & $publisher -Directory $nextFixture -Source $nextSource -Reference 'v1.2.10' } '*'
        }
        Assert-Index 'v1.2.10' $nextSource

        $templateFixtures = Join-Path $temporary 'drifted-installer'
        $templatePackaging = Join-Path $templateFixtures 'packaging'
        [IO.Directory]::CreateDirectory($templatePackaging) | Out-Null
        Copy-Item -LiteralPath $publisher -Destination $templateFixtures
        Copy-Item -LiteralPath $getLayout -Destination $templatePackaging
        $driftedPublisher = Join-Path $templateFixtures 'Publish-Distributions.ps1'
        $template = [IO.File]::ReadAllText((Join-Path $product 'tools/packaging/install.sh')).Replace("`r`n", "`n")
        $receipt | ConvertTo-Json | Set-Content -LiteralPath $receiptPath -Encoding utf8NoBOM
        foreach ($drift in @($template.Replace('channel=release', 'channel=nightly'), "$template`nchannel=release`n")) {
            [IO.File]::WriteAllText((Join-Path $templatePackaging 'install.sh'), $drift)
            Assert-Rejected { & $driftedPublisher -Directory $nextFixture -Source $nextSource -Reference main } '*exactly one standalone channel=release assignment*'
        }
    }
    finally {
        Pop-Location
    }
    Write-Output 'Bridge bootstrap, modern release and nightly, offline index rollback recovery and publication guard checks passed.'
}
finally {
    $env:GITHUB_REPOSITORY = $pastRepository
    $env:GITHUB_SERVER_URL = $pastServer
    if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($temporary)) -ne [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar)) {
        throw 'Test cleanup escaped its dedicated temporary root.'
    }
    if (Test-Path -LiteralPath $temporary) {
        Remove-Item -LiteralPath $temporary -Recurse -Force
    }
}
