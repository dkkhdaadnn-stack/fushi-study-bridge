<#
.SYNOPSIS
  Install Fushi Study Bridge to a per-user directory and optionally start it.

.DESCRIPTION
  Copies the published single-file bridge executable and the unpacked browser
  extension into %LOCALAPPDATA%\Programs\FushiStudyBridge.
  It does not touch Fushi's install directory, settings or database.
  After running this script, load <InstallRoot>\extension in edge://extensions
  (Developer mode -> Load unpacked), then pair the extension with the tray app.

.PARAMETER NoStart
  Copy files but do not start FushiStudyBridge.exe.

.PARAMETER InstallRoot
  Override the destination for testing/portable use.
#>
[CmdletBinding()]
param(
    [string]$InstallRoot = (Join-Path $env:LOCALAPPDATA 'Programs\FushiStudyBridge'),
    [switch]$NoStart
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$srcExe = Join-Path $repo 'bridge\publish\FushiStudyBridge.exe'
$srcExt = Join-Path $repo 'extension'
$srcManifest = Join-Path $srcExt 'manifest.json'

if (-not (Test-Path -LiteralPath $srcExe -PathType Leaf)) {
    throw "Published bridge executable not found: $srcExe"
}
if (-not (Test-Path -LiteralPath $srcManifest -PathType Leaf)) {
    throw "Extension manifest not found: $srcManifest"
}

$running = Get-Process -Name 'FushiStudyBridge' -ErrorAction SilentlyContinue
if ($running) {
    throw 'FushiStudyBridge is running. Quit it from the tray menu first, then run this installer again.'
}

$resolvedRoot = [System.IO.Path]::GetFullPath($InstallRoot)
New-Item -ItemType Directory -Force -Path $resolvedRoot | Out-Null

$destExe = Join-Path $resolvedRoot 'FushiStudyBridge.exe'
Copy-Item -LiteralPath $srcExe -Destination $destExe -Force

$destExt = Join-Path $resolvedRoot 'extension'
if (Test-Path -LiteralPath $destExt) {
    Remove-Item -LiteralPath $destExt -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $destExt | Out-Null

# Only files the browser needs to load the extension. Tests/dist are left in the repo.
$extItems = @('manifest.json', 'service-worker.js', 'assets', 'src', 'content', 'popup', 'options')
foreach ($item in $extItems) {
    $from = Join-Path $srcExt $item
    if (-not (Test-Path -LiteralPath $from)) {
        throw "Extension source item missing: $from"
    }
    Copy-Item -LiteralPath $from -Destination (Join-Path $destExt $item) -Recurse -Force
}

# A local copy of the quickly needed docs; no effect on Edge loading.
Copy-Item -LiteralPath (Join-Path $repo 'README.md') -Destination (Join-Path $resolvedRoot 'README.md') -Force
Copy-Item -LiteralPath (Join-Path $repo 'extension\README.md') -Destination (Join-Path $destExt 'README.md') -Force

Write-Host ''
Write-Host 'Fushi Study Bridge files installed to:'
Write-Host "  $resolvedRoot"
Write-Host ''
Write-Host 'Next (one-time, manual in Edge):'
Write-Host '  1. Open edge://extensions and enable Developer mode.'
Write-Host '  2. Click "Load unpacked" and choose:'
Write-Host "       $destExt"
Write-Host '  3. Right-click the tray icon and click the copy-pairing-address menu item.'
Write-Host '  4. Paste it in the extension options -> Save and reconnect. Badge should show ON.'
Write-Host '  5. Keep a logged-in https://chat.deepseek.com tab open.'
Write-Host '  6. In Fushi, press Ctrl+Alt+G with a subtitle visible (Ctrl+Alt+Shift+G for current sentence only).'
Write-Host ''

if (-not $NoStart) {
    Start-Process -FilePath $destExe -WorkingDirectory $resolvedRoot
    Write-Host 'FushiStudyBridge.exe was started; look for its tray icon.'
}
