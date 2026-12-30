<#
  解除安裝：停止並移除服務／IIS 網站／防火牆規則。資料（資料庫、上傳檔）預設保留，加 -DeleteData 才刪除。
#>
param(
    [Parameter(Mandatory)][string]$AppDir,
    [Parameter(Mandatory)][string]$DataDir,
    [switch]$DeleteData
)
$ErrorActionPreference = 'Continue'
$svcName = 'MarkKeAdmin'; $siteName = 'MarkKe'
New-Item -ItemType Directory -Force -Path (Join-Path $DataDir 'logs') | Out-Null
try { Start-Transcript -Path (Join-Path $DataDir 'logs\setup.log') -Append | Out-Null } catch {}
Write-Host "== Remove-MarkKe $(Get-Date -Format s) deleteData=$DeleteData"

$s = Get-Service -Name $svcName -ErrorAction SilentlyContinue
if ($s) {
    if ($s.Status -ne 'Stopped') { Stop-Service $svcName -Force -ErrorAction SilentlyContinue; try { $s.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30)) } catch {} }
    & sc.exe delete $svcName | Out-Null; Write-Host "已移除服務"
}
$appcmd = Join-Path $env:windir 'System32\inetsrv\appcmd.exe'
if (Test-Path $appcmd) {
    if (& $appcmd list site "/name:$siteName" 2>$null) { & $appcmd delete site "/site.name:$siteName" | Out-Null; Write-Host "已移除 IIS 網站" }
    if (& $appcmd list apppool "/name:$siteName" 2>$null) { & $appcmd delete apppool "/apppool.name:$siteName" | Out-Null }
}
Get-NetFirewallRule -DisplayName 'MarkKe Server' -ErrorAction SilentlyContinue | Remove-NetFirewallRule
Get-Process -Name 'MarkKe.Admin' -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($AppDir, [StringComparison]::OrdinalIgnoreCase) } | Stop-Process -Force -ErrorAction SilentlyContinue

# 設定檔不是安裝程式放的檔案，不會被自動移除
Remove-Item (Join-Path $AppDir 'appsettings.Local.json') -Force -ErrorAction SilentlyContinue
Remove-Item (Join-Path $AppDir 'appsettings.Local.json.bad') -Force -ErrorAction SilentlyContinue
if ($DeleteData) { Remove-Item $DataDir -Recurse -Force -ErrorAction SilentlyContinue; Write-Host "已刪除資料資料夾 $DataDir" }
else { Write-Host "資料已保留：$DataDir"; try { Stop-Transcript | Out-Null } catch {} }
exit 0
