# Windows x64 / .NET Framework. No network requests or hardware control during build.
[CmdletBinding()]
param([switch]$Test, [string]$OpenRgbZip)
$ErrorActionPreference = 'Stop'
if (-not [Environment]::Is64BitOperatingSystem -or $env:OS -ne 'Windows_NT') {
    throw 'WattView requires 64-bit Windows.'
}
function Assert-WattViewHash([string] $File, [string] $Expected) {
    if ((Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash -ne $Expected) {
        throw "Unexpected SHA-256: $File"
    }
}
if ($OpenRgbZip) {
    $zip = (Resolve-Path -LiteralPath $OpenRgbZip).Path
    Assert-WattViewHash $zip '63291726C6FC84EB479EF2EE752E97E1187F6CE9C49FD27EEE40DED588A8172A'
}
$profiles = @{
    'board-only.json' = '65769FFE4C1FC542C73806B52CB12CA7AC57E5696F33D087E3111D5645DA0FD4'
    'gpu-only.json' = '3486E02A359170425F5FDD9191B8F9AB6025148DB605788D7122E442A35BCCAB'
}
foreach ($name in $profiles.Keys) {
    Assert-WattViewHash (Join-Path $PSScriptRoot "OpenRGB\$name") $profiles[$name]
}
$out = Join-Path $PSScriptRoot 'out'
$variant = if ($OpenRgbZip) { 'WattView-RGB' } else { 'WattView' }
$dest = Join-Path $out $variant
$stage = Join-Path $out ('build-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $stage -Force | Out-Null
Push-Location -LiteralPath $stage
try {
    & "$PSScriptRoot\BedroomNight\Build.ps1" | Out-Null
    if ($Test) { & "$PSScriptRoot\BedroomNight\Test.ps1" }
    & "$PSScriptRoot\WattView\Build.ps1" -Stage -Test:$Test
    $night = @(Get-ChildItem -LiteralPath $stage -Filter '*.exe' -File)
    if ($night.Count -ne 1) { throw 'Expected one night mode executable' }
    New-Item -ItemType Directory -Path $dest -Force | Out-Null
    $components = Join-Path $dest ([string][char]0x7EC4 + [char]0x4EF6)
    if ($OpenRgbZip) {
        $unpack = Join-Path $stage 'unpacked'
        Expand-Archive -LiteralPath $zip -DestinationPath $unpack
        $portable = Join-Path $unpack 'OpenRGB Windows 64-bit'
        Assert-WattViewHash "$portable\OpenRGB.exe" 'E26AE71162795A8ABCFB90C05C1572A00BA06CA63B886ACA57392A0138963B1E'
        $rgb = Join-Path $components 'OpenRGB'
        New-Item -ItemType Directory -Path $rgb -Force | Out-Null
        Get-ChildItem -LiteralPath $portable -Force | Copy-Item -Destination $rgb -Recurse -Force
        foreach ($file in $profiles.Keys) {
            Copy-Item -LiteralPath "$PSScriptRoot\OpenRGB\$file" -Destination $components -Force
        }
    } elseif (Test-Path -LiteralPath "$components\OpenRGB\OpenRGB.exe") {
        throw 'Unexpected OpenRGB files in the standard output directory. Build in a clean checkout.'
    }
    Copy-Item -LiteralPath $night[0].FullName -Destination $dest -Force
    Copy-Item -LiteralPath "$PSScriptRoot\WattView\out\WattView.exe" -Destination $dest -Force
    Write-Output "Built: $dest"
} finally {
    Pop-Location
}
