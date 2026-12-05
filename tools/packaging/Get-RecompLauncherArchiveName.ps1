[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('win-x64', 'linux-x64', 'osx-x64', 'osx-arm64')][string]$RuntimeIdentifier
)

switch ($RuntimeIdentifier) {
    'win-x64' { 'Memoria-FF8-RecompLauncher-windows-x64.zip' }
    'osx-x64' { 'Memoria-FF8-RecompLauncher-macos-x64.zip' }
    'osx-arm64' { 'Memoria-FF8-RecompLauncher-macos-arm64.zip' }
}
