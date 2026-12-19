# Снимки экранов для проверки дизайна: powershell -File tools\shots.ps1 [-Pages overview,clean,...] [-Theme light|dark] [-Lang ru|en] [-Scan C:\Windows]
# Файлы: tools\shots\<страница>-<тема>-<язык>.png
param([string[]]$Pages = @('overview', 'clean', 'disk', 'large', 'startup'), [string]$Theme = 'light', [string]$Lang = 'ru', [string]$Scan = 'C:\Windows')
$Pages = @($Pages | ForEach-Object { $_ -split ',' })
$root = Split-Path $PSScriptRoot -Parent
Set-Location $root
New-Item -ItemType Directory -Force tools\shots | Out-Null
foreach ($page in $Pages) {
    $a = @('--shot', "tools\shots\$page-$Theme-$Lang.png", '--page', $page, '--wait', '7000', '--theme', $Theme, '--lang', $Lang)
    # «Обзор»: график копит историю — ждём минуту и показываем диапазон «1 мин», чтобы линия заполнила график
    if ($page -eq 'overview') { $a += @('--range', '1'); $a[$a.IndexOf('7000')] = '63000' }
    if ($page -eq 'disk' -or $page -eq 'large') { $a += @('--scan', "`"$Scan`""); $a[$a.IndexOf('7000')] = '30000' }
    if ($page -eq 'drivers') { $a[$a.IndexOf('7000')] = '45000' }
    if ($page -eq 'dup') { $a += @('--scan', "`"$Scan`""); $a[$a.IndexOf('7000')] = '20000' }
    $p = Start-Process -FilePath "bin\Release\net48\Tidewrench.exe" -ArgumentList $a -PassThru -WorkingDirectory $root
    if (-not $p.WaitForExit(90000)) { $p.Kill(); "killed $page" }
}
Get-ChildItem tools\shots | Select-Object Name, Length
if (Test-Path "$env:APPDATA\Tidewrench\crash.log") { "--- crash.log ---"; Get-Content "$env:APPDATA\Tidewrench\crash.log" -TotalCount 30 }
