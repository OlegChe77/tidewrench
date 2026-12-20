# Release build:  powershell -File tools\build.ps1        -> dist\Tidewrench-<version>.zip (GitHub Release v<version>, Latest)
# Windows 7 build: powershell -File tools\build.ps1 -Win7  -> dist\Tidewrench-win7-<version>.zip
#   A separate GitHub Release with tag win7-<version>, created with --latest=false so releases/latest stays on the main release.
#   On Windows 7 SP1 / 8.1 the updater looks only at win7-* releases, on Windows 10/11 only at releases/latest.
# NOTE: keep this file ASCII-only (Windows PowerShell 5.1 reads BOM-less UTF-8 as ANSI).
param([switch]$Win7)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
$ver = (Get-Content VERSION -Raw).Trim()
dotnet build Tidewrench.csproj -c Release -nologo -v q
if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
$out = Join-Path $root 'bin\Release\net48'
$stage = Join-Path $root 'dist\stage'
if (Test-Path $stage) { [System.IO.Directory]::Delete($stage, $true) }
New-Item -ItemType Directory -Force $stage | Out-Null
Copy-Item "$out\Tidewrench.exe" $stage
if (Test-Path "$out\Tidewrench.exe.config") { Copy-Item "$out\Tidewrench.exe.config" $stage }
Copy-Item "$out\lib" "$stage\lib" -Recurse
Copy-Item VERSION $stage
if ($Win7) {
    # the same files plus a note about .NET Framework 4.8 and the differences on Windows 7
    Copy-Item (Join-Path $root 'tools\README-Windows7.txt') $stage
    $zip = Join-Path $root "dist\Tidewrench-win7-$ver.zip"
} else {
    $zip = Join-Path $root "dist\Tidewrench-$ver.zip"
}
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$stage\*" -DestinationPath $zip
$kb = [math]::Round((Get-Item $zip).Length / 1KB)
Write-Host "Done: $zip ($kb KB)"
