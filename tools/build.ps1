# Release build: powershell -File tools\build.ps1
# Output: dist\Tidewrench-<version>.zip (upload to GitHub Releases under tag v<version>)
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
