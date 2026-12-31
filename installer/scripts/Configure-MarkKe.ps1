<#
  安裝完成後的設定：資料夾、appsettings.Local.json、服務／IIS、防火牆、啟動與健康檢查。
  由安裝程式呼叫，參數放在 -ArgsFile（UTF-8，每行 KEY=VALUE），避免密碼出現在命令列。
  可獨立重跑（冪等）：重複執行只會更新到指定的狀態，不會重複建立。
  結束碼：0 成功；2 設定完成但服務／網站沒有在時限內回應健康檢查；1 其他失敗（訊息寫在 setup.log）。
#>
param([Parameter(Mandatory)][string]$ArgsFile)
$ErrorActionPreference = 'Stop'

$a = @{}
foreach ($line in [IO.File]::ReadAllText($ArgsFile, [Text.Encoding]::UTF8) -split "`r?`n") {
    if ($line -match '^([A-Za-z]+)=(.*)$') { $a[$Matches[1]] = $Matches[2] }
}
$appDir   = $a.AppDir.TrimEnd('\')
$dataDir  = $a.DataDir.TrimEnd('\')
$mode     = $a.Mode                       # standalone | service | iis
$port     = [int]$a.Port
$httpsPort = if ($a.HttpsPort) { [int]$a.HttpsPort } else { 0 }
$certPath = $a.CertPath
$certPass = $a.CertPassword
$firewall = $a.Firewall -eq '1'
$dbProvider = $a.DbProvider               # Sqlite | MySql | SqlServer | PostgreSql；空白 = 不動資料庫設定
$dbHost = $a.DbHost; $dbPort = $a.DbPort; $dbName = $a.DbName; $dbUser = $a.DbUser; $dbPass = $a.DbPassword
$hasTitle = $a.ContainsKey('Title'); $siteTitle = $a.Title            # 網站標題；空白 = 使用前端內建預設
$cacheProvider = $a.CacheProvider                                      # Memory | Redis；空白 = 不動快取設定
$redisHost = $a.RedisHost; $redisPort = $a.RedisPort; $redisPass = $a.RedisPassword
$tenancy = $a.TenancyMode                                              # single | shared | isolated；空白 = 不動租戶設定
$svcName  = 'MarkKeAdmin'
$siteName = 'MarkKe'
$ruleName = 'MarkKe Server'
$appcmd   = Join-Path $env:windir 'System32\inetsrv\appcmd.exe'

New-Item -ItemType Directory -Force -Path (Join-Path $dataDir 'logs') | Out-Null
Start-Transcript -Path (Join-Path $dataDir 'logs\setup.log') -Append | Out-Null
Write-Host "== Configure-MarkKe $(Get-Date -Format s)  mode=$mode port=$port https=$httpsPort app=$appDir data=$dataDir"

function Fail($msg) { Write-Host "錯誤：$msg"; try { Stop-Transcript | Out-Null } catch {}; exit 1 }

try {
    foreach ($d in 'data', 'uploads', 'backups') { New-Item -ItemType Directory -Force -Path (Join-Path $dataDir $d) | Out-Null }

    # ---- 1. appsettings.Local.json：只補缺的預設值，不覆寫使用者改過的內容 ----
    $cfgPath = Join-Path $appDir 'appsettings.Local.json'
    $cfg = $null
    if (Test-Path $cfgPath) { try { $cfg = [IO.File]::ReadAllText($cfgPath, [Text.Encoding]::UTF8) | ConvertFrom-Json } catch { Write-Host "既有設定檔無法解析，改用新檔（舊檔另存 .bad）"; Copy-Item $cfgPath "$cfgPath.bad" -Force } }
    if (-not $cfg) { $cfg = [pscustomobject]@{} }

    function Get-Node($root, [string]$path, [bool]$create) {
        $node = $root
        foreach ($p in $path -split ':') {
            if ($null -eq $node.PSObject.Properties[$p]) {
                if (-not $create) { return $null }
                $node | Add-Member -NotePropertyName $p -NotePropertyValue ([pscustomobject]@{})
            }
            $node = $node.$p
        }
        $node
    }
    function Set-Default($root, [string]$path, $value) {   # 不存在才寫入
        $parent = Get-Node $root ($path.Substring(0, $path.LastIndexOf(':'))) $true
        $leaf = $path.Substring($path.LastIndexOf(':') + 1)
        if ($null -eq $parent.PSObject.Properties[$leaf]) { $parent | Add-Member -NotePropertyName $leaf -NotePropertyValue $value }
    }

    # 資料庫：安裝畫面有選才處理。非 SQLite 時每次依畫面重組連線字串（密碼留空代表沿用現有密碼）；
    # SQLite 且原本就是 SQLite 時保留現有連線字串（可能是使用者自訂的檔案位置）。
    if ($dbProvider) {
        $curProv = if ($cfg.PSObject.Properties['Database'] -and $cfg.Database.PSObject.Properties['Provider']) { $cfg.Database.Provider } else { $null }
        $curConn = if ($cfg.PSObject.Properties['ConnectionStrings'] -and $cfg.ConnectionStrings.PSObject.Properties['Default']) { $cfg.ConnectionStrings.Default } else { $null }
        if ($dbProvider -eq 'Sqlite') {
            if ($curProv -ne 'Sqlite' -or -not $curConn) { $conn = "Data Source=" + (Join-Path $dataDir 'data\markke.db') } else { $conn = $curConn }
        } else {
            if (-not $dbPass -and $curProv -eq $dbProvider -and $curConn -match '(?i)(?:Pwd|Password)=([^;]*)') { $dbPass = $Matches[1] }   # 升級不必重填密碼
            switch ($dbProvider) {
                'MySql'      { $conn = "Server=$dbHost;Port=$dbPort;Database=$dbName;Uid=$dbUser;Pwd=$dbPass;CharSet=utf8mb4;" }
                'SqlServer'  { $srv = if ($dbHost -match '\\') { $dbHost } else { "$dbHost,$dbPort" }
                               $conn = if ($dbUser) { "Server=$srv;Database=$dbName;User Id=$dbUser;Password=$dbPass;TrustServerCertificate=True;" } else { "Server=$srv;Database=$dbName;Integrated Security=True;TrustServerCertificate=True;" } }
                'PostgreSql' { $conn = "Host=$dbHost;Port=$dbPort;Database=$dbName;Username=$dbUser;Password=$dbPass;" }
                default      { Fail "未知的資料庫類型：$dbProvider" }
            }
        }
        foreach ($sec in 'Database', 'ConnectionStrings') { if (-not $cfg.PSObject.Properties[$sec]) { $cfg | Add-Member -NotePropertyName $sec -NotePropertyValue ([pscustomobject]@{}) } }
        $cfg.Database | Add-Member -NotePropertyName Provider -NotePropertyValue $dbProvider -Force
        $cfg.ConnectionStrings | Add-Member -NotePropertyName Default -NotePropertyValue $conn -Force
        Write-Host "資料庫：$dbProvider"
    }

    # 快取：安裝畫面有選才處理。Redis 只是連線設定，安裝程式不會安裝 Redis。密碼留空代表沿用現有密碼。
    if ($cacheProvider) {
        foreach ($sec in 'Cache') { if (-not $cfg.PSObject.Properties[$sec]) { $cfg | Add-Member -NotePropertyName $sec -NotePropertyValue ([pscustomobject]@{}) } }
        if ($cacheProvider -eq 'Redis') {
            $curRedis = if ($cfg.Cache.PSObject.Properties['RedisConnection']) { $cfg.Cache.RedisConnection } else { $null }
            if (-not $redisPass -and $curRedis -match '(?i)password=([^,]*)') { $redisPass = $Matches[1] }
            $rc = "${redisHost}:${redisPort},abortConnect=false"
            if ($redisPass) { $rc += ",password=$redisPass" }
            $cfg.Cache | Add-Member -NotePropertyName Provider -NotePropertyValue 'Redis' -Force
            $cfg.Cache | Add-Member -NotePropertyName RedisConnection -NotePropertyValue $rc -Force
        } else {
            $cfg.Cache | Add-Member -NotePropertyName Provider -NotePropertyValue 'Memory' -Force
        }
        Write-Host "快取：$cacheProvider"
    }

    # 租戶模式：單一 = 關閉多租戶；共用 = 多租戶共用一個資料庫；專屬 = 每個租戶一個資料庫（連線字串由範本依租戶代碼產生）
    if ($tenancy) {
        if (-not $cfg.PSObject.Properties['Tenant']) { $cfg | Add-Member -NotePropertyName Tenant -NotePropertyValue ([pscustomobject]@{}) }
        $cfg.Tenant | Add-Member -NotePropertyName Enabled -NotePropertyValue ($tenancy -ne 'single') -Force
        $cfg.Tenant | Add-Member -NotePropertyName DedicatedDatabase -NotePropertyValue ($tenancy -eq 'isolated') -Force
        if ($tenancy -eq 'isolated') {
            $mainConn = $cfg.ConnectionStrings.Default
            if ($cfg.Database.Provider -eq 'Sqlite') {
                $tpl = "Data Source=" + (Join-Path $dataDir 'data\tenants\{code}.db')
            } else {
                $tpl = [regex]::Replace($mainConn, '(?i)(Database|Initial Catalog)=([^;]*)', { param($m) $m.Groups[1].Value + '=' + $m.Groups[2].Value + '_{code}' })
            }
            $cfg.Tenant | Add-Member -NotePropertyName DatabaseTemplate -NotePropertyValue $tpl -Force
            if ($cfg.Database.Provider -eq 'Sqlite') { New-Item -ItemType Directory -Force -Path (Join-Path $dataDir 'data\tenants') | Out-Null }
        }
        Write-Host "租戶模式：$tenancy"
    }

    # 網站標題：每次依畫面寫入；留空代表移除，改用前端內建的預設標題
    if ($hasTitle) {
        if (-not $cfg.PSObject.Properties['Site']) { $cfg | Add-Member -NotePropertyName Site -NotePropertyValue ([pscustomobject]@{}) }
        if ($siteTitle) { $cfg.Site | Add-Member -NotePropertyName Title -NotePropertyValue $siteTitle -Force } elseif ($cfg.Site.PSObject.Properties['Title']) { $cfg.Site.PSObject.Properties.Remove('Title') }
        Write-Host "網站標題：$siteTitle"
    }

    Set-Default $cfg 'Database:Provider' 'Sqlite'
    Set-Default $cfg 'Database:AutoMigrate' $true
    Set-Default $cfg 'Database:AutoSeed' $true
    Set-Default $cfg 'ConnectionStrings:Default' ("Data Source=" + (Join-Path $dataDir 'data\markke.db'))
    Set-Default $cfg 'Cache:Provider' 'Memory'
    Set-Default $cfg 'Upload:Root' (Join-Path $dataDir 'uploads')
    $bytes = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    Set-Default $cfg 'Jwt:Secret' ([Convert]::ToBase64String($bytes))      # 每台伺服器各自產生；升級時保留，登入狀態不會失效

    # 由安裝程式管理的 Kestrel 端點：每次依選擇重寫。IIS 模式的連接埠由 IIS 繫結決定，不能再設 Kestrel 端點。
    $old = $cfg.PSObject.Properties['Kestrel']
    $prevPass = $null
    if ($old -and $old.Value.Endpoints.Https.Certificate.Password) { $prevPass = $old.Value.Endpoints.Https.Certificate.Password; $prevPath = $old.Value.Endpoints.Https.Certificate.Path }
    if ($old) { $cfg.PSObject.Properties.Remove('Kestrel') }
    if ($mode -ne 'iis') {
        $eps = [ordered]@{ Http = @{ Url = "http://*:$port" } }
        if ($httpsPort -gt 0 -and $certPath) {
            if (-not $certPass -and $prevPass -and $prevPath -eq $certPath) { $certPass = $prevPass }   # 升級時不必重填密碼
            $eps.Https = @{ Url = "https://*:$httpsPort"; Certificate = @{ Path = $certPath; Password = $certPass } }
        }
        $cfg | Add-Member -NotePropertyName 'Kestrel' -NotePropertyValue ([pscustomobject]@{ Endpoints = $eps })
    }
    [IO.File]::WriteAllText($cfgPath, ($cfg | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding $false))
    Write-Host "設定檔已更新：$cfgPath"

    # ---- 2. 依模式設定（先把另外兩種模式的殘留清掉，切換模式才乾淨）----
    function Remove-Service {
        $s = Get-Service -Name $svcName -ErrorAction SilentlyContinue
        if ($s) {
            if ($s.Status -ne 'Stopped') { Stop-Service $svcName -Force -ErrorAction SilentlyContinue; try { $s.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30)) } catch {} }
            & sc.exe delete $svcName | Out-Null; Write-Host "已移除服務 $svcName"
        }
    }
    function Remove-IisSite {
        if (-not (Test-Path $appcmd)) { return }
        if (& $appcmd list site "/name:$siteName" 2>$null) { & $appcmd delete site "/site.name:$siteName" | Out-Null; Write-Host "已移除 IIS 網站 $siteName" }
        if (& $appcmd list apppool "/name:$siteName" 2>$null) { & $appcmd delete apppool "/apppool.name:$siteName" | Out-Null }
    }

    $exe = Join-Path $appDir 'MarkKe.Admin.exe'
    if (-not (Test-Path $exe)) { Fail "找不到 $exe" }

    switch ($mode) {
        'service' {
            Remove-IisSite
            $s = Get-Service -Name $svcName -ErrorAction SilentlyContinue
            if ($s) {   # 已存在：只更新執行檔路徑，保留使用者在服務管理員改過的帳號等設定
                if ($s.Status -ne 'Stopped') { Stop-Service $svcName -Force; try { $s.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30)) } catch {} }
                & sc.exe config $svcName binPath= "`"$exe`"" start= auto | Out-Null
            } else {
                New-Service -Name $svcName -BinaryPathName "`"$exe`"" -DisplayName '小柯後台框架 (MarkKe Admin)' -Description '小柯後台框架（MarkKe）伺服器' -StartupType Automatic | Out-Null
            }
            & sc.exe failure $svcName reset= 86400 actions= restart/5000/restart/30000/restart/60000 | Out-Null   # 異常結束自動重啟
            Start-Service $svcName
            Write-Host "服務 $svcName 已啟動"
        }
        'standalone' {
            Remove-IisSite; Remove-Service
            Write-Host "獨立執行模式：不註冊服務，請由開始功能表的「啟動 MarkKe」手動啟動"
        }
        'iis' {
            if (-not (Test-Path $appcmd)) { Fail '這台電腦沒有安裝 IIS（找不到 appcmd.exe）。請先安裝 IIS，或改選「Windows 服務」。' }
            if (-not (Test-Path "$env:ProgramFiles\IIS\Asp.Net Core Module\V2\aspnetcorev2.dll")) { Fail '找不到 ASP.NET Core Module（IIS 需要它才能執行 ASP.NET Core 網站）。請安裝 Hosting Bundle，或改選「Windows 服務」。' }
            Remove-Service
            if (-not (& $appcmd list apppool "/name:$siteName" 2>$null)) { & $appcmd add apppool "/name:$siteName" /managedRuntimeVersion: /managedPipelineMode:Integrated | Out-Null }
            & $appcmd set apppool "/apppool.name:$siteName" /startMode:AlwaysRunning /processModel.idleTimeout:00:00:00 | Out-Null   # 排程工作需要程序一直在，不能閒置回收
            if (-not (& $appcmd list site "/name:$siteName" 2>$null)) {
                & $appcmd add site "/name:$siteName" "/bindings:http/*:${port}:" "/physicalPath:$appDir" | Out-Null
            } else {
                & $appcmd set site "/site.name:$siteName" "/bindings:http/*:${port}:" | Out-Null
                & $appcmd set vdir "/vdir.name:$siteName/" "/physicalPath:$appDir" | Out-Null
            }
            & $appcmd set app "/app.name:$siteName/" "/applicationPool:$siteName" | Out-Null
            # 應用程式集區的虛擬帳戶要能讀程式、寫資料（資料庫、上傳檔、記錄）
            & icacls.exe $dataDir /grant "IIS AppPool\${siteName}:(OI)(CI)M" /T /C | Out-Null
            & icacls.exe $appDir  /grant "IIS AppPool\${siteName}:(OI)(CI)RX" /T /C | Out-Null
            & $appcmd start apppool "/apppool.name:$siteName" | Out-Null
            & $appcmd start site "/site.name:$siteName" | Out-Null
            Write-Host "IIS 網站 $siteName 已啟動（應用程式集區：$siteName，連接埠 $port）"
        }
        default { Fail "未知的部署方式：$mode" }
    }

    # ---- 3. 防火牆（只有使用者勾選才加；先清掉舊規則，連接埠改了才不會殘留）----
    Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    if ($firewall) {
        $ports = @($port); if ($mode -ne 'iis' -and $httpsPort -gt 0 -and $certPath) { $ports += $httpsPort }
        New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Action Allow -Protocol TCP -LocalPort $ports | Out-Null
        Write-Host "已開放防火牆連接埠：$($ports -join ', ')"
    }

    # ---- 4. 健康檢查（服務與 IIS 模式；獨立模式沒有啟動，略過）----
    if ($mode -ne 'standalone') {
        $ok = $false
        for ($i = 0; $i -lt 60 -and -not $ok; $i++) {
            try { $r = Invoke-WebRequest -Uri "http://localhost:$port/health" -UseBasicParsing -TimeoutSec 5; if ($r.StatusCode -eq 200) { $ok = $true } } catch {
                if ($_.Exception.Response -and [int]$_.Exception.Response.StatusCode -eq 503) { $ok = $true; Write-Host '健康檢查回 503（降級）：伺服器已啟動，但資料庫或快取異常，請查看 /health' }
            }
            if (-not $ok) { Start-Sleep -Seconds 1 }
        }
        if (-not $ok) { Write-Host "60 秒內 http://localhost:$port/health 沒有回應"; try { Stop-Transcript | Out-Null } catch {}; exit 2 }
        Write-Host "健康檢查通過：http://localhost:$port/health"
    }
    try { Stop-Transcript | Out-Null } catch {}
    exit 0
}
catch {
    Write-Host "設定失敗：$($_.Exception.Message)"
    try { Stop-Transcript | Out-Null } catch {}
    exit 1
}
