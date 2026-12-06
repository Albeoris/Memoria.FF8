[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('win-x64', 'linux-x64', 'osx-x64', 'osx-arm64')][string]$RuntimeIdentifier,
    [Parameter(Mandatory)][ValidateSet('Bridge', 'Modern')][string]$DistributionFormat
)

$updater = switch -Wildcard ($RuntimeIdentifier) {
    'win-x64' { 'Memoria.Launcher.exe' }
    'linux-x64' { 'Memoria.Launcher' }
    'osx-*' { 'Memoria.FF8.app/Contents/MacOS/Memoria.Launcher' }
}
$label = switch ($RuntimeIdentifier) {
    'win-x64' { 'Windows_x64_' }
    'linux-x64' { 'Linux_x64_' }
    'osx-x64' { 'macOS_Intel_x64_' }
    'osx-arm64' { 'macOS_Apple_Silicon_arm64_' }
}
$platform = $RuntimeIdentifier
$extension = '.zip'
if ($DistributionFormat -eq 'Bridge') {
    if ($RuntimeIdentifier -ne 'win-x64') {
        $extension = '.tar.gz'
    }
}
else {
    $platform = $platform.Replace('win-', 'windows-').Replace('osx-', 'macos-')
}

@{ Archive = "Memoria-FF8-$platform$extension"; Extension = $extension; Updater = $updater; Label = $label }
