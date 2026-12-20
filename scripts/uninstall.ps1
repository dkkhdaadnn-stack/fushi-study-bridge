<#
.SYNOPSIS
  Stop and remove the Fushi Study Bridge program files (not Fushi itself).

.PARAMETER PurgeData
  Also delete %LOCALAPPDATA%\FushiStudyBridge (settings.json, token, logs).

.PARAMETER InstallRoot
  Override the install directory, for a portable/test install.

.NOTES
  The Edge extension is managed by Edge: remove it manually from edge://extensions.
  This script never touches the Fushi install directory or its data.
#>
[CmdletBinding()]
param(
    [string]$InstallRoot = (Join-Path $env:LOCALAPPDATA 'Programs\FushiStudyBridge'),
    [switch]$PurgeData
)

$ErrorActionPreference = 'Stop'
$resolvedRoot = [System.IO.Path]::GetFullPath($InstallRoot)

$running = Get-Process -Name 'FushiStudyBridge' -ErrorAction SilentlyContinue
if ($running) {
    $running | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 400
}

if (Test-Path -LiteralPath $resolvedRoot) {
    Remove-Item -LiteralPath $resolvedRoot -Recurse -Force
    Write-Host "Removed program files: $resolvedRoot"
} else {
    Write-Host "Program directory already absent: $resolvedRoot"
}

if ($PurgeData) {
    $dataDir = Join-Path $env:LOCALAPPDATA 'FushiStudyBridge'
    if (Test-Path -LiteralPath $dataDir) {
        Remove-Item -LiteralPath $dataDir -Recurse -Force
        Write-Host "Removed bridge data: $dataDir"
    } else {
        Write-Host "Bridge data directory already absent: $dataDir"
    }
}

Write-Host 'The Edge extension is still installed. Open edge://extensions and remove Fushi Study Bridge manually.'
Write-Host 'Fushi itself was not modified.'
