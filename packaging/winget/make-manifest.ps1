# Writes the three winget manifest files for a published PadTuner release.
# The checksum is taken from the local release exe, which must be the same file as on GitHub.
#
#   powershell -File packaging\winget\make-manifest.ps1 -Version 2.0.0
#
# Result: packaging\winget\manifests\a\Alimoe58\PadTuner\<version>\ - the same folder layout as in
# github.com/microsoft/winget-pkgs. Check it with:  winget validate --manifest <that folder>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Exe = (Join-Path $PSScriptRoot "..\..\publish\PadTuner.exe"),
    [string]$ReleaseDate = (Get-Date -Format "yyyy-MM-dd")
)
$ErrorActionPreference = "Stop"

$id = "Alimoe58.PadTuner"
$schema = "1.28.0"
$sha = (Get-FileHash $Exe -Algorithm SHA256).Hash
$url = "https://github.com/Alimoe58/PadTuner/releases/download/v$Version/PadTuner.exe"
$dir = Join-Path $PSScriptRoot "manifests\a\Alimoe58\PadTuner\$Version"
New-Item -ItemType Directory -Force $dir | Out-Null

$versionYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.$schema.schema.json
PackageIdentifier: $id
PackageVersion: $Version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: $schema
"@

$installerYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.$schema.schema.json
PackageIdentifier: $id
PackageVersion: $Version
InstallerType: portable
Commands:
- padtuner
MinimumOSVersion: 10.0.17763.0
ReleaseDate: $ReleaseDate
Installers:
- Architecture: x64
  InstallerUrl: $url
  InstallerSha256: $sha
ManifestType: installer
ManifestVersion: $schema
"@

$localeYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.$schema.schema.json
PackageIdentifier: $id
PackageVersion: $Version
PackageLocale: en-US
Publisher: Alimoe58
PublisherUrl: https://github.com/Alimoe58
PublisherSupportUrl: https://github.com/Alimoe58/PadTuner/issues
PackageName: PadTuner
PackageUrl: https://github.com/Alimoe58/PadTuner
License: MIT
LicenseUrl: https://github.com/Alimoe58/PadTuner/blob/main/LICENSE
ShortDescription: Free, open-source tool for game controllers on Windows, formerly PadPilot.
Description: |-
  Button mapping and controller-to-keyboard, deadzones, Xbox 360 / DualShock 4 emulation (with the
  ViGEmBus driver), touchpad and gyro as mouse, profiles that switch automatically per game, several
  controllers at once, and a UDP interface for mods. Adaptive triggers and lightbar effects on the
  DualSense; other controllers are supported experimentally. English and German.
Moniker: padtuner
Tags:
- dualsense
- controller
- gamepad
- ps5
- xbox
- adaptive-triggers
- vigem
ReleaseNotesUrl: https://github.com/Alimoe58/PadTuner/releases/tag/v$Version
ManifestType: defaultLocale
ManifestVersion: $schema
"@

$utf8 = New-Object Text.UTF8Encoding $false
[IO.File]::WriteAllText((Join-Path $dir "$id.yaml"), $versionYaml + "`n", $utf8)
[IO.File]::WriteAllText((Join-Path $dir "$id.installer.yaml"), $installerYaml + "`n", $utf8)
[IO.File]::WriteAllText((Join-Path $dir "$id.locale.en-US.yaml"), $localeYaml + "`n", $utf8)
"Written to $dir (SHA256 $sha)"
