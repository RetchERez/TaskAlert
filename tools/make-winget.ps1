# Writes the three files the Windows Package Manager (winget) needs, for a TaskAlert.exe that is on the release page.
#   powershell -ExecutionPolicy Bypass -File tools\make-winget.ps1 -Exe <the exe from the release page>
# They go to dist\winget; "winget validate dist\winget" checks them. Nothing is sent anywhere.
param([Parameter(Mandatory = $true)][string]$Exe)
$ErrorActionPreference = 'Stop'
$v = (Get-Item $Exe).VersionInfo.ProductVersion
$hash = (Get-FileHash $Exe -Algorithm SHA256).Hash
$out = Join-Path (Split-Path $PSScriptRoot) 'dist\winget'
New-Item -ItemType Directory -Force $out | Out-Null
$schema = '1.10.0'; $id = 'RetchERez.TaskAlert'; $repo = 'https://github.com/RetchERez/TaskAlert'
function Save([string]$name, [string]$kind, [string]$body) {
    $text = "# yaml-language-server: `$schema=https://aka.ms/winget-manifest.$kind.$schema.schema.json`n`nPackageIdentifier: $id`nPackageVersion: $v`n$body`nManifestType: $kind`nManifestVersion: $schema`n"
    [IO.File]::WriteAllText((Join-Path $out $name), $text.Replace("`r`n", "`n"), (New-Object Text.UTF8Encoding $false))
}
Save "$id.yaml" 'version' 'DefaultLocale: en-US'
Save "$id.installer.yaml" 'installer' @"
MinimumOSVersion: 10.0.18362.0
InstallerType: exe
Scope: user
InstallModes:
- interactive
- silent
InstallerSwitches:
  Silent: /install /quiet
  SilentWithProgress: /install /quiet
UpgradeBehavior: install
ProductCode: TaskAlert
Installers:
- Architecture: neutral
  InstallerUrl: $repo/releases/download/v$v/TaskAlert.exe
  InstallerSha256: $hash
"@
Save "$id.locale.en-US.yaml" 'defaultLocale' @"
PackageLocale: en-US
Publisher: Retch
PublisherUrl: https://github.com/RetchERez
PublisherSupportUrl: $repo/issues
PrivacyUrl: $repo/blob/main/PRIVACY.md
PackageName: TaskAlert
PackageUrl: $repo
License: Proprietary (free to use)
LicenseUrl: $repo/blob/main/LEGAL.md
Copyright: Copyright (c) 2026 Retch, all rights reserved
ShortDescription: A pixel pet by the clock for each Claude Code session and ChatGPT task or chat, showing which are working, done or waiting for you. Unofficial.
Moniker: taskalert
Tags:
- chatgpt
- claude
- claude-code
- codex
- tray
ReleaseNotesUrl: $repo/releases/tag/v$v
"@
"Wrote $out for version $v"
