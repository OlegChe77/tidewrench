# Release build: powershell -File tools\build.ps1
# Output: dist\Tidewrench-<version>.zip and dist\Tidewrench-win7-<version>.zip (upload both to GitHub Releases under tag v<version>)
# NOTE: keep this file ASCII-only (Windows PowerShell 5.1 reads BOM-less UTF-8 as ANSI).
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
$zip = Join-Path $root "dist\Tidewrench-$ver.zip"
if (Test-Path $zip) { Remove-Item $zip }
Compress-Archive -Path "$stage\*" -DestinationPath $zip
$kb = [math]::Round((Get-Item $zip).Length / 1KB)
Write-Host "Done: $zip ($kb KB)"
# Windows 7 SP1 / 8.1 build: the same files plus a note about .NET Framework 4.8.
# The updater picks the "Tidewrench-win7-" asset before Windows 10 and the plain one on Windows 10/11.
# The name must sort AFTER Tidewrench-<version>.zip: GitHub lists assets by name and 1.0-1.1 take the first zip.
Copy-Item (Join-Path $root 'tools\README-Windows7.txt') $stage
$zip7 = Join-Path $root "dist\Tidewrench-win7-$ver.zip"
if (Test-Path $zip7) { Remove-Item $zip7 }
Compress-Archive -Path "$stage\*" -DestinationPath $zip7
Remove-Item (Join-Path $stage 'README-Windows7.txt')
$kb7 = [math]::Round((Get-Item $zip7).Length / 1KB)
Write-Host "Done: $zip7 ($kb7 KB)"
