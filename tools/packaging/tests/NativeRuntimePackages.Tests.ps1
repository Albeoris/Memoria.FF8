[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$product = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$restore = Join-Path $product 'tools/Restore-NativeRuntimePackage.ps1'
$testRoot = Join-Path ([IO.Path]::GetTempPath()) ('memoria-native-packages-tests-' + [Guid]::NewGuid().ToString('N'))
$cache = Join-Path $testRoot 'cache'
$lockFile = Join-Path $testRoot 'lock.json'
$producerCommit = 'a' * 40
$version = '3.8.5.1-memoria.1'
$fakeSha256 = 'b' * 64
$matrix = @(
    @{ backend = 'vulkan'; runtimeIdentifier = 'win-x64'; sha256 = $fakeSha256 },
    @{ backend = 'vulkan'; runtimeIdentifier = 'linux-x64'; sha256 = $fakeSha256 },
    @{ backend = 'vulkan'; runtimeIdentifier = 'osx-x64'; sha256 = $fakeSha256 },
    @{ backend = 'vulkan'; runtimeIdentifier = 'osx-arm64'; sha256 = $fakeSha256 },
    @{ backend = 'dx12'; runtimeIdentifier = 'win-x64'; sha256 = $fakeSha256 }
)
$downloads = [Collections.Generic.List[string]]::new()
$assets = @{}
$downloadFailures = [Collections.Generic.Queue[Exception]]::new()
New-Item -ItemType Directory -Path $testRoot | Out-Null

function New-Object([string]$TypeName) {
    if ($TypeName -cne 'System.Net.Http.HttpClient') {
        throw "Unexpected object type: $TypeName"
    }
    $client = [pscustomobject]@{ Timeout = $null; Assets = $assets; Downloads = $downloads; Failures = $downloadFailures }
    Add-Member -InputObject $client -MemberType ScriptMethod -Name GetByteArrayAsync -Value {
        param([uri]$Uri)
        $url = $Uri.AbsoluteUri
        if ($this.Timeout.TotalSeconds -ne 60 -or !$this.Assets.ContainsKey($url)) {
            throw "Unexpected network request or deadline: $url"
        }
        $this.Downloads.Add($url)
        $result = [Threading.Tasks.TaskCompletionSource[byte[]]]::new()
        if ($this.Failures.Count -gt 0) {
            $result.SetException($this.Failures.Dequeue())
        }
        else {
            $result.SetResult([IO.File]::ReadAllBytes($this.Assets[$url]))
        }
        return $result.Task
    }
    Add-Member -InputObject $client -MemberType ScriptMethod -Name Dispose -Value {}
    return $client
}

function Get-Hash([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Write-Lock {
    @{ schemaVersion = 1; version = $version; producerCommit = $producerCommit; packages = $matrix } | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $lockFile
}

function Assert-Fails([scriptblock]$Command, [string]$Expected) {
    try {
        & $Command
    }
    catch {
        if ($_ -notmatch $Expected) {
            throw
        }
        return
    }
    throw "Expected package validation to fail with $Expected."
}

function New-Fixture($Pin) {
    $rid = $Pin.runtimeIdentifier
    $backend = $Pin.backend
    $vulkan = $backend -eq 'vulkan'
    $mac = $rid -like 'osx-*'
    $recipeName = if ($vulkan) { 'MonoGame.Native.Vulkan' } else { 'MonoGame.Native.DX12' }
    $recipe = Join-Path $product "vendor/$recipeName"
    $source = Get-Content -LiteralPath (Join-Path $recipe 'native-runtime-lock.json') -Raw | ConvertFrom-Json -AsHashtable
    $directory = Join-Path $testRoot "$backend-$rid-fixture"
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    Copy-Item -LiteralPath (Join-Path $recipe 'licenses') -Destination $directory -Recurse
    foreach ($notice in Get-ChildItem -LiteralPath (Join-Path $directory 'licenses') -File -Recurse) {
        [IO.File]::WriteAllText($notice.FullName, [IO.File]::ReadAllText($notice.FullName).Replace("`r`n", "`n"))
    }
    $library = switch ($rid) {
        'win-x64' { 'mgruntime.dll' }
        'linux-x64' { 'libmgruntime.so' }
        default { 'libmgruntime.dylib' }
    }
    $libraryPath = Join-Path $directory $library
    # The distribution checker separately verifies real compiled images. This fixture checks package identity and integrity.
    Set-Content -LiteralPath $libraryPath "Synthetic $backend library for $rid"
    $shaderDirectory = if ($vulkan) { 'vulkan' } else { 'directx12' }
    $shaderSuffix = if ($vulkan) { 'vk' } else { 'dx12' }
    $receipt = @{
        schemaVersion = 1
        runtimeIdentifier = $rid
        backend = if ($vulkan) { 'Vulkan' } else { 'Direct3D12' }
        producer = @{ repository = 'https://github.com/Albeoris/MonoGame'; commit = $producerCommit }
        packageVersion = $version
        shaderCompiler = $source.shaderCompiler
        stockShaders = @('AlphaTestEffect', 'BasicEffect', 'DualTextureEffect', 'EnvironmentMapEffect', 'SkinnedEffect', 'SpriteEffect' | ForEach-Object {
            @{ path = "native/monogame/$shaderDirectory/$_.$shaderSuffix.mgfxo.h"; sha256 = $fakeSha256 }
        })
        exportedApiSha256 = $fakeSha256
    }
    if ($vulkan) {
        $referenceKey = if ($mac) { 'osx' } else { $rid }
        $receipt.upstreamCommit = $source.upstream.commit
        $receipt.referencePackageSha512 = $source.referencePackages[$referenceKey].sha512
        $receipt.dependencyCommits = $source.dependencies
        $receipt.patchSha256 = $source.patchSha256
        $receipt.desktopWindowPatchSha256 = $source.desktopWindowPatchSha256
        $receipt.faudioPatchSha256 = $source.faudioPatchSha256
        $receipt.recipeHashes = @{ 'vulkan/build.sh' = $fakeSha256; 'vulkan/FAudioCurveAlignment.patch' = $source.faudioPatchSha256 }
        $receipt.toolchain = @{ configuration = 'Release'; cppStandard = 'c++17' }
        $receipt.outputSha256 = Get-Hash $libraryPath
    }
    else {
        $receipt.upstream = $source.upstream
        $receipt.referencePackageSha512 = $source.referencePackageSha512
        $receipt.dependencies = $source.dependencies
        $receipt.package = $source.package
        $receipt.version = $source.version
        $receipt.configuration = 'Release'
        $receipt.patchSha256 = $source.patchSha256
        $receipt.recipeSha256 = $fakeSha256
        $receipt.buildScriptSha256 = $fakeSha256
        $receipt.exportedSymbols = 140
        $receipt.files = @(@{ path = $library; sha256 = Get-Hash $libraryPath })
    }
    if ($mac) {
        $receipt.moltenVK = @{ version = '1.4.2'; sha256 = 'f95765a6229cb7b915990a2890ce12ebe36a730b021545d3d52ae69ce4c4024e' }
        Set-Content -LiteralPath (Join-Path $directory 'licenses/MoltenVK.LICENSE') 'Synthetic MoltenVK notice'
    }
    $assetName = "Memoria-MonoGame-$version-$backend-$rid.zip"
    $uri = "https://github.com/Albeoris/MonoGame/releases/download/memoria-native-$version/$assetName"
    return @{
        pin = $Pin
        receipt = $receipt
        directory = $directory
        library = $library
        output = Join-Path $testRoot "$backend-$rid-output"
        asset = Join-Path $testRoot $assetName
        cachedAsset = Join-Path $cache "$version/$assetName"
        uri = $uri
    }
}

function Publish-Fixture($Fixture) {
    $Fixture.receipt | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath (Join-Path $Fixture.directory 'native-runtime.json')
    [IO.File]::Delete($Fixture.asset)
    [IO.Compression.ZipFile]::CreateFromDirectory($Fixture.directory, $Fixture.asset)
    $assets[$Fixture.uri] = $Fixture.asset
    $Fixture.pin.sha256 = Get-Hash $Fixture.asset
    Write-Lock
}

function Restore-Fixture($Fixture, [string]$Output, [switch]$VerifyOnly) {
    & $restore -Backend $Fixture.pin.backend -RuntimeIdentifier $Fixture.pin.runtimeIdentifier -OutputDirectory $Output -CacheDirectory $cache -LockFile $lockFile -VerifyOnly:$VerifyOnly 6>$null
}

function Test-BuildScopeSelection {
    $scriptRoot = Join-Path $testRoot 'build-input'
    $tools = Join-Path $scriptRoot 'tools'
    $artifacts = Join-Path $scriptRoot 'artifacts'
    $report = Join-Path $scriptRoot 'tests/Shared'
    New-Item -ItemType Directory -Path $tools, $report -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $product 'Build.ps1') -Destination $scriptRoot
    'param([string[]]$Projects)' | Set-Content -LiteralPath (Join-Path $report 'Report-TestResources.ps1')
    @'
param($Backend, $RuntimeIdentifier, $OutputDirectory, $CacheDirectory)
if ($Backend -cne 'vulkan' -or $RuntimeIdentifier -cne 'linux-x64' -or $CacheDirectory -cne $env:MEMORIA_NATIVE_PACKAGE_CACHE) {
    throw 'Portable packaging selected the wrong package or archive cache.'
}
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
Add-Content -LiteralPath (Join-Path $PSScriptRoot 'calls.txt') 'package'
Set-Content -LiteralPath (Join-Path $PSScriptRoot 'vulkan-package-path.txt') $OutputDirectory
'@ | Set-Content -LiteralPath (Join-Path $tools 'Restore-NativeRuntimePackage.ps1')
    @'
param($RuntimeIdentifier, $OutputDirectory, $Distro)
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
Add-Content -LiteralPath (Join-Path $PSScriptRoot 'calls.txt') 'source'
'@ | Set-Content -LiteralPath (Join-Path $tools 'Build-NativeVulkan.ps1')
    $dotnetCalls = [Collections.Generic.List[object]]::new()
    function dotnet {
        $dotnetCalls.Add([string[]]$args)
        foreach ($argument in $args) {
            if ($argument -like '-p:MemoriaNativeVulkanDirectory=*' -and ![IO.Directory]::Exists($argument.Split('=', 2)[1])) {
                throw 'The portable graph received an unprepared native runtime directory.'
            }
        }
        $global:LASTEXITCODE = 0
    }
    $build = Join-Path $scriptRoot 'Build.ps1'
    $selection = Join-Path $tools 'calls.txt'
    $previousCache = $env:MEMORIA_NATIVE_PACKAGE_CACHE
    $previousFeed = $env:MEMORIA_NUGET_FEED
    try {
        $env:MEMORIA_NATIVE_PACKAGE_CACHE = Join-Path $scriptRoot 'offline-native'
        $env:MEMORIA_NUGET_FEED = Join-Path $scriptRoot 'offline-nuget'
        & $build -Scope Portable -RuntimeIdentifier linux-x64 -Test 6>$null
        $graphPath = Join-Path $artifacts 'build/linux-x64/graph'
        $verifiedVulkan = Get-Content -LiteralPath (Join-Path $tools 'vulkan-package-path.txt')
        if ((Get-Content -LiteralPath $selection -Raw).Trim() -cne 'package' -or
            $dotnetCalls.Count -eq 0 -or
            $dotnetCalls[0][0] -cne 'build' -or
            $dotnetCalls[0][1] -cne 'Memoria.FF8.Portable.slnx' -or
            $dotnetCalls[0] -cnotcontains $graphPath -or
            $dotnetCalls[0] -cnotcontains '-p:MemoriaNativePackages=true' -or
            $dotnetCalls[0] -cnotcontains "-p:MemoriaNativePackagesCache=$env:MEMORIA_NATIVE_PACKAGE_CACHE" -or
            $dotnetCalls[0] -cnotcontains "-p:MemoriaNativeVulkanDirectory=$verifiedVulkan") {
            throw 'Release portable graph did not build against the verified Vulkan package.'
        }
        $expectedTestProjects = @(
            'tests/Memoria.FF8.Platform.Tests'
            'tests/Memoria.FF8.Bootstrap.Tests'
            'tests/Memoria.FF8.Audio.Tests'
            'tests/Memoria.FF8.Presentation.Tests'
            'tests/Memoria.Launcher.Tests'
            'tests/Memoria.FF8.LinuxTesting.Tests'
            'tests/Memoria.FieldEditor.Tests'
            'tests/Memoria.FF9.Runtime.Tests'
        )
        $actualTestProjects = @(foreach ($call in ($dotnetCalls | Select-Object -Skip 1)) {
            if ($call.Count -lt 8 -or
                ($call[0..1] -join ' ') -cne 'run --project' -or
                ($call[3..5] -join ' ') -cne '-c Release --no-build' -or
                $call[6] -cne '--artifacts-path' -or
                $call[7] -cne $graphPath -or
                $call -cnotcontains '-p:MemoriaBuildRuntimeIdentifier=linux-x64' -or
                $call -cnotcontains '-p:MemoriaGraphicsBackend=Vulkan') {
                throw "Release portable test did not use the already built Vulkan graph: dotnet $($call -join ' ')"
            }
            if ($call[2] -ceq 'tests/Memoria.FF9.Runtime.Tests') {
                if ([Array]::IndexOf($call, '--') -ne $call.Length - 2 -or $call[-1] -cne '--synthetic') {
                    throw 'Portable FFIX tests must run only synthetic checks.'
                }
            }
            elseif ($call -ccontains '--') {
                throw "Unexpected test arguments for $($call[2])."
            }
            $call[2]
        })
        if ((($actualTestProjects | Sort-Object) -join ',') -cne (($expectedTestProjects | Sort-Object) -join ',')) {
            throw "Release portable tests ran an unexpected set of projects: $($actualTestProjects -join ', ')."
        }
        if (@(Get-ChildItem -LiteralPath $artifacts -Directory -Filter 'native-packages-work-*').Count -ne 0) {
            throw 'Portable packaging left an extracted native work directory.'
        }
        $dotnetCalls.Clear()
        & $build -Scope Launcher -RuntimeIdentifier linux-x64 6>$null
        if ((Get-Content -LiteralPath $selection -Raw).Trim() -cne 'package' -or
            $dotnetCalls.Count -ne 1 -or
            $dotnetCalls[0][0] -cne 'publish' -or
            $dotnetCalls[0][1] -cne 'src/Memoria.Launcher/Memoria.Launcher.csproj') {
            throw 'Launcher-only publishing unexpectedly prepared native graphics.'
        }
        $expectedSelection = 'package'
        foreach ($sourceOptions in @(@{ Configuration = 'Debug' }, @{ BuildNativeFromSource = $true })) {
            $dotnetCalls.Clear()
            $expectedSelection += ',source'
            & $build -Scope Portable -RuntimeIdentifier linux-x64 @sourceOptions 6>$null
            if (((Get-Content -LiteralPath $selection) -join ',') -cne $expectedSelection -or
                $dotnetCalls.Count -ne 1 -or
                $dotnetCalls[0][0] -cne 'build' -or
                $dotnetCalls[0] -cnotcontains '-p:MemoriaNativeVulkanPrepared=true' -or
                $dotnetCalls[0] -ccontains '-p:MemoriaNativePackages=true') {
                throw 'Debug and explicit source portable builds must prepare the historical recipe.'
            }
        }
    }
    finally {
        $env:MEMORIA_NATIVE_PACKAGE_CACHE = $previousCache
        $env:MEMORIA_NUGET_FEED = $previousFeed
    }
}

try {
    foreach ($pin in $matrix) {
        $fixture = New-Fixture $pin
        Publish-Fixture $fixture
        $before = $downloads.Count
        Restore-Fixture $fixture $fixture.output
        Restore-Fixture $fixture $fixture.output
        Restore-Fixture $fixture $fixture.output -VerifyOnly
        if ($downloads.Count -ne $before + 1 -or !(Test-Path -LiteralPath (Join-Path $fixture.output $fixture.library) -PathType Leaf)) {
            throw 'Warm package verification must reuse the locked download and output.'
        }
        if ($pin.backend -eq 'vulkan' -and $pin.runtimeIdentifier -eq 'linux-x64') {
            $linuxFixture = $fixture
        }
    }

    # The final fixture is DX12. Earlier fixtures exercise all Vulkan RIDs.
    $before = $downloads.Count
    Add-Content -LiteralPath $fixture.cachedAsset 'Corrupted cache'
    Assert-Fails { Restore-Fixture $fixture $fixture.output -VerifyOnly } 'SHA-256 differs from the lock'
    $downloadFailures.Enqueue([OperationCanceledException]::new('Simulated download deadline'))
    $downloadFailures.Enqueue([Net.Http.HttpRequestException]::new('Simulated network failure'))
    Assert-Fails { Restore-Fixture $fixture $fixture.output 3>$null } 'after 2 attempts'
    if ($downloads.Count -ne $before + 2 -or @(Get-ChildItem -LiteralPath $cache -Recurse -Filter '*.tmp').Count -ne 0) {
        throw 'A failed download must stop after two attempts and leave no partial archive.'
    }
    $downloadFailures.Enqueue([OperationCanceledException]::new('Simulated download deadline'))
    Restore-Fixture $fixture $fixture.output 3>$null
    if ($downloads.Count -ne $before + 4) {
        throw 'Restore must retry a transient failure and repair the cache using the locked release.'
    }
    Add-Content -LiteralPath (Join-Path $fixture.output $fixture.library) 'Corrupted output'
    Assert-Fails { Restore-Fixture $fixture $fixture.output -VerifyOnly } 'does not match the authenticated archive'

    $invalidOutput = Join-Path $testRoot 'invalid-output'
    $fixture.receipt.backend = 'Vulkan'
    Publish-Fixture $fixture
    Assert-Fails { Restore-Fixture $fixture $invalidOutput } 'locked producer, backend, version and RID'
    $fixture.receipt.backend = 'Direct3D12'
    $fixture.receipt.stockShaders[0].sha256 = 'invalid'
    Publish-Fixture $fixture
    Assert-Fails { Restore-Fixture $fixture $invalidOutput } 'invalid stock shader entry'
    $fixture.receipt.stockShaders[0].sha256 = $fakeSha256
    $linuxFixture.receipt.desktopWindowPatchSha256 = $fakeSha256
    Publish-Fixture $linuxFixture
    Assert-Fails { Restore-Fixture $linuxFixture $invalidOutput } 'does not match the pinned DesktopWindow.patch source patch'

    $fixture.receipt.files[0].sha256 = '0' * 64
    Publish-Fixture $fixture
    Assert-Fails { Restore-Fixture $fixture $invalidOutput } 'library does not match its build receipt hash'
    $fixture.receipt.files[0].sha256 = Get-Hash (Join-Path $fixture.directory $fixture.library)
    Add-Content -LiteralPath (Join-Path $fixture.directory 'licenses/MonoGame-LICENSE.txt') 'Corrupted notice'
    Publish-Fixture $fixture
    Assert-Fails { Restore-Fixture $fixture $invalidOutput } 'changed dependency notice'
    Set-Content -LiteralPath (Join-Path $fixture.directory 'unexpected.txt') 'Unexpected archive entry'
    Publish-Fixture $fixture
    Assert-Fails { Restore-Fixture $fixture $invalidOutput } 'unexpected or duplicate entry'
    $fixture.pin.sha256 = '0' * 64
    Write-Lock
    Assert-Fails { Restore-Fixture $fixture $invalidOutput } 'downloaded native package SHA-256 differs from the lock'
    if ([IO.Directory]::Exists($invalidOutput) -or @(Get-ChildItem -LiteralPath $testRoot -Recurse -Filter '*.tmp').Count -ne 0) {
        throw 'A rejected package must leave no output or pending download.'
    }
    Test-BuildScopeSelection
    Write-Host 'Native package restoration and verification contracts passed.'
}
finally {
    [IO.Directory]::Delete($testRoot, $true)
}
