[CmdletBinding()]
param([string]$Configuration = 'Release')
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$product = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$temporary = Join-Path ([IO.Path]::GetTempPath()) ('memoria-packaging-tests-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temporary | Out-Null
$checker = Join-Path $product 'tools/Memoria.FF8.Distribution.Check'
function Invoke-Checker([string[]]$Arguments, [switch]$ExpectFailure, [string]$ErrorPattern = '') {
    Write-Host ('Distribution checker: {0}' -f ($Arguments -join ' '))
    $output = @(& dotnet $checkerAssembly @Arguments 2>&1)
    if (($LASTEXITCODE -ne 0) -ne [bool]$ExpectFailure) {
        throw "Unexpected distribution checker result for $($Arguments[0]): $($output -join [Environment]::NewLine)"
    }
    if ($ErrorPattern -and ($output -join [Environment]::NewLine) -notmatch $ErrorPattern) {
        throw "The expected package error was not reported: $($output -join [Environment]::NewLine)"
    }
    # The expected native failure was handled; keep a successful script exit code.
    $global:LASTEXITCODE = 0
}
try {
    & (Join-Path $PSScriptRoot 'DistributionCleanup.Tests.ps1') -TemporaryDirectory $temporary
    [xml]$iconInfo = Get-Content -LiteralPath (Join-Path $product 'tools/packaging/Info.plist') -Raw
    if ($iconInfo.SelectSingleNode('/plist/dict/key[text()="CFBundleIconFile"]/following-sibling::string[1]').InnerText -cne 'application.icns') {
        throw 'The macOS bundle must declare its packaged application icon.'
    }
    if ([OperatingSystem]::IsLinux() -and (Get-Command gio -ErrorAction SilentlyContinue)) {
        & sh (Join-Path $PSScriptRoot 'Desktop.Tests.sh')
        if ($LASTEXITCODE -ne 0) {
            throw 'Linux desktop registration checks failed.'
        }
    }
    & dotnet build $checker -c $Configuration --nologo
    if ($LASTEXITCODE -ne 0) {
        throw 'Could not build the distribution checker.'
    }
    $checkerAssembly = & dotnet msbuild $checker "-p:Configuration=$Configuration" -getProperty:TargetPath -nologo
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $checkerAssembly -PathType Leaf)) {
        throw 'Could not locate the built distribution checker.'
    }
    # A tag attached after a main build must describe the same immutable payload.
    $previousEnvironment = @{}
    foreach ($name in @('GITHUB_ACTIONS', 'GITHUB_SHA', 'GITHUB_REF_TYPE', 'GITHUB_REF_NAME')) {
        $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
    }
    try {
        $env:GITHUB_ACTIONS = 'true'
        $env:GITHUB_SHA = 'a' * 40
        foreach ($rid in @('win-x64', 'linux-x64', 'osx-x64', 'osx-arm64')) {
            $identityRoot = Join-Path $temporary "identity-$rid"
            $prefix = if ($rid -like 'osx-*') { 'Contents/Resources/' } else { '' }
            New-Item -ItemType Directory -Force -Path (Join-Path $identityRoot ($prefix + 'Data')) | Out-Null
            if ($rid -like 'osx-*') {
                Copy-Item -LiteralPath (Join-Path $product 'tools/packaging/Info.plist') -Destination (Join-Path $identityRoot 'Contents/Info.plist')
            }
            $baseline = $null
            foreach ($reference in @('main', 'v1.2.3', 'v1.2.4')) {
                $env:GITHUB_REF_TYPE = if ($reference -eq 'main') { 'branch' } else { 'tag' }
                $env:GITHUB_REF_NAME = $reference
                & (Join-Path $product 'tools/New-DistributionManifest.ps1') -PackageRoot $identityRoot -RuntimeIdentifier $rid
                $manifestPath = Join-Path $identityRoot ($prefix + 'Data/distribution.json')
                $identity = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
                if ($identity.Version -cne 'source' -or $identity.BuildId -cne $env:GITHUB_SHA) {
                    throw 'CI payload identity must be independent of its release channel.'
                }
                $inventory = ConvertTo-Json -InputObject @($identity.Files) -Depth 5 -Compress
                if ($null -ne $baseline -and $baseline -cne $inventory) {
                    throw 'A release reference changed the package inventory before signing.'
                }
                $baseline = $inventory
            }
        }
    }
    finally {
        foreach ($name in $previousEnvironment.Keys) {
            [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name])
        }
    }
    foreach ($rid in @('win-x64', 'linux-x64', 'osx-x64', 'osx-arm64')) {
        $archiveRoot = Join-Path $temporary "external-$rid"
        $component = 'Data/BundledMods/Memoria/Girl Next Door'
        if ($rid -like 'osx-*') { $component = "Memoria.FF8.app/Contents/Resources/$component" }
        $external = Join-Path $archiveRoot $component
        New-Item -ItemType Directory -Force -Path $external | Out-Null
        Set-Content -LiteralPath (Join-Path $external 'mod.ini') -Value 'enabled = 1' -Encoding utf8NoBOM
        if ($rid -eq 'win-x64') {
            $externalArchive = Join-Path $temporary "external-$rid.zip"
            Compress-Archive -LiteralPath (Join-Path $archiveRoot 'Data') -DestinationPath $externalArchive
        } else {
            $externalArchive = Join-Path $temporary "external-$rid.tar.gz"
            Invoke-Checker @('--create-tar', $archiveRoot, $externalArchive)
        }
        Invoke-Checker @('--validate-archive', $externalArchive, $rid, (Join-Path $temporary "rejected-external-$rid")) -ExpectFailure -ErrorPattern 'contains an external component'
    }
    foreach ($hostPath in @('vulkan', 'dx12/runtimes/win-x64/native')) {
        foreach ($symbol in @('libSkiaSharp.pdb', 'libHarfBuzzSharp.pdb')) {
            $symbolArchive = Join-Path $temporary 'native-symbol.zip'
            $zip = [IO.Compression.ZipFile]::Open($symbolArchive, [IO.Compression.ZipArchiveMode]::Create)
            try {
                $zip.CreateEntry("Data/Game/$hostPath/$symbol") | Out-Null
            }
            finally {
                $zip.Dispose()
            }
            $rejected = Join-Path $temporary ("rejected-symbol-" + $hostPath.Replace('/', '-') + "-$symbol")
            Invoke-Checker @('--validate-archive', $symbolArchive, 'win-x64', $rejected) -ExpectFailure -ErrorPattern 'Windows game host contains native package symbols'
            [IO.File]::Delete($symbolArchive)
        }
    }
    $retiredArchive = Join-Path $temporary 'retired-host.zip'
    $zip = [IO.Compression.ZipFile]::Open($retiredArchive, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $zip.CreateEntry('Data/Game/dx11/') | Out-Null
    }
    finally {
        $zip.Dispose()
    }
    Invoke-Checker @('--validate-archive', $retiredArchive, 'win-x64', (Join-Path $temporary 'rejected-retired-host')) -ExpectFailure -ErrorPattern 'unexpected game host entry: dx11'
    $windowsPackage = Join-Path $temporary 'windows'
    $windowsData = Join-Path $windowsPackage 'Data'
    New-Item -ItemType Directory -Force -Path $windowsData | Out-Null
    Set-Content -LiteralPath (Join-Path $windowsData 'Memoria.FF8.exe') -Value 'Windows game fixture.'
    $windowsArchive = Join-Path $temporary 'Memoria-FF8-win-x64.zip'
    Compress-Archive -LiteralPath $windowsData -DestinationPath $windowsArchive
    $profile = Join-Path $product 'recomplauncher.json'
    Copy-Item -LiteralPath $profile -Destination $windowsPackage
    New-Item -ItemType Directory -Force -Path (Join-Path $windowsPackage 'Mods/Tonberry') | Out-Null
    $modernWindows = Join-Path $temporary 'Memoria-FF8-windows-x64.zip'
    Invoke-Checker @('--create-zip', $windowsPackage, $modernWindows, 'win-x64')
    $legacyZip = [IO.Compression.ZipFile]::OpenRead($windowsArchive)
    $modernZip = [IO.Compression.ZipFile]::OpenRead($modernWindows)
    try {
        if ($legacyZip.GetEntry('recomplauncher.json') -or !$modernZip.GetEntry('recomplauncher.json') -or
            !$modernZip.GetEntry('Data/Memoria.FF8.exe') -or !$modernZip.GetEntry('Mods/Tonberry/')) {
            throw 'The Windows archives have incorrect profile, game program or mod scaffolding paths.'
        }
    }
    finally {
        $modernZip.Dispose()
        $legacyZip.Dispose()
    }

    $package = Join-Path $temporary 'package'
    foreach ($relative in @('Memoria.Launcher', 'Data/Memoria.FF8', 'Data/audio-host/Memoria.FF8.Music', 'Data/FieldEditor/Memoria.FF8', 'Data/Game/vulkan/Memoria.FF8', 'Data/Game/vulkan/Memoria.PsfDecoder')) {
        $path = Join-Path $package $relative
        New-Item -ItemType Directory -Force -Path ([IO.Path]::GetDirectoryName($path)) | Out-Null
        $elf = [byte[]]::new(32)
        $elf[0] = 127; $elf[1] = 69; $elf[2] = 76; $elf[3] = 70; $elf[4] = 2; $elf[5] = 1; $elf[18] = 62
        [IO.File]::WriteAllBytes($path, $elf)
    }
    $desktop = Join-Path $package 'Data/Desktop'
    New-Item -ItemType Directory -Force -Path $desktop | Out-Null
    Copy-Item -LiteralPath (Join-Path $product 'tools/packaging/install-desktop.sh') -Destination $desktop
    Copy-Item -LiteralPath (Join-Path $product 'Artwork/Application/application.png') -Destination $desktop
    $archive = Join-Path $temporary 'Memoria-FF8-linux-x64.tar.gz'
    & (Join-Path $product 'tools/New-DistributionManifest.ps1') -PackageRoot $package -RuntimeIdentifier linux-x64
    Invoke-Checker @('--create-tar', $package, $archive)
    Invoke-Checker @('--validate-archive', $archive, 'linux-x64', (Join-Path $temporary 'without-compiler-notice')) -ExpectFailure -ErrorPattern 'missing the field compiler.+EvilForest\.LICENSE notice'
    Copy-Item -LiteralPath (Join-Path $product 'vendor/EvilForest/LICENSE') -Destination (Join-Path $package 'Data/EvilForest.LICENSE')
    & (Join-Path $product 'tools/New-DistributionManifest.ps1') -PackageRoot $package -RuntimeIdentifier linux-x64
    $manifest = Get-Content -LiteralPath (Join-Path $package 'Data/distribution.json') -Raw | ConvertFrom-Json
    if ($manifest.SchemaVersion -ne 2 -or $manifest.RuntimeIdentifier -cne 'linux-x64' -or $manifest.Files.Count -ne 10 -or @($manifest.Files | Where-Object UnixMode -eq 493).Count -ne 6 -or @($manifest.Files | Where-Object { $_.Path.StartsWith('Data/Desktop/') -and $_.UnixMode -eq 420 }).Count -ne 2) {
        throw 'Linux descriptor identity, inventory or executable modes are incorrect.'
    }
    $editor = @($manifest.Files | Where-Object Path -ceq 'Data/FieldEditor/Memoria.FF8')
    if ($editor.Count -ne 1 -or $editor[0].UnixMode -ne 493) {
        throw 'The packaged Linux field editor must be executable.'
    }
    Invoke-Checker @('--create-tar', $package, $archive)
    Invoke-Checker @('--validate-archive', $archive, 'linux-x64', (Join-Path $temporary 'bridge-extracted'), 'Bridge')
    Copy-Item -LiteralPath $profile -Destination $package
    & (Join-Path $product 'tools/New-DistributionManifest.ps1') -PackageRoot $package -RuntimeIdentifier linux-x64
    $modernLinux = Join-Path $temporary 'Memoria-FF8-linux-x64.zip'
    Invoke-Checker @('--create-zip', $package, $modernLinux, 'linux-x64')
    Invoke-Checker @('--validate-archive', $modernLinux, 'linux-x64', (Join-Path $temporary 'modern-extracted'), 'Modern')
    $zip = [IO.Compression.ZipFile]::OpenRead($modernLinux)
    try {
        if ((($zip.GetEntry('Data/Memoria.FF8').ExternalAttributes -shr 16) -band 0x1ff) -ne 493 -or
            (($zip.GetEntry('recomplauncher.json').ExternalAttributes -shr 16) -band 0x1ff) -ne 420) {
            throw 'The modern Linux ZIP is missing its executable or profile permission bits.'
        }
    }
    finally {
        $zip.Dispose()
    }
    if ([OperatingSystem]::IsWindows()) {
        $entries = @(& tar -tvf $modernLinux)
        if ($LASTEXITCODE -ne 0 -or !($entries -cmatch '^-rwxr-xr-x\s.*\sData/Memoria\.FF8$')) {
            throw 'The Windows cross-packaged ZIP does not advertise Unix executable permissions.'
        }
    }
    Remove-Item -LiteralPath (Join-Path $package 'recomplauncher.json')
    & (Join-Path $product 'tools/New-DistributionManifest.ps1') -PackageRoot $package -RuntimeIdentifier linux-x64
    Invoke-Checker @('--set-version', $archive, 'v1.2.3', $manifest.BuildId)
    Invoke-Checker @('--validate-archive', $archive, 'linux-x64', (Join-Path $temporary 'versioned'))
    $versioned = Get-Content -LiteralPath (Join-Path $temporary 'versioned/Data/distribution.json') -Raw | ConvertFrom-Json
    if ($versioned.Version -cne 'v1.2.3' -or $versioned.BuildId -cne $manifest.BuildId) {
        throw 'Version mutation changed source identity or failed to set the version.'
    }
    $extraBackendRoot = Join-Path $temporary 'extra-linux-host'
    $extraBackend = Join-Path $extraBackendRoot 'Data/Game/dx12'
    New-Item -ItemType Directory -Force -Path $extraBackend | Out-Null
    [IO.File]::WriteAllText((Join-Path $extraBackend 'unexpected.txt'), 'Windows-only backend')
    $extraBackendArchive = Join-Path $temporary 'extra-linux-host.tar.gz'
    Invoke-Checker @('--create-tar', $extraBackendRoot, $extraBackendArchive)
    Invoke-Checker @('--validate-archive', $extraBackendArchive, 'linux-x64', (Join-Path $temporary 'rejected-extra-linux-host')) -ExpectFailure -ErrorPattern 'unexpected game host entry: dx12'
    # A fresh inventory does not make a foreign native architecture acceptable.
    $foreign = [IO.File]::ReadAllBytes((Join-Path $package 'Data/audio-host/Memoria.FF8.Music'))
    $foreign[18] = 183
    [IO.File]::WriteAllBytes((Join-Path $package 'Data/audio-host/Memoria.FF8.Music'), $foreign)
    & (Join-Path $product 'tools/New-DistributionManifest.ps1') -PackageRoot $package -RuntimeIdentifier linux-x64
    Invoke-Checker @('--create-tar', $package, $archive)
    Invoke-Checker @('--validate-archive', $archive, 'linux-x64', (Join-Path $temporary 'foreign')) -ExpectFailure -ErrorPattern 'required linux-x64 ABI'
    # Explicit pre-signing version tools must update bundle metadata and inventory
    # while retaining payload bytes/modes. CI publishes source archives unchanged.
    foreach ($macRid in @('osx-x64', 'osx-arm64')) {
        $macParent = Join-Path $temporary ('mac-' + $macRid)
        $macRoot = Join-Path $macParent 'Memoria.FF8.app'
        New-Item -ItemType Directory -Force -Path (Join-Path $macRoot 'Contents/Resources/Data') | Out-Null
        Copy-Item -LiteralPath (Join-Path $product 'tools/packaging/Info.plist') -Destination (Join-Path $macRoot 'Contents/Info.plist')
        Copy-Item -LiteralPath (Join-Path $product 'Artwork/Application/application.icns') -Destination (Join-Path $macRoot 'Contents/Resources/application.icns')
        Set-Content -LiteralPath (Join-Path $macRoot 'Contents/Resources/Data/engine.dll') -Value 'synthetic tested payload' -Encoding utf8NoBOM
        $previousEnvironment = @{}
        foreach ($name in @('GITHUB_ACTIONS', 'GITHUB_SHA', 'GITHUB_REF_TYPE', 'GITHUB_REF_NAME')) {
            $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
        }
        try {
            $env:GITHUB_ACTIONS = 'true'
            $env:GITHUB_SHA = 'a' * 40
            $env:GITHUB_REF_TYPE = 'branch'
            $env:GITHUB_REF_NAME = 'main'
            & (Join-Path $product 'tools/New-DistributionManifest.ps1') -PackageRoot $macRoot -RuntimeIdentifier $macRid
        }
        finally {
            foreach ($name in $previousEnvironment.Keys) {
                [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name])
            }
        }
        $before = Get-Content -LiteralPath (Join-Path $macRoot 'Contents/Resources/Data/distribution.json') -Raw | ConvertFrom-Json
        [xml]$sourceInfo = Get-Content -LiteralPath (Join-Path $macRoot 'Contents/Info.plist') -Raw
        if ($before.Version -cne 'source' -or $sourceInfo.SelectSingleNode('/plist/dict/key[text()="CFBundleShortVersionString"]/following-sibling::string[1]').InnerText -cne '0.0.0') {
            throw 'Source bundle version generation is inconsistent.'
        }
        # plutil and LaunchServices reject a DOCTYPE with an empty internal subset.
        if ((Get-Content -LiteralPath (Join-Path $macRoot 'Contents/Info.plist') -Raw) -notmatch '<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1\.0//EN" "http://www\.apple\.com/DTDs/PropertyList-1\.0\.dtd">') {
            throw 'The stamped Info.plist must keep the standard property-list DOCTYPE.'
        }
        $macArchive = Join-Path $temporary ('mac-' + $macRid + '.tar.gz')
        Invoke-Checker @('--validate-mac-bundle-version', (Join-Path $macRoot 'Contents/Info.plist'), 'v1.2.3') -ExpectFailure
        Invoke-Checker @('--create-tar', $macParent, $macArchive)
        foreach ($tag in @('v1.2.3', 'v1.2.3.4')) {
            Invoke-Checker @('--set-version', $macArchive, $tag, $before.BuildId)
            $extracted = Join-Path $temporary ($macRid + '-' + $tag)
            New-Item -ItemType Directory -Path $extracted | Out-Null
            & tar -xf $macArchive -C $extracted
            if ($LASTEXITCODE -ne 0) {
                throw 'Could not inspect the synthetic versioned Mac archive.'
            }
            $bundle = Join-Path $extracted 'Memoria.FF8.app'
            Invoke-Checker @('--validate-mac-bundle-version', (Join-Path $bundle 'Contents/Info.plist'), $tag)
            $after = Get-Content -LiteralPath (Join-Path $bundle 'Contents/Resources/Data/distribution.json') -Raw | ConvertFrom-Json
            [xml]$info = Get-Content -LiteralPath (Join-Path $bundle 'Contents/Info.plist') -Raw
            foreach ($key in @('CFBundleShortVersionString', 'CFBundleVersion')) {
                if ($info.SelectSingleNode("/plist/dict/key[text()='$key']/following-sibling::string[1]").InnerText -cne '1.2.3') {
                    throw "Incorrect tagged bundle metadata: $key."
                }
            }
            if ($info.SelectSingleNode('/plist/dict/key[text()="MemoriaReleaseVersion"]/following-sibling::string[1]').InnerText -cne $tag -or $after.Version -cne $tag -or $after.BuildId -cne $before.BuildId -or $after.RuntimeIdentifier -cne $macRid) {
                throw 'The tagged Mac bundle and distribution identity disagree.'
            }
            foreach ($file in $after.Files) {
                $actual = Get-Item -LiteralPath (Join-Path $bundle $file.Path)
                if ($file.Size -ne $actual.Length -or $file.Sha256 -cne (Get-FileHash -LiteralPath $actual.FullName -Algorithm SHA256).Hash.ToLowerInvariant()) {
                    throw 'The tagged Mac inventory hash or size is stale.'
                }
                $original = @($before.Files | Where-Object Path -ceq $file.Path)
                if ($original.Count -ne 1 -or $file.UnixMode -ne $original[0].UnixMode -or ($file.Path -cne 'Contents/Info.plist' -and $file.Sha256 -cne $original[0].Sha256)) {
                    throw 'Tag stamping changed a non-metadata Mac payload entry or mode.'
                }
            }
        }
        # Exercise the signed-version guard portably. Native tests separately
        # create and validate an actual schema 3 signature on macOS.
        $signedDescriptor = Get-Content -LiteralPath (Join-Path $bundle 'Contents/Resources/Data/distribution.json') -Raw | ConvertFrom-Json
        $signedDescriptor.SchemaVersion = 3
        $signedDescriptor | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $bundle 'Contents/Resources/Data/distribution.json') -Encoding utf8NoBOM
        $guardArchive = Join-Path $temporary ($macRid + '-version-guard.tar.gz')
        Invoke-Checker @('--create-tar', $extracted, $guardArchive)
        $guardHash = (Get-FileHash -LiteralPath $guardArchive -Algorithm SHA256).Hash
        Invoke-Checker @('--set-version', $guardArchive, 'v1.2.3.4', $before.BuildId)
        Invoke-Checker @('--set-version', $guardArchive, 'v1.2.4', $before.BuildId) -ExpectFailure
        if ((Get-FileHash -LiteralPath $guardArchive -Algorithm SHA256).Hash -cne $guardHash) {
            throw 'A signed-version check or refused mutation changed archive bytes.'
        }
    }
    Write-Output 'Bridge and modern packaging, ZIP and tar modes, source-preserving tag metadata and foreign-native rejection passed.'
}
finally {
    if ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($temporary)) -ne [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar)) {
        throw 'Test cleanup escaped its dedicated temporary root.'
    }
    Remove-Item -LiteralPath $temporary -Recurse -Force
}
