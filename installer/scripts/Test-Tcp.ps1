<#
  檢查資料庫伺服器的埠連得上（安裝畫面按「下一步」時呼叫）。結束碼 0 = 連得上；1 = 連不上（原因寫在 -ResultFile）。
  只確認網路可達，不驗證帳密（帳密在伺服器第一次啟動時才會真正使用，錯誤會在安裝最後的健康檢查看到）。
#>
param(
    [Parameter(Mandatory)][string]$HostName,
    [Parameter(Mandatory)][int]$Port,
    [Parameter(Mandatory)][string]$ResultFile
)
Set-Content -Path $ResultFile -Value '' -Encoding Default
$c = New-Object Net.Sockets.TcpClient
try {
    $ar = $c.BeginConnect($HostName, $Port, $null, $null)
    if ($ar.AsyncWaitHandle.WaitOne(4000) -and $c.Connected) { $c.EndConnect($ar); exit 0 }
    Set-Content -Path $ResultFile -Value '4 秒內沒有回應（伺服器未啟動、位址或連接埠錯誤，或被防火牆擋住）' -Encoding Default
    exit 1
} catch {
    Set-Content -Path $ResultFile -Value $_.Exception.InnerException.Message -Encoding Default
    exit 1
} finally { $c.Close() }
