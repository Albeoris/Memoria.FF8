param(
    [Parameter(Mandatory = $true)]
    [string]$CheckerAssembly,
    [string]$Dx12Host = (Join-Path $PSScriptRoot '../artifacts/package/win-x64/Data/Game/dx12'),
    [string]$VulkanHost = (Join-Path $PSScriptRoot '../artifacts/package/win-x64/Data/Game/vulkan'),
    [string]$ShaderManifest = (Join-Path $PSScriptRoot 'shader-manifest.json')
)

$ErrorActionPreference = 'Stop'
$CheckerAssembly = [IO.Path]::GetFullPath($CheckerAssembly)
$Dx12Host = [IO.Path]::GetFullPath($Dx12Host)
$VulkanHost = [IO.Path]::GetFullPath($VulkanHost)
$ShaderManifest = [IO.Path]::GetFullPath($ShaderManifest)
$fixture = Join-Path ([IO.Path]::GetTempPath()) ('memoria-graphics-payload-' + [Guid]::NewGuid().ToString('N'))
$fixtureManifest = Join-Path $fixture 'shader-manifest.json'

function Assert-Payload([string]$Directory, [string]$Backend, [string]$Manifest, [string]$Scenario, [string]$ErrorPattern = "")
{
    $output = & dotnet $CheckerAssembly --graphics-payload $Directory $Backend $Manifest 2>&1
    if (($LASTEXITCODE -eq 0) -ne ($ErrorPattern -eq "") -or ($ErrorPattern -ne "" -and ($output -join [Environment]::NewLine) -notmatch $ErrorPattern))
    {
        throw "Unexpected result for $Scenario`: $output"
    }
    $global:LASTEXITCODE = 0
    Write-Host "PASS: $Scenario"
}

function Reset-Fixture
{
    [IO.Directory]::CreateDirectory($fixture) | Out-Null
    foreach ($name in @('Memoria.FF8.dll', 'Memoria.FF8.TitleScene.dll', 'MonoGame.Framework.dll', 'Memoria.FF8.deps.json', 'mgruntime.dll'))
    {
        Copy-Item -LiteralPath (Join-Path $VulkanHost $name) -Destination (Join-Path $fixture $name) -Force
    }
    Copy-Item -LiteralPath $ShaderManifest -Destination $fixtureManifest -Force
}

function Write-Manifest($Manifest)
{
    $Manifest | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $fixtureManifest
}

try
{
    Assert-Payload $Dx12Host 'Direct3D12' $ShaderManifest 'Packaged Direct3D 12 host passes'
    Assert-Payload $VulkanHost 'Vulkan' $ShaderManifest 'Packaged Vulkan host passes'
    Reset-Fixture
    Assert-Payload $fixture 'Vulkan' $fixtureManifest 'Copied manifest validates without source checkout or framework load'

    Copy-Item -LiteralPath (Join-Path $Dx12Host 'Memoria.FF8.TitleScene.dll') -Destination (Join-Path $fixture 'MonoGame.Framework.dll') -Force
    Assert-Payload $fixture 'Vulkan' $fixtureManifest 'Unrelated assembly cannot satisfy Vulkan framework metadata' 'does not match the Vulkan dependency family'
    Reset-Fixture

    Copy-Item -LiteralPath (Join-Path $Dx12Host 'Memoria.FF8.dll') -Destination (Join-Path $fixture 'Memoria.FF8.dll') -Force
    Assert-Payload $fixture 'Vulkan' $fixtureManifest 'Direct3D 12 scene/frame shaders rejected by Vulkan host' 'Embedded shader profile or artifact hash does not match Vulkan'
    Reset-Fixture

    Copy-Item -LiteralPath (Join-Path $Dx12Host 'Memoria.FF8.TitleScene.dll') -Destination (Join-Path $fixture 'Memoria.FF8.TitleScene.dll') -Force
    Assert-Payload $fixture 'Vulkan' $fixtureManifest 'Direct3D 12 title shader rejected by Vulkan host' 'Embedded shader profile or artifact hash does not match Vulkan'
    Reset-Fixture

    $depsPath = Join-Path $fixture 'Memoria.FF8.deps.json'
    (Get-Content -LiteralPath $depsPath -Raw).Replace('MonoGame.Runtime.Windows.Vulkan', 'MonoGame.Runtime.Windows.DX12') | Set-Content -LiteralPath $depsPath
    Assert-Payload $fixture 'Vulkan' $fixtureManifest 'Wrong backend runtime dependency rejected' 'Mixed, missing or unexpected MonoGame packages'
    Reset-Fixture

    Copy-Item -LiteralPath (Join-Path $VulkanHost 'Memoria.FF8.TitleScene.dll') -Destination (Join-Path $fixture 'mgruntime.dll') -Force
    Assert-Payload $fixture 'Vulkan' $fixtureManifest 'Managed image cannot masquerade as native runtime' 'required win-x64 ABI'
    Reset-Fixture

    $manifest = Get-Content -LiteralPath $fixtureManifest -Raw | ConvertFrom-Json
    $manifest.compiler.version = '3.8.5.2'
    Write-Manifest $manifest
    Assert-Payload $fixture 'Vulkan' $fixtureManifest 'Compiler version drift rejected' 'Shader manifest schema, compiler or complete variant inventory is invalid'
    Reset-Fixture

    $manifest = Get-Content -LiteralPath $fixtureManifest -Raw | ConvertFrom-Json
    $manifest.effects[1].sourceSha256 = '0' * 64
    Write-Manifest $manifest
    Assert-Payload $fixture 'Vulkan' $fixtureManifest 'Source hash mismatch across profile variants rejected' 'Shader manifest source/output correspondence is invalid'
    Reset-Fixture

    $manifest = Get-Content -LiteralPath $fixtureManifest -Raw | ConvertFrom-Json
    ($manifest.effects | Where-Object { $_.source -eq 'src/Memoria.FF8.App/Shaders/Triangles.fx' -and $_.profile -eq 'Vulkan' }).outputSha256 = '0' * 64
    Write-Manifest $manifest
    Assert-Payload $fixture 'Vulkan' $fixtureManifest 'Embedded artifact hash mismatch rejected' 'Embedded shader profile or artifact hash does not match Vulkan'
    Reset-Fixture

    foreach ($effect in @('MeteorScene', 'MistScene'))
    {
        $manifest = Get-Content -LiteralPath $ShaderManifest -Raw | ConvertFrom-Json
        ($manifest.effects | Where-Object { $_.source -eq "src/Memoria.FF8.TitleScene/Shaders/$effect.fx" -and $_.profile -eq 'Vulkan' }).outputSha256 = '0' * 64
        Write-Manifest $manifest
        Assert-Payload $fixture 'Vulkan' $fixtureManifest "Embedded $effect artifact hash mismatch rejected" 'Embedded shader profile or artifact hash does not match Vulkan'
    }
}
finally
{
    $temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    $resolvedFixture = [IO.Path]::GetFullPath($fixture)
    if ($resolvedFixture.StartsWith($temporaryRoot, [StringComparison]::OrdinalIgnoreCase) -and [IO.Path]::GetFileName($resolvedFixture).StartsWith('memoria-graphics-payload-', [StringComparison]::Ordinal))
    {
        Remove-Item -LiteralPath $resolvedFixture -Recurse -Force
    }
}
