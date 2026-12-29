[CmdletBinding()]
param([Parameter(Mandatory)][string]$TemporaryDirectory)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$product = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$fixture = Join-Path $TemporaryDirectory 'distribution-cleanup'
$output = Join-Path $fixture 'output'
$installed = Join-Path $output 'package/win-x64/Mods/local.txt'
$otherBuild = Join-Path $output 'staging-other/data.txt'
foreach ($file in @($installed, $otherBuild)) {
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file)) | Out-Null
    Set-Content -LiteralPath $file -Value 'preserve'
}

# Exercise the real scripts without building a host or touching the developer's package.
[IO.Directory]::CreateDirectory((Join-Path $fixture 'tools/packaging')) | Out-Null
[IO.Directory]::CreateDirectory((Join-Path $fixture 'Mods/Memoria/Example')) | Out-Null
foreach ($file in @('Build.ps1', 'tools/Test-Distribution.ps1', 'tools/packaging/Get-DistributionLayout.ps1')) {
    Copy-Item -LiteralPath (Join-Path $product $file) -Destination (Join-Path $fixture $file)
}
Set-Content -LiteralPath (Join-Path $fixture 'Directory.Build.props') -Value '<Project><ItemGroup><BundledMemoriaComponent Include="Example" /></ItemGroup></Project>'
Set-Content -LiteralPath (Join-Path $fixture 'tools/Update-Shaders.ps1') -Value ''
Set-Content -LiteralPath (Join-Path $fixture 'tools/Restore-NativeRuntimePackage.ps1') -Value ''

$calls = [Collections.Generic.List[string]]::new()
function dotnet {
    if ($args[0] -eq 'build') {
        return
    }
    if ($args[0] -eq 'publish') {
        $calls.Add('publish')
        $destination = $args[$args.IndexOf('-o') + 1]
        [IO.Directory]::CreateDirectory($destination) | Out-Null
        Set-Content -LiteralPath (Join-Path $destination 'partial.dll') -Value 'partial'
        throw 'Simulated publish failure'
    }
    if ($args -contains '--validate-archive') {
        $calls.Add('validate')
        $extraction = $args[$args.IndexOf('--validate-archive') + 3]
        if ([IO.Path]::GetDirectoryName($extraction) -cne (Join-Path $expectedArtifacts 'validated')) {
            throw "Unexpected validation directory: $extraction"
        }
        [IO.Directory]::CreateDirectory($extraction) | Out-Null
        Set-Content -LiteralPath (Join-Path $extraction 'payload') -Value 'extracted'
        if ($failValidation) {
            throw 'Simulated validation failure'
        }
        return
    }
    if ($args -contains '*DistributionArchiveTests') {
        $calls.Add('updater')
        if (Get-ChildItem -LiteralPath $fixture -Filter payload -File -Recurse) {
            throw 'The extracted package still exists during updater validation.'
        }
        return
    }
    throw "Unexpected dotnet invocation: $args"
}

$LASTEXITCODE = 0
try {
    & (Join-Path $fixture 'Build.ps1') -RuntimeIdentifier win-x64 -ArtifactsDirectory $output 6>$null
    throw 'Expected a publish failure.'
}
catch {
    if ($_.Exception.Message -ne 'Simulated publish failure') {
        throw
    }
}
if (@(Get-ChildItem -LiteralPath $output -Filter 'staging-*').Count -ne 1 -or (Get-Content -LiteralPath $otherBuild) -ne 'preserve' -or (Get-Content -LiteralPath $installed) -ne 'preserve') {
    throw 'Publish failure must clean only its own staging directory.'
}

foreach ($failValidation in @($true, $false)) {
    $options = @{}
    $expectedArtifacts = Join-Path $fixture 'artifacts'
    if (!$failValidation) {
        $options.ArtifactsDirectory = $output
        $expectedArtifacts = $output
    }
    try {
        & (Join-Path $fixture 'tools/Test-Distribution.ps1') -ArchivePath (Join-Path $output 'test.zip') -RuntimeIdentifier win-x64 @options
        if ($failValidation) {
            throw 'Expected a validation failure.'
        }
    }
    catch {
        if (!$failValidation -or $_.Exception.Message -ne 'Simulated validation failure') {
            throw
        }
    }
    if (Get-ChildItem -LiteralPath $fixture -Filter 'win-x64-*' -Directory -Recurse) {
        throw 'Archive validation left an extraction directory.'
    }
}
if (($calls -join ',') -ne 'publish,validate,validate,updater') {
    throw "Unexpected distribution steps: $calls"
}
