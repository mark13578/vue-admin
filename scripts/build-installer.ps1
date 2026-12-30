<#
  建置伺服器安裝程式：前端建置 → 後端自包含發行 → Inno Setup 打包。
  輸出：installer\output\MarkKe-Setup-<版本>.exe

  powershell -ExecutionPolicy Bypass -File scripts\build-installer.ps1 -Version 1.0.0
  -SkipUi       前端沒有變動時略過 npm 建置，沿用現有的 ui\dist
  需要：.NET SDK、Node.js（建置前端）、Inno Setup 6（winget install JRSoftware.InnoSetup）。目標電腦不需要任何一項。
#>
param(
    [string]$Version = '1.0.0',
    [switch]$SkipUi
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$build = Join-Path $root 'installer\build'
$publish = Join-Path $build 'publish'

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw '找不到 Inno Setup 6。請先安裝：winget install JRSoftware.InnoSetup' }

if (-not $SkipUi) {
    Write-Host '== 建置前端' -ForegroundColor Cyan
    Push-Location (Join-Path $root 'ui')
    try { if (-not (Test-Path node_modules)) { npm ci }; npm run build:prod; if ($LASTEXITCODE) { throw '前端建置失敗' } } finally { Pop-Location }
}
if (-not (Test-Path (Join-Path $root 'ui\dist\index.html'))) { throw '找不到 ui\dist\index.html，請先建置前端（不要加 -SkipUi）' }

Write-Host '== 發行後端（自包含，win-x64）' -ForegroundColor Cyan
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }
dotnet publish (Join-Path $root 'src\MarkKe.Admin\MarkKe.Admin.csproj') -c Release -r win-x64 --self-contained true -o $publish --nologo -v quiet -p:DebugType=None -p:DebugSymbols=false -p:Version=$Version
if ($LASTEXITCODE) { throw '後端發行失敗' }

Write-Host '== 放入前端' -ForegroundColor Cyan
$www = Join-Path $publish 'wwwroot'
if (Test-Path $www) { Remove-Item $www -Recurse -Force }
Copy-Item (Join-Path $root 'ui\dist') $www -Recurse

# 開發用的資料庫、上傳檔、本機設定不能進安裝包
foreach ($f in 'markke.db', 'markke.db-shm', 'markke.db-wal', 'appsettings.Local.json') { Remove-Item (Join-Path $publish $f) -Force -ErrorAction SilentlyContinue }
Remove-Item (Join-Path $publish 'uploads') -Recurse -Force -ErrorAction SilentlyContinue
$size = '{0:N0} MB' -f ((Get-ChildItem $publish -Recurse | Measure-Object Length -Sum).Sum / 1MB)
Write-Host "發行資料夾：$publish（$size）"

Write-Host '== 打包安裝程式' -ForegroundColor Cyan
# 語系檔只翻譯常用訊息，其餘用內建英文；編譯器會為每一則漏掉的訊息印一行警告，過濾掉避免蓋過真正的警告
& $iscc "/DAppVersion=$Version" "/DPublishDir=build\publish" (Join-Path $root 'installer\MarkKe.iss') | Where-Object { $_ -notmatch 'has not been defined for the "zhtw" language' }
if ($LASTEXITCODE) { throw 'Inno Setup 編譯失敗' }
$out = Join-Path $root "installer\output\MarkKe-Setup-$Version.exe"
Write-Host ("完成：$out（{0:N0} MB）" -f ((Get-Item $out).Length / 1MB)) -ForegroundColor Green
