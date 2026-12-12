#Requires -Version 7.2
[CmdletBinding()]
param(
    [string]$ArtifactsDirectory = '',
    [switch]$SkipBuild
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if (![OperatingSystem]::IsWindows()) {
    throw 'The gameplay regression gate currently uses the Windows distribution build.'
}

$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$artifacts = if ($ArtifactsDirectory) { [IO.Path]::GetFullPath($ArtifactsDirectory) } else { Join-Path $root 'artifacts' }
$graph = Join-Path $artifacts 'build/win-x64/dx12'
$native = Join-Path $artifacts 'native-dx12'
foreach ($file in @('mgruntime.dll', 'native-runtime.json')) {
    if (!(Test-Path -LiteralPath (Join-Path $native $file) -PathType Leaf)) {
        throw 'Build the Windows distribution with -BuildDirect3D12FromSource before running gameplay regressions.'
    }
}
$projects = @('Memoria.FF8.App.Tests', 'Memoria.FF8.Assets.Tests', 'Memoria.FF8.Runtime.Tests', 'Memoria.FF8.Battle.Tests')
$arguments = @('--artifacts-path', $graph, '-p:MemoriaBuildRuntimeIdentifier=win-x64', '-p:SelfContained=true', '-p:MemoriaTargetRuntime=win-x64', '-p:MemoriaGraphicsBackend=Direct3D12', '-p:TargetFramework=net10.0', '-p:DebugType=None', '-p:DebugSymbols=false', '-p:PublishTrimmed=false', '-p:ShouldUnsetParentConfigurationAndPlatform=false', '-p:MemoriaPrecompile=true', '-p:MemoriaNativeDirect3D12Prepared=true', ('-p:MemoriaNativeDirect3D12Directory=' + (Join-Path $artifacts 'native-dx12')))
if ($env:MEMORIA_NUGET_CONFIG) {
    $arguments += '-p:RestoreConfigFile=' + [IO.Path]::GetFullPath($env:MEMORIA_NUGET_CONFIG)
}
if ($env:MEMORIA_FF8_PSF_DECODER_DIRECTORY) {
    $arguments += @(('-p:MemoriaPsfDecoderDirectory=' + [IO.Path]::GetFullPath($env:MEMORIA_FF8_PSF_DECODER_DIRECTORY)), '-p:MemoriaPsfDecoderPrepared=true')
}

Push-Location $root
try {
    if (!$SkipBuild) {
        foreach ($project in $projects) {
            & dotnet build "tests/$project/$project.csproj" -c Release -m:1 @arguments
            if ($LASTEXITCODE -ne 0) {
                throw "Gameplay regression build failed: $project."
            }
        }
    }
    $previousVideoDriver = $env:SDL_VIDEODRIVER
    $previousAudioDriver = $env:SDL_AUDIODRIVER
    try {
        $env:SDL_VIDEODRIVER = 'dummy'
        $env:SDL_AUDIODRIVER = 'dummy'
        foreach ($project in $projects) {
            $executable = Join-Path $graph "bin/$project/release_win-x64/$project.exe"
            & $executable --filter-trait 'Category=GameplayRegression' --minimum-expected-tests 1 --fail-skips on
            if ($LASTEXITCODE -ne 0) {
                throw "Gameplay regression selection failed: $project."
            }
        }
    }
    finally {
        $env:SDL_VIDEODRIVER = $previousVideoDriver
        $env:SDL_AUDIODRIVER = $previousAudioDriver
    }
}
finally {
    Pop-Location
}
