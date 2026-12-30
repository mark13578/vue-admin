<#
.SYNOPSIS
  把整套測試改指向 MySQL / SQL Server / PostgreSQL 各跑一次，驗證建表、升級與查詢在真實資料庫上可用。

.DESCRIPTION
  每個資料庫先跑「冒煙測試」（連線、權限、提供者、基本讀寫），通過才跑完整測試，
  最後列出各資料庫的結果。測試會在你指定的伺服器上建立名為 markke_t_xxxxxxxx 的資料庫並在測完刪除，
  所以帳號需要「建立／刪除資料庫」的權限。請使用空的測試伺服器，不要指向正式環境。

  連線字串寫成範本，資料庫名稱的位置寫 {db}。可用參數或環境變數提供：
    MARKKE_TEST_MYSQL       Server=localhost;Port=3306;User=root;Password=xxx;Database={db}
    MARKKE_TEST_SQLSERVER   Server=localhost,1433;User Id=sa;Password=xxx;TrustServerCertificate=True;Database={db}
    MARKKE_TEST_POSTGRESQL  Host=localhost;Port=5432;Username=postgres;Password=xxx;Database={db}

.PARAMETER Provider
  mysql、sqlserver、postgresql 或 all（預設，只跑有設定連線字串的）。

.PARAMETER Connection
  只驗證單一資料庫時，直接給連線字串範本（要搭配 -Provider）。

.PARAMETER SmokeOnly
  只跑冒煙測試（約數秒），確認連線與權限，不跑完整測試。

.PARAMETER AllowRemote
  預設只允許連到本機（localhost / 127.0.0.1 / ::1），避免誤打到正式環境。連遠端測試伺服器時加上這個參數。

.EXAMPLE
  $env:MARKKE_TEST_POSTGRESQL = "Host=localhost;Port=5432;Username=postgres;Password=secret;Database={db}"
  powershell -ExecutionPolicy Bypass -File ./scripts/verify-databases.ps1 -Provider postgresql

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File ./scripts/verify-databases.ps1 -Provider mysql -Connection "Server=localhost;User=root;Password=secret;Database={db}" -SmokeOnly
#>
[CmdletBinding()]
param(
    [ValidateSet('all', 'mysql', 'sqlserver', 'postgresql')]
    [string]$Provider = 'all',
    [string]$Connection,
    [switch]$SmokeOnly,
    [switch]$AllowRemote
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$solution = Join-Path $root 'MarkKe.slnx'

$envNames = @{ mysql = 'MARKKE_TEST_MYSQL'; sqlserver = 'MARKKE_TEST_SQLSERVER'; postgresql = 'MARKKE_TEST_POSTGRESQL' }

function Get-HostName([string]$conn) {
    if ($conn -match '(?i)(?:^|;)\s*(?:server|host|data source|address|addr|network address)\s*=\s*([^;]+)') {
        $h = $Matches[1].Trim()
        $h = $h -replace '^(tcp:)', ''
        return (($h -split ',')[0] -split '\\')[0].Trim('[', ']', ' ')    # SQL Server 的 host,port 與 host\執行個體
    }
    return $null
}

$defaultPorts = @{ mysql = 3306; sqlserver = 1433; postgresql = 5432 }

function Get-Port([string]$provider, [string]$conn) {
    if ($provider -eq 'sqlserver') {
        # Server=host,1433；具名執行個體（host\\name）靠 SQL Browser 動態決定埠，無法預檢
        if ($conn -match '(?i)(?:^|;)\s*(?:server|data source|address|addr|network address)\s*=\s*(?:tcp:)?[^;,]*\\') { return $null }
        if ($conn -match '(?i)(?:^|;)\s*(?:server|data source|address|addr|network address)\s*=\s*(?:tcp:)?[^;,]+,\s*(\d+)') { return [int]$Matches[1] }
    } elseif ($conn -match '(?i)(?:^|;)\s*port\s*=\s*(\d+)') { return [int]$Matches[1] }
    return $defaultPorts[$provider]
}

# 快速預檢：先確認伺服器的埠連得上（逾時 4 秒），連不上就立刻報錯，不必等測試逐一逾時（約 50 秒）
function Test-Reachable([string]$hostName, [int]$port, [int]$timeoutMs = 4000) {
    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $ar = $client.BeginConnect($hostName, $port, $null, $null)
        if (-not $ar.AsyncWaitHandle.WaitOne($timeoutMs)) { return "逾時（$($timeoutMs / 1000) 秒內沒有回應）" }
        try { $client.EndConnect($ar) } catch { return $_.Exception.InnerException.Message }
        return $null
    } catch { return $_.Exception.Message }
    finally { $client.Close() }
}

# 決定要驗證哪些資料庫
$targets = @()
if ($Provider -eq 'all') {
    foreach ($p in $envNames.Keys) {
        $c = [Environment]::GetEnvironmentVariable($envNames[$p])
        if ($c) { $targets += [pscustomobject]@{ Provider = $p; Connection = $c } }
    }
    if (-not $targets) {
        Write-Host "沒有設定任何資料庫。請設定環境變數（$($envNames.Values -join ', ')）或使用 -Provider 與 -Connection。" -ForegroundColor Yellow
        Write-Host "說明見 docs/verify-databases.md"
        exit 2
    }
} else {
    $c = if ($Connection) { $Connection } else { [Environment]::GetEnvironmentVariable($envNames[$Provider]) }
    if (-not $c) { Write-Host "$Provider 缺少連線字串：請用 -Connection 或設定環境變數 $($envNames[$Provider])。" -ForegroundColor Red; exit 2 }
    $targets += [pscustomobject]@{ Provider = $Provider; Connection = $c }
}

foreach ($t in $targets) {
    if ($t.Connection -notmatch '\{db\}') { Write-Host "$($t.Provider) 的連線字串必須在資料庫名稱的位置寫 {db}。" -ForegroundColor Red; exit 2 }
    $h = Get-HostName $t.Connection
    if (-not $AllowRemote -and $h -and $h -notin @('localhost', '127.0.0.1', '::1', '.', '(local)')) {
        Write-Host "$($t.Provider)：主機 '$h' 不是本機。為避免誤用正式環境，預設只允許本機；確定是測試伺服器請加 -AllowRemote。" -ForegroundColor Red
        exit 2
    }
}

# 預檢：每個資料庫的伺服器與埠連得上嗎
$unreachable = $false
foreach ($t in $targets) {
    $h = Get-HostName $t.Connection
    $port = Get-Port $t.Provider $t.Connection
    if (-not $h -or -not $port) { Write-Host "$($t.Provider)：無法從連線字串判斷主機或埠（可能是具名執行個體），略過連線預檢。" -ForegroundColor DarkYellow; continue }
    $err = Test-Reachable $h $port
    if ($err) {
        Write-Host "$($t.Provider)：連不上 ${h}:${port} — $err" -ForegroundColor Red
        Write-Host "  請確認資料庫已啟動、埠號正確、防火牆沒有擋住。" -ForegroundColor Red
        $unreachable = $true
    } else { Write-Host "$($t.Provider)：${h}:${port} 連線正常" -ForegroundColor Green }
}
if ($unreachable) { Write-Host "有資料庫連不上，已停止（尚未建置或執行任何測試）。" -ForegroundColor Red; exit 1 }

Write-Host "建置測試專案…"
dotnet build $solution --nologo -v quiet | Out-Null
if ($LASTEXITCODE -ne 0) { Write-Host "建置失敗" -ForegroundColor Red; exit 1 }

function Invoke-Tests([string]$filter) {
    # Windows PowerShell 5.1：對原生程式用 2>&1 時，stderr 的每一行在 Stop 模式下會變成終止錯誤，所以這裡改回 Continue
    $ErrorActionPreference = 'Continue'
    $args = @('test', $solution, '--no-build', '--nologo')
    if ($filter) { $args += @('--filter', $filter) }
    $out = & dotnet @args 2>&1 | Out-String
    $summary = ($out -split "`r?`n" | Where-Object { $_ -match '已通過!|失敗!|Passed!|Failed!' } | Select-Object -Last 1)
    $failed = ($out -split "`r?`n" | Where-Object { $_ -match '^\s*(失敗|Failed)\s+\S' })
    return [pscustomobject]@{ Ok = ($LASTEXITCODE -eq 0); Summary = $summary; Failed = $failed; Output = $out }
}

$results = @()
foreach ($t in $targets) {
    Write-Host ""
    Write-Host "=== $($t.Provider) ===" -ForegroundColor Cyan
    $env:MARKKE_TEST_PROVIDER = $t.Provider
    $env:MARKKE_TEST_CONNECTION = $t.Connection

    Write-Host "冒煙測試（連線、權限、基本讀寫）…"
    $smoke = Invoke-Tests 'FullyQualifiedName~DatabaseSmokeTests'
    if (-not $smoke.Ok) {
        Write-Host "冒煙測試失敗，略過完整測試：" -ForegroundColor Red
        ($smoke.Output -split "`r?`n" | Where-Object { $_ -match 'Exception|Expected|Actual|失敗 ' } | Select-Object -First 8) | ForEach-Object { Write-Host "  $_" }
        $results += [pscustomobject]@{ Provider = $t.Provider; Result = '冒煙失敗'; Detail = 'FAILED' }
        continue
    }
    Write-Host "  通過" -ForegroundColor Green

    if ($SmokeOnly) { $results += [pscustomobject]@{ Provider = $t.Provider; Result = '冒煙通過'; Detail = '未跑完整測試' }; continue }

    Write-Host "完整測試（約數分鐘）…"
    $full = Invoke-Tests $null
    if ($full.Ok) { Write-Host "  $($full.Summary)" -ForegroundColor Green }
    else {
        Write-Host "  $($full.Summary)" -ForegroundColor Red
        $full.Failed | ForEach-Object { Write-Host "    $_" -ForegroundColor Red }
    }
    $results += [pscustomobject]@{ Provider = $t.Provider; Result = $(if ($full.Ok) { '全部通過' } else { '有失敗' }); Detail = $full.Summary }
}

Remove-Item Env:MARKKE_TEST_PROVIDER, Env:MARKKE_TEST_CONNECTION -ErrorAction SilentlyContinue

Write-Host ""
Write-Host "=== 結果 ===" -ForegroundColor Cyan
$results | Format-Table -AutoSize -Wrap
Write-Host "測試資料庫（markke_t_ 開頭）測完會自動刪除；若測試被中斷，請到伺服器手動刪除殘留的。"
if ($results | Where-Object { $_.Result -notin @('全部通過', '冒煙通過') }) { exit 1 }
