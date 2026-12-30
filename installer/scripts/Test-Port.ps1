<#
  檢查連接埠有沒有被別的程式佔用（安裝畫面按「下一步」時呼叫）。
  結束碼 0 = 可用；1 = 被佔用（說明寫在 -ResultFile）。
  自己先前安裝的 MarkKe.Admin 程序、以及自己的 IIS 網站所佔用的連接埠視為可用（升級時才不會自己擋自己）。
#>
param(
    [Parameter(Mandatory)][int]$Port,
    [string]$Mode = 'service',
    [string]$SiteName = 'MarkKe',
    [Parameter(Mandatory)][string]$ResultFile
)
$ErrorActionPreference = 'Continue'
Set-Content -Path $ResultFile -Value '' -Encoding UTF8

$listeners = @(Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue)
if (-not $listeners) { exit 0 }

# 自己的 IIS 網站綁定的連接埠（由系統核心 http.sys 佔用，程序編號是 4）
$ownIisPort = $false
$appcmd = Join-Path $env:windir 'System32\inetsrv\appcmd.exe'
if ((Test-Path $appcmd)) {
    $bindings = & $appcmd list site "/name:$SiteName" /text:bindings 2>$null
    if ($bindings -match ":${Port}:") { $ownIisPort = $true }
}

foreach ($l in $listeners) {
    $p = Get-Process -Id $l.OwningProcess -ErrorAction SilentlyContinue
    if ($p -and $p.ProcessName -eq 'MarkKe.Admin') { continue }
    if ($l.OwningProcess -eq 4 -and $ownIisPort) { continue }
    $who = if ($l.OwningProcess -eq 4) { 'IIS 或其他使用 http.sys 的服務（例如 IIS 的 Default Web Site）' }
           elseif ($p) { "$($p.ProcessName)（程序編號 $($l.OwningProcess)）" } else { "程序編號 $($l.OwningProcess)" }
    Set-Content -Path $ResultFile -Value $who -Encoding UTF8
    exit 1
}
exit 0
