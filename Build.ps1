<#
.PARAMETER BuildNativeFromSource
Reproduce the patched MonoGame native libraries using the pinned source recipes.
Release distributions and portable builds otherwise restore the pinned binary packages.
.PARAMETER BuildDirect3D12FromSource
Build the Direct3D 12 runtime from its pinned source recipe for the Windows x64 distribution.
Release builds continue to restore the normal Vulkan package.
#>
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [ValidateSet('Distribution', 'Portable', 'Launcher')]
    [string]$Scope = 'Distribution',
    [ValidateSet('', 'win-x64', 'linux-x64', 'osx-x64', 'osx-arm64')]
    [string]$RuntimeIdentifier = '',
    [string]$ArtifactsDirectory = '',
    [switch]$Test,
    [switch]$TestPortable,
    [switch]$BuildNativeFromSource,
    [switch]$BuildDirect3D12FromSource
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if ($TestPortable -and ($Scope -ne 'Distribution' -or $Test)) {
    throw 'TestPortable requires the Distribution scope without Test.'
}

if (!$RuntimeIdentifier) {
    $RuntimeIdentifier = if ([OperatingSystem]::IsWindows()) { 'win-x64' } elseif ([OperatingSystem]::IsLinux()) { 'linux-x64' } elseif ([OperatingSystem]::IsMacOS()) { if ([Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq 'Arm64') { 'osx-arm64' } else { 'osx-x64' } } else { throw 'Unsupported desktop host.' }
}

if ($RuntimeIdentifier -like 'osx-*' -and $Scope -ne 'Portable') {
    # Homebrew's source-built SDK publishes its own runtime, which links Homebrew libraries and cannot ship in the bundle.
    $basePath = @(& dotnet --info | Select-String -Pattern '^\s*Base Path:\s*(.+)$' -List)
    if ($basePath.Count -eq 1 -and $basePath[0].Matches[0].Groups[1].Value -match '/(Cellar|opt)/dotnet/') {
        throw "The active .NET SDK is Homebrew's source-built 'dotnet' formula ($($basePath[0].Matches[0].Groups[1].Value.Trim())). Self-contained macOS publishes would link /opt/homebrew libraries. Install Microsoft's SDK instead (brew uninstall dotnet; brew install --cask dotnet-sdk, or https://dotnet.microsoft.com/download) and make it the first dotnet on PATH."
    }
}

function Invoke-DotNet {
    param([string[]]$Arguments)

    $timer = [Diagnostics.Stopwatch]::StartNew()
    try {
        & dotnet @Arguments
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Write-Host ('dotnet {0}: {1:F2}s.' -f ($Arguments -join ' '), $timer.Elapsed.TotalSeconds)
    }
}

function Invoke-DistributionPhase {
    param([string]$Name, [scriptblock]$Action)

    $timer = [Diagnostics.Stopwatch]::StartNew()
    try {
        & $Action
    }
    finally {
        $elapsed = $timer.Elapsed
        $distributionTimings[$Name] += $elapsed.TotalSeconds
        Write-Host ('{0}: {1:F2}s.' -f $Name, $elapsed.TotalSeconds)
    }
}

function Invoke-PortableTests {
    $testProjects = @('Memoria.FF8.Platform.Tests', 'Memoria.FF8.Bootstrap.Tests', 'Memoria.FF8.Audio.Tests', 'Memoria.FF8.Presentation.Tests', 'Memoria.Launcher.Tests', 'Memoria.FF8.LinuxTesting.Tests', 'Memoria.FieldEditor.Tests')
    & (Join-Path $root 'tests/Shared/Report-TestResources.ps1') -Projects $testProjects
    $previousFixtureNotice = $env:MEMORIA_TEST_FIXTURE_NOTICE_REPORTED
    try {
        $env:MEMORIA_TEST_FIXTURE_NOTICE_REPORTED = '1'
        foreach ($project in $testProjects) {
            Invoke-DotNet (@('run', '--project', "tests/$project", '-c', $Configuration, '--no-build') + $graphArguments)
        }
    }
    finally {
        $env:MEMORIA_TEST_FIXTURE_NOTICE_REPORTED = $previousFixtureNotice
    }
}

function Initialize-NativeVulkan {
    if ($useNativePackages) {
        & $restoreNative -Backend vulkan -RuntimeIdentifier $RuntimeIdentifier -CacheDirectory $nativeCache -OutputDirectory $nativeVulkan
    }
    else {
        & (Join-Path $root 'tools/Build-NativeVulkan.ps1') -RuntimeIdentifier $RuntimeIdentifier -OutputDirectory $nativeVulkan -Distro $env:MemoriaNativeVulkanDistro
    }
}

function Remove-NativePackageWork {
    if ([IO.Directory]::Exists($nativeWork)) {
        [IO.Directory]::Delete($nativeWork, $true)
    }
}

function Get-ModLibraryDirectoryName {
    param([string]$ModDirectory)

    # Match ModPackageInstaller.StateDirectoryFor using the original package path.
    $identity = if ([OperatingSystem]::IsWindows()) { $ModDirectory.ToUpperInvariant() } else { $ModDirectory }
    $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($identity))).Substring(0, 16).ToLowerInvariant()
    return '.memoria-mod-library-' + $hash
}

function Get-ConfiguredCustomModDirectories {
    # Read the same settings location as ApplicationPaths.Current on the build host.
    $userProfile = [Environment]::GetFolderPath([Environment+SpecialFolder]::UserProfile)
    $configurationRoot = if ([OperatingSystem]::IsWindows()) {
        [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
    } elseif ([OperatingSystem]::IsMacOS()) {
        Join-Path $userProfile 'Library/Application Support'
    } elseif ($env:XDG_CONFIG_HOME -and [IO.Path]::IsPathFullyQualified($env:XDG_CONFIG_HOME)) {
        $env:XDG_CONFIG_HOME
    } else {
        Join-Path $userProfile '.config'
    }
    $settingsPath = Join-Path $configurationRoot 'Memoria/FF8/launcher.json'
    if (Test-Path -LiteralPath $settingsPath -PathType Leaf) {
        $settings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json -AsHashtable
        if ($settings -is [Collections.IDictionary]) {
            foreach ($directory in @($settings['CustomModsDirectory']) + @($settings['PreviousCustomModsDirectories'])) {
                if ($directory -is [string] -and [IO.Path]::IsPathFullyQualified($directory)) {
                    [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($directory))
                }
            }
        }
    }
}

function Get-DistributionModDirectories {
    param([string]$Package)

    $comparer = if ([OperatingSystem]::IsWindows()) { [StringComparer]::OrdinalIgnoreCase } else { [StringComparer]::Ordinal }
    $comparison = if ([OperatingSystem]::IsWindows()) { [StringComparison]::OrdinalIgnoreCase } else { [StringComparison]::Ordinal }
    $separator = [IO.Path]::DirectorySeparatorChar
    $paths = [Collections.Generic.HashSet[string]]::new($comparer)
    $directories = @(Get-ChildItem -LiteralPath $Package -Directory -Force)
    $stateNames = @($directories | Where-Object Name -CLike '.memoria-mod-library-*' | ForEach-Object Name)
    foreach ($directory in $directories) {
        if ($comparer.Equals($directory.Name, 'Mods') -or $directory.Name -cin $stateNames -or (Get-ModLibraryDirectoryName $directory.FullName) -cin $stateNames) {
            [void]$paths.Add($directory.Name)
        }
    }

    # Settings identify nested custom roots without walking any mod content.
    foreach ($directory in Get-ConfiguredCustomModDirectories) {
        $relative = [IO.Path]::GetRelativePath($Package, $directory)
        if ([IO.Path]::IsPathRooted($relative) -or $relative -eq '..' -or $relative.StartsWith('..' + $separator, [StringComparison]::Ordinal)) {
            continue
        }
        if ($relative -eq '.') {
            throw "The generated package is configured as a custom mod directory: $Package"
        }
        $parent = [IO.Path]::GetDirectoryName($directory)
        $statePath = Join-Path $parent (Get-ModLibraryDirectoryName $directory)
        foreach ($path in @($directory, $statePath)) {
            if (!(Test-Path -LiteralPath $path -PathType Container)) {
                continue
            }
            $relative = [IO.Path]::GetRelativePath($Package, $path)
            if ($RuntimeIdentifier -like 'osx-*' -and $relative.Split($separator)[0] -eq 'Memoria.FF8.app') {
                throw "A custom mod directory is inside the signed application bundle: $directory"
            }
            for ($relativeAncestor = $relative; $relativeAncestor; $relativeAncestor = [IO.Path]::GetDirectoryName($relativeAncestor)) {
                $ancestor = Join-Path $Package $relativeAncestor
                if (([IO.File]::GetAttributes($ancestor) -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                    throw "A custom mod directory uses a linked package path: $ancestor"
                }
            }
            [void]$paths.Add($relative)
        }
    }

    # An ancestor move already preserves any of its descendants.
    $selected = [Collections.Generic.List[string]]::new()
    foreach ($relative in $paths | Sort-Object Length) {
        $ancestorSelected = $false
        foreach ($path in $selected) {
            if ($relative.StartsWith($path + $separator, $comparison)) {
                $ancestorSelected = $true
                break
            }
        }
        if (!$ancestorSelected) {
            $selected.Add($relative)
        }
    }
    return $selected
}

function Install-Distribution {
    param([string]$StagedPackage, [string]$StagedArchive, [string]$StagedRecompLauncherArchive, [string]$Package, [string]$Archive, [string]$RecompLauncherArchive)

    $packageParent = [IO.Path]::GetFullPath((Join-Path $artifacts 'package'))
    $Package = [IO.Path]::GetFullPath($Package)
    if ([IO.Path]::GetDirectoryName($Package) -cne $packageParent) {
        throw 'The package path is outside the package output directory.'
    }
    [IO.Directory]::CreateDirectory($packageParent) | Out-Null
    if (([IO.File]::GetAttributes($packageParent) -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "The package output directory is a link: $packageParent"
    }

    $previous = Join-Path $packageParent ($RuntimeIdentifier + '.previous-' + [Guid]::NewGuid().ToString('N'))
    $previousRecompLauncherArchive = "$StagedRecompLauncherArchive.previous"
    $lockPath = Join-Path $packageParent ($RuntimeIdentifier + '.lock')
    $installLock = [IO.File]::Open($lockPath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    try {
        $previousMoved = $false
        $packageInstalled = $false
        $previousRecompLauncherMoved = $false
        $recompLauncherInstalled = $false
        $preserved = [Collections.Generic.List[string]]::new()
        try {
            if (Test-Path -LiteralPath $Package) {
                if (([IO.File]::GetAttributes($Package) -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                    throw "The package directory is a link: $Package"
                }
                $modPaths = @(Get-DistributionModDirectories $Package)
                foreach ($relative in $modPaths) {
                    $destination = Join-Path $StagedPackage $relative
                    if (Test-Path -LiteralPath $destination) {
                        $isModsDirectory = $relative -ceq 'Mods' -or ([OperatingSystem]::IsWindows() -and $relative -eq 'Mods')
                        if (!$isModsDirectory) {
                            throw "An installed mod directory conflicts with the generated package: $(Join-Path $Package $relative)"
                        }
                        foreach ($modDirectory in $modDirectories) {
                            [IO.Directory]::Delete((Join-Path $destination $modDirectory))
                        }
                        [IO.Directory]::Delete($destination)
                    }
                    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($destination)) | Out-Null
                }

                [IO.Directory]::Move($Package, $previous)
                $previousMoved = $true
                foreach ($relative in $modPaths) {
                    [IO.Directory]::Move((Join-Path $previous $relative), (Join-Path $StagedPackage $relative))
                    $preserved.Add($relative)
                }
            }
            [IO.Directory]::Move($StagedPackage, $Package)
            $packageInstalled = $true
            if ($StagedRecompLauncherArchive) {
                if ([IO.File]::Exists($RecompLauncherArchive)) {
                    [IO.File]::Move($RecompLauncherArchive, $previousRecompLauncherArchive)
                    $previousRecompLauncherMoved = $true
                }
                [IO.File]::Move($StagedRecompLauncherArchive, $RecompLauncherArchive)
                $recompLauncherInstalled = $true
            }
            [IO.File]::Move($StagedArchive, $Archive, $true)
        }
        catch {
            $installFailure = $_
            try {
                if ($recompLauncherInstalled) {
                    [IO.File]::Move($RecompLauncherArchive, $StagedRecompLauncherArchive)
                }
                if ($previousRecompLauncherMoved) {
                    [IO.File]::Move($previousRecompLauncherArchive, $RecompLauncherArchive)
                }
                if ($packageInstalled) {
                    [IO.Directory]::Move($Package, $StagedPackage)
                }
                foreach ($relative in $preserved) {
                    [IO.Directory]::Move((Join-Path $StagedPackage $relative), (Join-Path $previous $relative))
                }
                if ($previousMoved) {
                    [IO.Directory]::Move($previous, $Package)
                }
            }
            catch {
                throw "Package replacement failed ($installFailure). Rollback failed ($_). Check the package at '$Package', staging at '$StagedPackage', previous package at '$previous' and previous RecompLauncher archive at '$previousRecompLauncherArchive'."
            }
            throw $installFailure
        }
        if ($previousRecompLauncherMoved) {
            [IO.File]::Delete($previousRecompLauncherArchive)
        }

        if ($previousMoved) {
            $resolvedPrevious = [IO.Path]::GetFullPath($previous)
            if ([IO.Path]::GetDirectoryName($resolvedPrevious) -cne $packageParent) {
                throw 'The previous package path is outside the package output directory.'
            }
            Remove-Item -LiteralPath $resolvedPrevious -Recurse -Force
        }
    }
    finally {
        $installLock.Dispose()
    }
}

$root = $PSScriptRoot
$artifacts = if ($ArtifactsDirectory) { [IO.Path]::GetFullPath($ArtifactsDirectory) } else { Join-Path $root 'artifacts' }
$buildId = [Guid]::NewGuid().ToString('N')
$nativeWork = Join-Path $artifacts ('native-packages-work-' + $buildId)
$useNativePackages = $Scope -ne 'Launcher' -and $Configuration -eq 'Release' -and !$BuildNativeFromSource
$useNativeDirect3D12Package = $useNativePackages -and !$BuildDirect3D12FromSource
$nativeDirect3D12 = if ($useNativeDirect3D12Package) { Join-Path $nativeWork 'dx12' } else { Join-Path $artifacts 'native-dx12' }
$nativePackageArguments = @()
if ($useNativePackages) {
    $nativeCache = if ($env:MEMORIA_NATIVE_PACKAGE_CACHE) { [IO.Path]::GetFullPath($env:MEMORIA_NATIVE_PACKAGE_CACHE) } else { Join-Path $artifacts 'native-packages' }
    $restoreNative = Join-Path $root 'tools/Restore-NativeRuntimePackage.ps1'
    $nativeVulkan = Join-Path $nativeWork 'vulkan'
    $nativePackageArguments = @('-p:MemoriaNativePackages=true', ('-p:MemoriaNativePackagesCache=' + $nativeCache))
}
else {
    $nativeVulkan = Join-Path $artifacts "native-vulkan/$RuntimeIdentifier"
}
$nativeVulkanArguments = $nativePackageArguments + @('-p:MemoriaNativeVulkanDirectory=' + $nativeVulkan)
if (!$useNativePackages) {
    $nativeVulkanArguments += '-p:MemoriaNativeVulkanPrepared=true'
}
$graphBuild = Join-Path $artifacts ('build/' + $RuntimeIdentifier + '/graph')
$precompile = if ($Configuration -eq 'Release') { 'true' } else { 'false' }
$graphArguments = @('--artifacts-path', $graphBuild, ('-p:MemoriaBuildRuntimeIdentifier=' + $RuntimeIdentifier), '-p:SelfContained=true', ('-p:MemoriaTargetRuntime=' + $RuntimeIdentifier), '-p:MemoriaGraphicsBackend=Vulkan', '-p:TargetFramework=net10.0', '-p:DebugType=None', '-p:DebugSymbols=false', '-p:PublishTrimmed=false', '-p:ShouldUnsetParentConfigurationAndPlatform=false')
$graphArguments += '-p:MemoriaPrecompile=' + $precompile
if ($env:MEMORIA_FF8_PSF_DECODER_DIRECTORY) {
    $graphArguments += @(('-p:MemoriaPsfDecoderDirectory=' + [IO.Path]::GetFullPath($env:MEMORIA_FF8_PSF_DECODER_DIRECTORY)), '-p:MemoriaPsfDecoderPrepared=true')
}
if ($Scope -ne 'Distribution') {
    Push-Location $root
    try {
        if ($Scope -eq 'Portable') {
            # Match the complete native graph so this subset updates incrementally
            # after packaging, while still building on a standalone invocation.
            Initialize-NativeVulkan
            Invoke-DotNet (@('build', 'Memoria.FF8.Portable.slnx', '-c', $Configuration, '-m:1') + $graphArguments + $nativeVulkanArguments)
            if ($Test) {
                Invoke-PortableTests
            }
        }
        else {
            $destination = Join-Path $artifacts "launcher/$RuntimeIdentifier"
            Invoke-DotNet @('publish', 'src/Memoria.Launcher/Memoria.Launcher.csproj', '-c', $Configuration, '-r', $RuntimeIdentifier, '--self-contained', 'true', '-p:PublishTrimmed=false', '-o', $destination)
            if ($Test) {
                Invoke-DotNet @('run', '--project', 'tests/Memoria.Launcher.Tests', '-c', $Configuration)
            }
            Write-Host "Launcher-only payload (game host supplied separately): $destination"
        }
    }
    finally {
        Pop-Location
        Remove-NativePackageWork
    }
    return
}
$distributionTimer = [Diagnostics.Stopwatch]::StartNew()
$distributionTimings = [ordered]@{
    'Native Vulkan' = $null
    'Native Direct3D 12' = $null
    'Managed build graph' = $null
    'Managed publish / ReadyToRun' = $null
    'Payload validation' = $null
    'macOS signing' = $null
    'Archive creation' = $null
    'Frozen Windows updater validation' = $null
    'Archive and current updater validation' = $null
    'RecompLauncher archive creation and validation' = $null
    'Portable tests' = $null
}
$package = Join-Path $artifacts ('package/' + $RuntimeIdentifier)
$staging = Join-Path $artifacts ('staging-' + $buildId)
$suffix = if ($RuntimeIdentifier -eq 'win-x64') { '.zip' } else { '.tar.gz' }
$archive = Join-Path $artifacts ('Memoria-FF8-' + $RuntimeIdentifier + $suffix)
$stagedArchive = Join-Path $artifacts ('staging-' + $buildId + $suffix)
$recompLauncherArchiveName = & (Join-Path $root 'tools/packaging/Get-RecompLauncherArchiveName.ps1') -RuntimeIdentifier $RuntimeIdentifier
$recompLauncherArchive = $stagedRecompLauncherArchive = $null
if ($recompLauncherArchiveName) {
    $recompLauncherArchive = Join-Path $artifacts $recompLauncherArchiveName
    $stagedRecompLauncherArchive = Join-Path $artifacts ('staging-' + $buildId + '-' + $recompLauncherArchiveName)
}
$payload = $staging
if ($RuntimeIdentifier -like 'osx-*') {
    $payload = Join-Path $staging 'Memoria.FF8.app/Contents/Resources'
}
$data = Join-Path $payload 'Data'
$extension = if ($RuntimeIdentifier -eq 'win-x64') { '.exe' } else { '' }
$executable = 'Memoria.FF8' + $extension
$launcherName = 'Memoria.Launcher' + $extension
$editorName = if ($RuntimeIdentifier -eq 'win-x64') { 'Memoria.FieldEditor.exe' } else { 'Memoria.FF8' }
$backends = if ($RuntimeIdentifier -eq 'win-x64') { @(@{ Name = 'Vulkan'; Directory = 'vulkan' }, @{ Name = 'Direct3D12'; Directory = 'dx12' }) } else { @(@{ Name = 'Vulkan'; Directory = 'vulkan' }) }
$hostAssets = @()
$launcher = Join-Path $staging 'launcher'
$modDirectories = @('Tonberry', 'Demaster', 'Junction')
New-Item -ItemType Directory -Force -Path $data, $launcher | Out-Null
foreach ($directory in $modDirectories) {
    New-Item -ItemType Directory -Path (Join-Path $payload "Mods/$directory") | Out-Null
}

$buildProperties = [xml](Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw)
$bundledMods = Join-Path $root 'Mods/Memoria'
$bundledComponentNames = $buildProperties.SelectSingleNode('/Project/ItemGroup/BundledMemoriaComponent').GetAttribute('Include').Split(';')
$bundledModFiles = foreach ($component in $bundledComponentNames) {
    Get-ChildItem -LiteralPath (Join-Path $bundledMods $component) -File -Recurse
}
foreach ($file in $bundledModFiles) {
    $relative = 'Data/BundledMods/Memoria/' + [IO.Path]::GetRelativePath($bundledMods, $file.FullName).Replace('\', '/')
    $destination = Join-Path $payload $relative
    New-Item -ItemType Directory -Force -Path ([IO.Path]::GetDirectoryName($destination)) | Out-Null
    Copy-Item -LiteralPath $file.FullName -Destination $destination
}
Push-Location $root
try {
    & (Join-Path $root 'tools/Update-Shaders.ps1') -Check
    Invoke-DistributionPhase 'Native Vulkan' {
        Initialize-NativeVulkan
    }
    if ($RuntimeIdentifier -eq 'win-x64') {
        Invoke-DistributionPhase 'Native Direct3D 12' {
            if ($useNativeDirect3D12Package) {
                & $restoreNative -Backend dx12 -RuntimeIdentifier $RuntimeIdentifier -CacheDirectory $nativeCache -OutputDirectory $nativeDirect3D12
            }
            else {
                & (Join-Path $root 'tools/Build-NativeDirect3D12.ps1') -OutputDirectory $nativeDirect3D12 -BuildDirectory (Join-Path $artifacts 'native-dx12-build')
            }
        }
    }
    $solution = if ($TestPortable) { 'Memoria.FF8.Distribution.slnx' } else { 'Memoria.FF8.Native.slnx' }
    $buildNodes = if ($TestPortable) { '-m:2' } else { '-m:1' }
    Invoke-DistributionPhase 'Managed build graph' {
        Invoke-DotNet (@('build', $solution, '-c', $Configuration, $buildNodes) + $graphArguments + $nativeVulkanArguments)
    }
    $publishArguments = @('-c', $Configuration, '-r', $RuntimeIdentifier, '--self-contained', 'true', '-p:DebugType=None', '-p:DebugSymbols=false', '-p:PublishTrimmed=false', ('-p:MemoriaPrecompile=' + $precompile))
    foreach ($backend in $backends) {
        $hostOutput = Join-Path $data ('Game/' + $backend.Directory)
        $hostBuild = if ($backend.Name -eq 'Vulkan') { $graphBuild } else { Join-Path $artifacts ('build/' + $RuntimeIdentifier + '/' + $backend.Directory) }
        $hostAssets += Join-Path $hostBuild 'obj/Memoria.FF8.App/project.assets.json'
        $nativePublishArguments = @()
        if ($backend.Name -eq 'Vulkan') {
            $nativePublishArguments += $nativeVulkanArguments
        }
        if ($env:MEMORIA_FF8_PSF_DECODER_DIRECTORY) {
            $nativePublishArguments += @(('-p:MemoriaPsfDecoderDirectory=' + [IO.Path]::GetFullPath($env:MEMORIA_FF8_PSF_DECODER_DIRECTORY)), '-p:MemoriaPsfDecoderPrepared=true')
        }
        if ($RuntimeIdentifier -eq 'win-x64' -and $backend.Name -eq 'Direct3D12') {
            $nativePublishArguments += '-p:MemoriaNativeDirect3D12Directory=' + $nativeDirect3D12
            if ($useNativeDirect3D12Package) {
                $nativePublishArguments += $nativePackageArguments
            }
            else {
                $nativePublishArguments += '-p:MemoriaNativeDirect3D12Prepared=true'
            }
        }
        Invoke-DistributionPhase 'Managed publish / ReadyToRun' {
            if ($backend.Name -eq 'Vulkan') {
                Invoke-DotNet (@('publish', 'src/Memoria.FF8.App/Memoria.FF8.App.csproj', '-c', $Configuration, '--no-build', '-o', $hostOutput, '-p:PublishSingleFile=false') + $graphArguments + $nativePublishArguments)
            }
            else {
                Invoke-DotNet (@('publish', 'src/Memoria.FF8.App/Memoria.FF8.App.csproj', '-o', $hostOutput, '--artifacts-path', $hostBuild, ('-p:MemoriaGraphicsBackend=' + $backend.Name), '-p:PublishSingleFile=false', '-m:1') + $nativePublishArguments + $publishArguments)
            }
        }
        if ($backend.Name -eq 'Vulkan') {
            $nativeNotices = Join-Path $data 'licenses/MonoGame.Native.Vulkan'
            New-Item -ItemType Directory -Force -Path $nativeNotices | Out-Null
            Get-ChildItem -LiteralPath (Join-Path $nativeVulkan 'licenses') -Force | Copy-Item -Destination $nativeNotices -Recurse -Force
        }
        if ($RuntimeIdentifier -eq 'win-x64' -and $backend.Name -eq 'Direct3D12') {
            $nativeReceipt = Get-Content -LiteralPath (Join-Path $nativeDirect3D12 'native-runtime.json') -Raw | ConvertFrom-Json
            $nativeLock = Get-Content -LiteralPath (Join-Path $root 'vendor/MonoGame.Native.DX12/native-runtime-lock.json') -Raw | ConvertFrom-Json
            $runtimeFile = @($nativeReceipt.files | Where-Object path -CEQ 'mgruntime.dll')
            if ($nativeReceipt.schemaVersion -ne 1 -or $nativeReceipt.runtimeIdentifier -cne 'win-x64' -or $nativeReceipt.backend -cne 'Direct3D12' -or $nativeReceipt.version -cne $nativeLock.version -or $nativeReceipt.upstream.commit -cne $nativeLock.upstream.commit -or $nativeReceipt.patchSha256 -cne $nativeLock.patchSha256 -or $runtimeFile.Count -ne 1) {
                throw 'The patched Direct3D 12 runtime receipt does not match the locked source recipe.'
            }
            if ((Get-FileHash -LiteralPath (Join-Path $nativeDirect3D12 'mgruntime.dll') -Algorithm SHA256).Hash.ToLowerInvariant() -cne $runtimeFile[0].sha256) {
                throw 'The patched Direct3D 12 runtime does not match its build receipt.'
            }
            Copy-Item -LiteralPath (Join-Path $nativeDirect3D12 'mgruntime.dll'), (Join-Path $nativeDirect3D12 'native-runtime.json') -Destination $hostOutput -Force
            $nativeNotices = Join-Path $data 'licenses/MonoGame.Native.DX12'
            New-Item -ItemType Directory -Force -Path $nativeNotices | Out-Null
            Get-ChildItem -LiteralPath (Join-Path $nativeDirect3D12 'licenses') -Force | Copy-Item -Destination $nativeNotices -Recurse -Force
        }
        if ($RuntimeIdentifier -like 'osx-*') {
            & (Join-Path $root 'tools/Get-MoltenVK.ps1') -Destination $hostOutput
        }
        Invoke-DistributionPhase 'Payload validation' {
            $prepared = if ($backend.Name -eq 'Vulkan') { $nativeVulkan } else { $nativeDirect3D12 }
            $library = switch ($RuntimeIdentifier) {
                'win-x64' { 'mgruntime.dll' }
                'linux-x64' { 'libmgruntime.so' }
                default { 'libmgruntime.dylib' }
            }
            foreach ($file in @($library, 'native-runtime.json')) {
                $published = Join-Path $hostOutput $file
                if ((Get-FileHash -LiteralPath $published -Algorithm SHA256).Hash -cne (Get-FileHash -LiteralPath (Join-Path $prepared $file) -Algorithm SHA256).Hash) {
                    throw "The published $($backend.Name) host does not match the verified native runtime: $file."
                }
            }
            if ($useNativePackages -and $RuntimeIdentifier -like 'osx-*') {
                $staticNotice = Join-Path $prepared 'licenses/MoltenVK.LICENSE'
                $dynamicNotice = Join-Path $hostOutput 'MoltenVK.LICENSE'
                if ((Get-FileHash -LiteralPath $staticNotice -Algorithm SHA256).Hash -cne (Get-FileHash -LiteralPath $dynamicNotice -Algorithm SHA256).Hash) {
                    throw 'The native package MoltenVK notice differs from the pinned MoltenVK distribution.'
                }
            }
            Invoke-DotNet (@('run', '--project', 'tools/Memoria.FF8.Distribution.Check', '-c', $Configuration, '--no-build') + $graphArguments + @('--', $hostOutput, $RuntimeIdentifier))
            Invoke-DotNet (@('run', '--project', 'tools/Memoria.FF8.Distribution.Check', '-c', $Configuration, '--no-build') + $graphArguments + @('--', '--graphics-payload', $hostOutput, $backend.Name, (Join-Path $root 'tools/shader-manifest.json'), $RuntimeIdentifier))
        }
    }
    Invoke-DistributionPhase 'Managed publish / ReadyToRun' {
        Invoke-DotNet (@('publish', 'src/Memoria.FF8.Bootstrap/Memoria.FF8.Bootstrap.csproj', '-c', $Configuration, '--no-build', '-o', $data, '-p:PublishSingleFile=false') + $graphArguments)
        Invoke-DotNet (@('publish', 'src/Memoria.FieldEditor/Memoria.FieldEditor.csproj', '-c', $Configuration, '--no-build', '-o', (Join-Path $data 'FieldEditor'), '-p:PublishSingleFile=false') + $graphArguments)
        if ($RuntimeIdentifier -ne 'win-x64') {
            # Older Unix updaters require a known executable name for mode 0755.
            Move-Item -LiteralPath (Join-Path $data 'FieldEditor/Memoria.FieldEditor') -Destination (Join-Path $data "FieldEditor/$editorName")
        }
        # Released updaters still verify this executable and its inventory before starting the new launcher.
        Invoke-DotNet (@('publish', 'src/Memoria.FF8.Music/Memoria.FF8.Music.csproj', '-c', $Configuration, '--no-build', '-o', (Join-Path $data 'audio-host'), '-p:PublishSingleFile=false') + $graphArguments)
        Invoke-DotNet (@('publish', 'src/Memoria.Launcher/Memoria.Launcher.csproj', '-c', $Configuration, '--no-build', '-o', $launcher, '-p:PublishDocumentationFile=false', '-p:PublishReferencesDocumentationFiles=false') + $graphArguments)
    }
    Invoke-DistributionPhase 'Payload validation' {
        Invoke-DotNet (@('run', '--project', 'tools/Memoria.FF8.Distribution.Check', '-c', $Configuration, '--no-build') + $graphArguments + @('--', '--native-image', $RuntimeIdentifier, (Join-Path $data $executable)))
        Invoke-DotNet (@('run', '--project', 'tools/Memoria.FF8.Distribution.Check', '-c', $Configuration, '--no-build') + $graphArguments + @('--', '--native-image', $RuntimeIdentifier, (Join-Path $data ('FieldEditor/' + $editorName))))
    }

    if ($Test) {
        Invoke-DotNet @('run', '--project', 'tests/Memoria.FF8.Remastered.Tests', '-c', $Configuration)
        $previousAppPath = $env:MEMORIA_FF8_APP_PATH
        try {
            $env:MEMORIA_FF8_APP_PATH = Join-Path $data 'Memoria.FF8.exe'
            Invoke-DotNet @('run', '--project', 'tests/Memoria.Launcher.Tests', '-c', $Configuration)
            Invoke-DotNet @('run', '--project', 'tests/Memoria.FF8.App.Tests', '-c', $Configuration, '--', '--filter-class', '*Remastered*', '--filter-class', '*FieldActorCaptureTests', '--filter-class', '*OpeningPresentationTests')
        }
        finally {
            $env:MEMORIA_FF8_APP_PATH = $previousAppPath
        }
        Invoke-DotNet @('run', '--project', 'tests/Memoria.FF8.Ui.Tests', '-c', $Configuration)
        Invoke-DotNet @('run', '--project', 'tests/Memoria.FF8.Assets.Tests', '-c', $Configuration, '--', '--filter-class', '*FieldPoseInterpolationTests', '--filter-class', '*FieldRenderInterpolationTests')
        Invoke-DotNet @('run', '--project', 'tests/Memoria.FF8.Runtime.Tests', '-c', $Configuration)
        Invoke-DotNet @('run', '--project', 'tests/Memoria.FF8.Platform.Tests', '-c', $Configuration, '--', '--filter-class', '*SteamAchievementBackendTests')
    }

    $hostExecutables = @($executable, ('audio-host/Memoria.FF8.Music' + $extension), ('FieldEditor/' + $editorName)) + @($backends | ForEach-Object { 'Game/' + $_.Directory + '/' + $executable; 'Game/' + $_.Directory + '/Memoria.PsfDecoder' + $extension })
    foreach ($relative in $hostExecutables) {
        if (!(Test-Path -LiteralPath (Join-Path $data $relative) -PathType Leaf)) {
            throw "Incomplete distribution: Data/$relative is missing."
        }
    }
    if ($RuntimeIdentifier -eq 'win-x64') {
        New-Item -ItemType Directory -Force -Path (Join-Path $data 'Steam') | Out-Null
        Copy-Item -LiteralPath (Join-Path $root 'vendor/Steamworks/redistributable_bin/win64/steam_api64.dll') -Destination (Join-Path $data 'Steam')
        Copy-Item -LiteralPath (Join-Path $root 'vendor/Steamworks/README.md') -Destination (Join-Path $data 'Steam/NOTICE.md')
    }
    $launcherExecutable = Join-Path $launcher $launcherName
    if (!(Test-Path -LiteralPath $launcherExecutable -PathType Leaf)) {
        throw "The launcher publish did not produce $launcherName."
    }
    Invoke-DistributionPhase 'Payload validation' {
        Invoke-DotNet (@('run', '--project', 'tools/Memoria.FF8.Distribution.Check', '-c', $Configuration, '--no-build') + $graphArguments + @('--', '--native-image', $RuntimeIdentifier, $launcherExecutable))
    }
    $launcherNotices = Join-Path $launcher 'ThirdParty'
    if (Test-Path -LiteralPath $launcherNotices -PathType Container) {
        Move-Item -LiteralPath $launcherNotices -Destination (Join-Path $data 'LauncherThirdParty')
    }
    if ($RuntimeIdentifier -eq 'win-x64') {
        Move-Item -LiteralPath $launcherExecutable -Destination $payload
        if (@(Get-ChildItem -LiteralPath $launcher -Force).Count -ne 0) {
            throw 'The Windows single-file launcher produced unexpected companion files. Its complete runtime must be embedded before packaging.'
        }
    }
    else {
        Get-ChildItem -LiteralPath $launcher | Move-Item -Destination $payload
    }
    if ($RuntimeIdentifier -like 'osx-*') {
        $bundleLauncher = Join-Path $staging 'Memoria.FF8.app/Contents/MacOS/Memoria.Launcher'
        Invoke-DistributionPhase 'macOS signing' {
            Invoke-DotNet (@('build', 'src/Memoria.Launcher/Memoria.Launcher.csproj', '--no-restore', '-c', $Configuration, '-t:CreateMacBundleLauncher', ('-p:MacBundleLauncherPath=' + $bundleLauncher)) + $graphArguments)
        }
        if ([OperatingSystem]::IsMacOS()) {
            [IO.File]::SetUnixFileMode($bundleLauncher, [IO.UnixFileMode]493)
        }
    }
    if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($launcher)) -ne [IO.Path]::GetFullPath($staging)) {
        throw 'The launcher staging path is outside the generated staging directory.'
    }
    Remove-Item -LiteralPath $launcher -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $root 'LICENSE'), (Join-Path $root 'THIRD-PARTY.md') -Destination $data
    Copy-Item -LiteralPath (Join-Path $root 'tools/shader-manifest.json') -Destination (Join-Path $data 'shader-manifest.json')
    Copy-Item -LiteralPath (Join-Path $root 'vendor/Albeoris.Frameworks/LICENSE') -Destination (Join-Path $data 'Albeoris.Frameworks.LICENSE')
    Copy-Item -LiteralPath (Join-Path $root 'vendor/EvilForest/LICENSE') -Destination (Join-Path $data 'EvilForest.LICENSE')
    Copy-Item -LiteralPath (Join-Path $root 'vendor/Topten.RichTextKit.Bidi/LICENSE.txt') -Destination (Join-Path $data 'Text.Unicode.LICENSE')
    Copy-Item -LiteralPath (Join-Path $root 'vendor/Topten.RichTextKit.Bidi/UNICODE-LICENSE.txt') -Destination (Join-Path $data 'Text.Unicode.Data.LICENSE')
    Copy-Item -LiteralPath (Join-Path $root 'vendor/Topten.RichTextKit.Bidi/UNICODE-TRIE-LICENSE.txt') -Destination (Join-Path $data 'Text.Unicode.Trie.LICENSE')

    $licenses = Join-Path $data 'licenses'
    New-Item -ItemType Directory -Force -Path $licenses | Out-Null
    $copiedPackages = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $assetFiles = $hostAssets + @((Join-Path $graphBuild 'obj/Memoria.FF8.Bootstrap/project.assets.json'), (Join-Path $graphBuild 'obj/Memoria.FF8.Music/project.assets.json'), (Join-Path $graphBuild 'obj/Memoria.Launcher/project.assets.json'), (Join-Path $graphBuild 'obj/Memoria.FieldEditor/project.assets.json'))
    foreach ($assetsPath in $assetFiles) {
        $assets = Get-Content -LiteralPath $assetsPath -Raw | ConvertFrom-Json -AsHashtable
        foreach ($entry in $assets.libraries.GetEnumerator()) {
            if ($entry.Value.type -ne 'package' -or !$copiedPackages.Add($entry.Key)) {
                continue
            }
            foreach ($folder in $assets.packageFolders.Keys) {
                $packagePath = Join-Path $folder $entry.Value.path
                if (!(Test-Path -LiteralPath $packagePath -PathType Container)) {
                    continue
                }
                $destination = Join-Path $licenses ($entry.Key.Replace('/', '-'))
                New-Item -ItemType Directory -Force -Path $destination | Out-Null
                foreach ($file in Get-ChildItem -LiteralPath $packagePath -File) {
                    if ($file.Name -match '^(LICENSE|COPYING|NOTICE)' -or $file.Extension -eq '.nuspec') {
                        Copy-Item -LiteralPath $file.FullName -Destination $destination
                    }
                }
                break
            }
        }
    }
    if ($RuntimeIdentifier -ne 'win-x64' -and ![OperatingSystem]::IsWindows()) {
        [IO.File]::SetUnixFileMode((Join-Path $payload $launcherName), [IO.UnixFileMode]493)
        foreach ($relative in $hostExecutables) {
            [IO.File]::SetUnixFileMode((Join-Path $data $relative), [IO.UnixFileMode]493)
        }
    }
    if ($RuntimeIdentifier -like 'osx-*') {
        $plist = Join-Path $staging 'Memoria.FF8.app/Contents/Info.plist'
        Copy-Item -LiteralPath (Join-Path $root 'tools/packaging/Info.plist') -Destination $plist
        Copy-Item -LiteralPath (Join-Path $root 'Artwork/Application/application.icns') -Destination (Join-Path $payload 'application.icns')
        if ($RuntimeIdentifier -eq 'osx-arm64') {
            # Apple Silicon bundles contain only arm64 executables.
            [IO.File]::WriteAllText($plist, [IO.File]::ReadAllText($plist).Replace('<key>LSArchitecturePriority</key><array><string>x86_64</string></array>', '<key>LSArchitecturePriority</key><array><string>arm64</string></array>'))
        }
    }
    if ($RuntimeIdentifier -eq 'linux-x64') {
        $desktop = Join-Path $data 'Desktop'
        New-Item -ItemType Directory -Force -Path $desktop | Out-Null
        Copy-Item -LiteralPath (Join-Path $root 'Artwork/Application/application.png') -Destination (Join-Path $desktop 'application.png')
        Copy-Item -LiteralPath (Join-Path $root 'tools/packaging/install-desktop.sh') -Destination $desktop
        Copy-Item -LiteralPath (Join-Path $root 'recomplauncher.json') -Destination $staging
    }
    $manifestRoot = if ($RuntimeIdentifier -like 'osx-*') { Join-Path $staging 'Memoria.FF8.app' } else { $payload }
    $transientFiles = @()
    if ($RuntimeIdentifier -notlike 'osx-*') {
        $transientFiles = @(Get-ChildItem -LiteralPath (Join-Path $data 'audio-host') -File -Recurse | Sort-Object FullName | ForEach-Object {
            [IO.Path]::GetRelativePath($manifestRoot, $_.FullName).Replace('\', '/')
        })
    }
    & (Join-Path $root 'tools/New-DistributionManifest.ps1') -PackageRoot $manifestRoot -RuntimeIdentifier $RuntimeIdentifier -TransientFiles $transientFiles
    if ($RuntimeIdentifier -like 'osx-*') {
        Invoke-DistributionPhase 'macOS signing' {
            Invoke-DotNet (@('run', '--project', 'tools/Memoria.FF8.Distribution.Check', '-c', $Configuration, '--no-build') + $graphArguments + @('--', '--sign-mac-bundle', $manifestRoot))
        }
    }

    Invoke-DistributionPhase 'Archive creation' {
        if ($RuntimeIdentifier -eq 'win-x64') {
            Compress-Archive -LiteralPath (Join-Path $staging $launcherName), (Join-Path $staging 'Data'), (Join-Path $staging 'Mods') -DestinationPath $stagedArchive
        }
        else {
            Invoke-DotNet (@('run', '--project', 'tools/Memoria.FF8.Distribution.Check', '-c', $Configuration, '--no-build') + $graphArguments + @('--', '--create-tar', $staging, $stagedArchive))
        }
    }
    # Validate the clean distribution before moving any local mod files into it.
    if ($RuntimeIdentifier -eq 'win-x64') {
        Invoke-DistributionPhase 'Frozen Windows updater validation' {
            Invoke-DotNet (@('run', '--project', 'tools/Memoria.FF8.Updater.Compatibility', '-c', $Configuration, '--no-build') + $graphArguments + @('--', $stagedArchive))
        }
    }
    Invoke-DistributionPhase 'Archive and current updater validation' {
        & (Join-Path $root 'tools/Test-Distribution.ps1') -ArchivePath $stagedArchive -RuntimeIdentifier $RuntimeIdentifier -Configuration $Configuration -BuildArguments $graphArguments
    }
    if ($stagedRecompLauncherArchive) {
        Invoke-DistributionPhase 'RecompLauncher archive creation and validation' {
            & (Join-Path $root 'tools/packaging/New-RecompLauncherDistribution.ps1') -RuntimeIdentifier $RuntimeIdentifier -PackageRoot $staging -NativeArchive $stagedArchive -ArchivePath $stagedRecompLauncherArchive
        }
    }
    if ($TestPortable) {
        Invoke-DistributionPhase 'Portable tests' {
            Invoke-PortableTests
        }
    }
    Install-Distribution -StagedPackage $staging -StagedArchive $stagedArchive -StagedRecompLauncherArchive $stagedRecompLauncherArchive -Package $package -Archive $archive -RecompLauncherArchive $recompLauncherArchive
    Write-Host "Distribution: $package"
    Write-Host "Archive: $archive"
    if ($recompLauncherArchive) {
        Write-Host "RecompLauncher archive: $recompLauncherArchive"
    }
}
finally {
    Pop-Location
    [IO.File]::Delete($stagedArchive)
    if ($stagedRecompLauncherArchive) {
        [IO.File]::Delete($stagedRecompLauncherArchive)
    }
    Remove-NativePackageWork
    Write-Host "Distribution timing ($Configuration, $RuntimeIdentifier):"
    foreach ($phase in $distributionTimings.GetEnumerator()) {
        $duration = if ($null -ne $phase.Value) { '{0:F2}s' -f $phase.Value } else { 'not run' }
        Write-Host ('  {0}: {1}' -f $phase.Key, $duration)
    }
    Write-Host '  Managed build includes graph restore and the PSF codec target when executed.'
    if ($RuntimeIdentifier -eq 'win-x64') {
        Write-Host '  Managed publish includes the Direct3D 12 host build and its PSF codec target when executed.'
    }
    if ($RuntimeIdentifier -like 'osx-*') {
        Write-Host '  macOS signing includes native launcher creation.'
    }
    Write-Host ('  Total distribution wall time: {0:F2}s (includes staging and other untimed work)' -f $distributionTimer.Elapsed.TotalSeconds)
}
