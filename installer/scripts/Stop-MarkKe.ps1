<#
  升級或重新安裝前：停止服務／IIS 網站／手動啟動的程序，並備份資料庫。
  備份很重要：新版啟動時會自動升級資料庫結構。
#>
param(
    [Parameter(Mandatory)][string]$AppDir,
    [Parameter(Mandatory)][string]$DataDir,
    [string]$ServiceName = 'MarkKeAdmin',
    [string]$SiteName = 'MarkKe',
    [string]$Version = ''
)
$ErrorActionPreference = 'Continue'
New-Item -ItemType Directory -Force -Path (Join-Path $DataDir 'logs') | Out-Null
try { Start-Transcript -Path (Join-Path $DataDir 'logs\setup.log') -Append | Out-Null } catch {}
Write-Host "== Stop-MarkKe $(Get-Date -Format s)"

# Windows 服務
$svc = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($svc -and $svc.Status -ne 'Stopped') {
    Write-Host "停止服務 $ServiceName"
    Stop-Service -Name $ServiceName -Force -ErrorAction SilentlyContinue
    try { $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30)) } catch { Write-Host "服務 30 秒內沒有停止" }
}

# IIS 網站與應用程式集區（停止集區才會放掉 MarkKe.Admin.exe 的檔案鎖）
$appcmd = Join-Path $env:windir 'System32\inetsrv\appcmd.exe'
if (Test-Path $appcmd) {
    if (& $appcmd list site "/name:$SiteName" 2>$null) { Write-Host "停止 IIS 網站 $SiteName"; & $appcmd stop site "/site.name:$SiteName" | Out-Null }
    if (& $appcmd list apppool "/name:$SiteName" 2>$null) { & $appcmd stop apppool "/apppool.name:$SiteName" | Out-Null }
}

# 手動啟動的程序（只停止位於這個安裝資料夾的）
Get-Process -Name 'MarkKe.Admin' -ErrorAction SilentlyContinue | Where-Object {
    $_.Path -and $_.Path.StartsWith($AppDir, [System.StringComparison]::OrdinalIgnoreCase)
} | ForEach-Object { Write-Host "停止程序 $($_.Id)"; Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue }
Start-Sleep -Seconds 1

# 備份資料庫（保留最近 10 份）
$db = Join-Path $DataDir 'data\markke.db'
if (Test-Path $db) {
    $backupDir = Join-Path $DataDir 'backups'
    New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
    $name = 'markke-{0}{1}.db' -f (Get-Date -Format 'yyyyMMdd-HHmmss'), $(if ($Version) { "-before-$Version" } else { '' })
    Copy-Item $db (Join-Path $backupDir $name) -Force
    Write-Host "已備份資料庫：$backupDir\$name"
    Get-ChildItem $backupDir -Filter 'markke-*.db' | Sort-Object LastWriteTime -Descending | Select-Object -Skip 10 | Remove-Item -Force -ErrorAction SilentlyContinue
}
try { Stop-Transcript | Out-Null } catch {}
exit 0
