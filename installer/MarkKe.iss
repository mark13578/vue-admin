; 小柯後台框架（MarkKe）伺服器安裝程式 — Inno Setup 6
; 建置：scripts\build-installer.ps1（會先發行後端與前端，再呼叫 ISCC）。
; 靜默安裝：MarkKe-Setup.exe /VERYSILENT /MODE=service /PORT=8080 [/HTTPSPORT=443 /CERT=C:\x.pfx /CERTPASS=xxx] [/FIREWALL=1] [/DIR=...]
;   MODE = standalone | service | iis；未指定 PORT 用 80，未指定 HTTPSPORT 但有 CERT 用 443。

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef PublishDir
  #define PublishDir "build\publish"
#endif

#define AppName "小柯後台框架"
#define AppId "{{6D1F5A3E-8C24-4E0B-9B57-3A1C7E52F0D4}"

[Setup]
AppId={#AppId}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=MarkKe
DefaultDirName={autopf}\MarkKe
DefaultGroupName=小柯後台框架
UninstallDisplayName={#AppName}
OutputDir=output
OutputBaseFilename=MarkKe-Setup-{#AppVersion}
Compression=lzma2/normal
SolidCompression=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
DisableProgramGroupPage=yes
DisableReadyPage=no
UsePreviousAppDir=yes
CloseApplications=no
; 之後加入授權檔：把 LicenseFile= 指到授權合約文字檔即可出現「授權合約」頁；FQDN 在 [Code] 的連接埠頁加一欄。

[Languages]
Name: "zhtw"; MessagesFile: "languages\ChineseTraditional.isl"

[Tasks]
Name: "firewall"; Description: "在 Windows 防火牆開放上面的連接埠（讓其他電腦可連線）"; GroupDescription: "網路："; Check: NeedsFirewallTask

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "appsettings.Local.json,appsettings.Local.json.bad,*.pdb"; Flags: recursesubdirs ignoreversion createallsubdirs
Source: "scripts\Configure-MarkKe.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion
Source: "scripts\Stop-MarkKe.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion
Source: "scripts\Remove-MarkKe.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion
Source: "scripts\Test-Port.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion
Source: "scripts\Test-Port.ps1"; DestDir: "{tmp}"; Flags: dontcopy
Source: "scripts\Test-Tcp.ps1"; DestDir: "{tmp}"; Flags: dontcopy
Source: "scripts\Test-Tcp.ps1"; DestDir: "{app}\scripts"; Flags: ignoreversion
Source: "files\start-markke.cmd"; DestDir: "{app}"; Flags: ignoreversion; Check: IsStandalone

[Dirs]
Name: "{commonappdata}\MarkKe"; Flags: uninsneveruninstall
Name: "{app}\Extensions"

[INI]
Filename: "{app}\開啟 MarkKe 後台.url"; Section: "InternetShortcut"; Key: "URL"; String: "{code:GetOpenUrl}"

[Icons]
Name: "{group}\開啟 MarkKe 後台"; Filename: "{app}\開啟 MarkKe 後台.url"
Name: "{group}\啟動 MarkKe（獨立執行）"; Filename: "{app}\start-markke.cmd"; WorkingDir: "{app}"; Check: IsStandalone
Name: "{group}\資料與記錄資料夾"; Filename: "{commonappdata}\MarkKe"
Name: "{group}\解除安裝"; Filename: "{uninstallexe}"

[Registry]
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "InstallDir"; ValueData: "{app}"; Flags: uninsdeletekey
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "Version"; ValueData: "{#AppVersion}"
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "Mode"; ValueData: "{code:GetModeName}"
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "Port"; ValueData: "{code:GetPortStr}"
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "HttpsPort"; ValueData: "{code:GetHttpsPortStr}"
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "CertPath"; ValueData: "{code:GetCertPath}"
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "DbProvider"; ValueData: "{code:GetDbProvider}"
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "DbHost"; ValueData: "{code:GetDbHost}"
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "DbPort"; ValueData: "{code:GetDbPort}"
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "DbName"; ValueData: "{code:GetDbName}"
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "DbUser"; ValueData: "{code:GetDbUser}"
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "SiteTitle"; ValueData: "{code:GetSiteTitle}"
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "CacheProvider"; ValueData: "{code:GetCacheProvider}"
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "TenancyMode"; ValueData: "{code:GetTenancyMode}"
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "RedisHost"; ValueData: "{code:GetRedisHost}"
Root: HKLM; Subkey: "Software\MarkKe\Server"; ValueType: string; ValueName: "RedisPort"; ValueData: "{code:GetRedisPort}"

[UninstallDelete]
Type: files; Name: "{app}\開啟 MarkKe 後台.url"
Type: filesandordirs; Name: "{app}\scripts"

[Code]
const
  RegKey = 'Software\MarkKe\Server';

var
  ModePage: TInputOptionWizardPage;
  PortPage: TInputQueryWizardPage;
  DbPage: TWizardPage;
  DbCombo: TNewComboBox;
  DbLabels: array[0..4] of TNewStaticText;
  DbEdits: array[0..4] of TNewEdit;      // 0 主機、1 連接埠、2 資料庫名稱、3 帳號、4 密碼
  DbNote: TNewStaticText;
  LastDbDefaultPort: String;
  SitePage: TWizardPage;
  TitleEdit: TNewEdit;
  CacheCombo: TNewComboBox;
  CacheNote: TNewStaticText;
  RedisLabels: array[0..2] of TNewStaticText;
  RedisEdits: array[0..2] of TNewEdit;   // 0 主機、1 連接埠、2 密碼
  TenantPage: TInputOptionWizardPage;
  ConfigFailed: Boolean;

// ---------- 取值（命令列參數 > 上次安裝的設定 > 預設值）----------
function PrevValue(Name: String): String;
begin
  if not RegQueryStringValue(HKLM, RegKey, Name, Result) then Result := '';
end;

function ParamOr(ParamName, RegName, Default: String): String;
begin
  Result := ExpandConstant('{param:' + ParamName + '|}');
  if Result = '' then Result := PrevValue(RegName);
  if Result = '' then Result := Default;
end;

function ModeIndex: Integer;
begin
  Result := 1;                                   // 預設：Windows 服務
  if Assigned(ModePage) then
  begin
    if ModePage.Values[0] then Result := 0
    else if ModePage.Values[2] then Result := 2;
  end;
end;

function GetModeName(Param: String): String;
begin
  case ModeIndex of
    0: Result := 'standalone';
    2: Result := 'iis';
  else
    Result := 'service';
  end;
end;

function IsStandalone: Boolean; begin Result := ModeIndex = 0; end;
function NeedsFirewallTask: Boolean; begin Result := ModeIndex <> 2; end;

function GetPort: Integer;
var s: String;
begin
  s := Trim(PortPage.Values[0]);
  if s = '' then Result := 80 else Result := StrToIntDef(s, -1);
end;

function GetCertPath(Param: String): String;
begin
  Result := Trim(PortPage.Values[2]);
end;

function GetHttpsPort: Integer;
var s: String;
begin
  if (ModeIndex = 2) or (GetCertPath('') = '') then begin Result := 0; Exit; end;
  s := Trim(PortPage.Values[1]);
  if s = '' then Result := 443 else Result := StrToIntDef(s, -1);
end;

function GetPortStr(Param: String): String;      begin Result := IntToStr(GetPort); end;
function GetHttpsPortStr(Param: String): String; begin Result := IntToStr(GetHttpsPort); end;

function GetOpenUrl(Param: String): String;
begin
  if (GetHttpsPort > 0) then
  begin
    Result := 'https://localhost';
    if GetHttpsPort <> 443 then Result := Result + ':' + IntToStr(GetHttpsPort);
  end else
  begin
    Result := 'http://localhost';
    if GetPort <> 80 then Result := Result + ':' + IntToStr(GetPort);
  end;
end;

// ---------- 資料庫 ----------
function DbProviderName: String;
begin
  case DbCombo.ItemIndex of
    1: Result := 'MySql';
    2: Result := 'SqlServer';
    3: Result := 'PostgreSql';
  else
    Result := 'Sqlite';
  end;
end;

function DbDefaultPort(Provider: String): String;
begin
  if Provider = 'MySql' then Result := '3306'
  else if Provider = 'SqlServer' then Result := '1433'
  else if Provider = 'PostgreSql' then Result := '5432'
  else Result := '';
end;

function GetDbProvider(Param: String): String; begin Result := DbProviderName; end;
function GetDbHost(Param: String): String;     begin Result := Trim(DbEdits[0].Text); end;
function GetDbPort(Param: String): String;     begin Result := Trim(DbEdits[1].Text); end;
function GetDbName(Param: String): String;     begin Result := Trim(DbEdits[2].Text); end;
function GetDbUser(Param: String): String;     begin Result := Trim(DbEdits[3].Text); end;

// ---------- 網站與快取 ----------
function MakeLabel(Parent: TWinControl; Left, Top, Width, Height: Integer; Caption: String): TNewStaticText;
begin
  Result := TNewStaticText.Create(Parent);
  Result.Parent := Parent;
  Result.Left := Left; Result.Top := Top;
  if Width > 0 then begin Result.AutoSize := False; Result.WordWrap := True; Result.Width := Width; Result.Height := Height; end;
  Result.Caption := Caption;
end;

function GetSiteTitle(Param: String): String;     begin Result := Trim(TitleEdit.Text); end;
function UseRedis: Boolean;                       begin Result := CacheCombo.ItemIndex = 1; end;
function GetCacheProvider(Param: String): String; begin if UseRedis then Result := 'Redis' else Result := 'Memory'; end;
function GetTenancyMode(Param: String): String;
begin
  if TenantPage.Values[0] then Result := 'single'
  else if TenantPage.Values[2] then Result := 'isolated'
  else Result := 'shared';
end;
function GetRedisHost(Param: String): String;     begin Result := Trim(RedisEdits[0].Text); end;
function GetRedisPort(Param: String): String;     begin Result := Trim(RedisEdits[1].Text); end;

procedure UpdateCacheControls;
var i: Integer;
begin
  for i := 0 to 2 do begin RedisLabels[i].Visible := UseRedis; RedisEdits[i].Visible := UseRedis; end;
  if UseRedis then
    CacheNote.Caption := '連到您已經有的 Redis 伺服器（安裝程式不會替您安裝 Redis）。只有要同時執行多個伺服器（負載平衡）時才需要，那時各台必須共用同一個 Jwt:Secret 與上傳資料夾。'
  else
    CacheNote.Caption := '單一台伺服器使用內建的記憶體快取即可，不需要 Redis。伺服器重新啟動後，登入狀態與快取會重新開始。';
end;

procedure CacheComboChange(Sender: TObject);
begin
  UpdateCacheControls;
end;

procedure UpdateDbControls;
var i: Integer; sqlite: Boolean; newDefault: String;
begin
  sqlite := DbProviderName = 'Sqlite';
  for i := 0 to 4 do begin DbEdits[i].Enabled := not sqlite; DbLabels[i].Enabled := not sqlite; end;
  // 換資料庫類型時，連接埠若還是上一種的預設值（或空白），就換成新的預設值
  newDefault := DbDefaultPort(DbProviderName);
  if (Trim(DbEdits[1].Text) = '') or (Trim(DbEdits[1].Text) = LastDbDefaultPort) then DbEdits[1].Text := newDefault;
  LastDbDefaultPort := newDefault;
  if sqlite then
    DbNote.Caption := '單一檔案資料庫，不需要另外安裝或設定，適合單機與中小規模使用。資料存放在資料資料夾。'
  else if DbProviderName = 'SqlServer' then
    DbNote.Caption := '帳號留空表示使用 Windows 整合驗證（服務模式為 SYSTEM 帳號，通常沒有權限，建議用 SQL 帳號）。若是具名執行個體，主機請填「主機\執行個體」，連接埠不使用。'
  else
    DbNote.Caption := '資料庫伺服器需要已經在執行。資料庫（schema）若不存在，伺服器第一次啟動時會嘗試建立；帳號需要建立資料表的權限。第一次啟動會自動建表並匯入初始資料。';
end;

procedure DbComboChange(Sender: TObject);
begin
  UpdateDbControls;
end;

function DataDir: String;
begin
  Result := ExpandConstant('{commonappdata}\MarkKe');
end;

function Ps: String;
begin
  Result := ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe');
end;

// ---------- 嚮導頁面 ----------
procedure InitializeWizard;
var m: String; i: Integer;
begin
  ModePage := CreateInputOptionPage(wpSelectDir, '部署方式', '請選擇伺服器的執行方式',
    '三種方式都已內含 .NET 執行環境（自包含），目標電腦不需要另外安裝 .NET。可以之後重新執行安裝程式切換。', True, False);
  ModePage.Add('獨立執行 — 不註冊服務、不動系統設定，需要時從開始功能表手動啟動。適合試用、示範與開發。');
  ModePage.Add('Windows 服務（建議）— 開機自動啟動、背景執行、異常結束自動重啟。不需要 IIS。');
  ModePage.Add('IIS 網站 — 掛在這台電腦既有的 IIS。需要已安裝 IIS 與 ASP.NET Core Hosting Bundle；安裝程式不會替您安裝它們。');
  m := ParamOr('MODE', 'Mode', 'service');
  if SameText(m, 'standalone') then ModePage.Values[0] := True
  else if SameText(m, 'iis') then ModePage.Values[2] := True
  else ModePage.Values[1] := True;

  PortPage := CreateInputQueryPage(ModePage.ID, '連接埠與憑證',
    '設定使用者連線的連接埠', '連接埠未填寫時：HTTP 使用 80、HTTPS 使用 443。HTTPS 需要憑證；沒有憑證就只啟用 HTTP。IIS 模式的憑證請直接在 IIS 管理員的網站繫結設定。');
  PortPage.Add('HTTP 連接埠（留空 = 80）：', False);
  PortPage.Add('HTTPS 連接埠（留空 = 443，只有提供憑證才啟用）：', False);
  PortPage.Add('HTTPS 憑證檔（.pfx，選填）：', False);
  PortPage.Add('憑證密碼（選填；升級時留空表示沿用）：', True);
  PortPage.Values[0] := ParamOr('PORT', 'Port', '');
  PortPage.Values[1] := ParamOr('HTTPSPORT', 'HttpsPort', '');
  PortPage.Values[2] := ParamOr('CERT', 'CertPath', '');
  PortPage.Values[3] := ExpandConstant('{param:CERTPASS|}');
  if PortPage.Values[0] = '80' then PortPage.Values[0] := '';
  if PortPage.Values[1] = '0' then PortPage.Values[1] := '';

  // ---- 資料庫頁 ----
  DbPage := CreateCustomPage(PortPage.ID, '資料庫', '選擇資料存放的資料庫');
  DbCombo := TNewComboBox.Create(DbPage);
  DbCombo.Parent := DbPage.Surface;
  DbCombo.Style := csDropDownList;
  DbCombo.Left := 0; DbCombo.Top := 0; DbCombo.Width := DbPage.SurfaceWidth;
  DbCombo.Items.Add('SQLite（內建，不需另外安裝）');
  DbCombo.Items.Add('MySQL / MariaDB');
  DbCombo.Items.Add('Microsoft SQL Server');
  DbCombo.Items.Add('PostgreSQL');
  DbCombo.OnChange := @DbComboChange;
  DbNote := TNewStaticText.Create(DbPage);
  DbNote.Parent := DbPage.Surface;
  DbNote.Left := 0; DbNote.Top := ScaleY(28); DbNote.Width := DbPage.SurfaceWidth; DbNote.AutoSize := False; DbNote.WordWrap := True; DbNote.Height := ScaleY(48);
  DbLabels[0] := nil;
  for i := 0 to 4 do
  begin
    DbLabels[i] := TNewStaticText.Create(DbPage);
    DbLabels[i].Parent := DbPage.Surface;
    DbLabels[i].Left := 0; DbLabels[i].Top := ScaleY(84 + i * 28) + 3;
    DbEdits[i] := TNewEdit.Create(DbPage);
    DbEdits[i].Parent := DbPage.Surface;
    DbEdits[i].Left := ScaleX(150); DbEdits[i].Top := ScaleY(84 + i * 28); DbEdits[i].Width := DbPage.SurfaceWidth - ScaleX(150);
  end;
  DbLabels[0].Caption := '伺服器位址：'; DbLabels[1].Caption := '連接埠：'; DbLabels[2].Caption := '資料庫名稱：';
  DbLabels[3].Caption := '帳號：'; DbLabels[4].Caption := '密碼（升級時留空表示沿用）：';
  DbEdits[4].PasswordChar := '*';

  m := ParamOr('DBPROVIDER', 'DbProvider', 'Sqlite');
  if SameText(m, 'MySql') then DbCombo.ItemIndex := 1
  else if SameText(m, 'SqlServer') then DbCombo.ItemIndex := 2
  else if SameText(m, 'PostgreSql') then DbCombo.ItemIndex := 3
  else DbCombo.ItemIndex := 0;
  DbEdits[0].Text := ParamOr('DBHOST', 'DbHost', 'localhost');
  DbEdits[1].Text := ParamOr('DBPORT', 'DbPort', '');
  DbEdits[2].Text := ParamOr('DBNAME', 'DbName', 'markke');
  DbEdits[3].Text := ParamOr('DBUSER', 'DbUser', '');
  DbEdits[4].Text := ExpandConstant('{param:DBPASS|}');
  LastDbDefaultPort := '';
  UpdateDbControls;

  // ---- 網站與快取頁 ----
  SitePage := CreateCustomPage(DbPage.ID, '網站與快取', '設定網站標題與快取');
  MakeLabel(SitePage.Surface, 0, 3, 0, 0, '網站標題：');
  TitleEdit := TNewEdit.Create(SitePage);
  TitleEdit.Parent := SitePage.Surface;
  TitleEdit.Left := ScaleX(90); TitleEdit.Top := 0; TitleEdit.Width := SitePage.SurfaceWidth - ScaleX(90);
  if ExpandConstant('{param:TITLE|}') <> '' then TitleEdit.Text := ExpandConstant('{param:TITLE|}')
  else if PrevValue('SiteTitle') <> '' then TitleEdit.Text := PrevValue('SiteTitle')
  else TitleEdit.Text := '小柯後台框架';
  MakeLabel(SitePage.Surface, 0, ScaleY(26), SitePage.SurfaceWidth, ScaleY(32), '顯示在登入頁、左上角與瀏覽器分頁。之後可改設定檔 appsettings.Local.json 的 Site:Title（留空使用預設）。');

  MakeLabel(SitePage.Surface, 0, ScaleY(76), 0, 0, '快取：');
  CacheCombo := TNewComboBox.Create(SitePage);
  CacheCombo.Parent := SitePage.Surface;
  CacheCombo.Style := csDropDownList;
  CacheCombo.Left := ScaleX(90); CacheCombo.Top := ScaleY(72); CacheCombo.Width := SitePage.SurfaceWidth - ScaleX(90);
  CacheCombo.Items.Add('記憶體（內建，建議）');
  CacheCombo.Items.Add('Redis（連到既有的 Redis 伺服器）');
  CacheCombo.OnChange := @CacheComboChange;
  CacheNote := TNewStaticText.Create(SitePage);
  CacheNote.Parent := SitePage.Surface;
  CacheNote.Left := 0; CacheNote.Top := ScaleY(100); CacheNote.Width := SitePage.SurfaceWidth; CacheNote.AutoSize := False; CacheNote.WordWrap := True; CacheNote.Height := ScaleY(48);
  for i := 0 to 2 do
  begin
    RedisLabels[i] := TNewStaticText.Create(SitePage);
    RedisLabels[i].Parent := SitePage.Surface;
    RedisLabels[i].Left := 0; RedisLabels[i].Top := ScaleY(156 + i * 28) + 3;
    RedisEdits[i] := TNewEdit.Create(SitePage);
    RedisEdits[i].Parent := SitePage.Surface;
    RedisEdits[i].Left := ScaleX(150); RedisEdits[i].Top := ScaleY(156 + i * 28); RedisEdits[i].Width := SitePage.SurfaceWidth - ScaleX(150);
  end;
  RedisLabels[0].Caption := 'Redis 位址：'; RedisLabels[1].Caption := '連接埠：'; RedisLabels[2].Caption := '密碼（選填；升級時留空表示沿用）：';
  RedisEdits[2].PasswordChar := '*';
  m := ParamOr('CACHE', 'CacheProvider', 'Memory');
  if SameText(m, 'Redis') then CacheCombo.ItemIndex := 1 else CacheCombo.ItemIndex := 0;
  RedisEdits[0].Text := ParamOr('REDISHOST', 'RedisHost', 'localhost');
  RedisEdits[1].Text := ParamOr('REDISPORT', 'RedisPort', '6379');
  RedisEdits[2].Text := ExpandConstant('{param:REDISPASS|}');
  UpdateCacheControls;

  TenantPage := CreateInputOptionPage(SitePage.ID, '租戶模式', '選擇這個系統要不要服務多個公司（租戶）',
    '這個選擇決定資料怎麼放。日後可在設定檔 appsettings.Local.json 的 Tenant 區段調整；從「單一」改成多租戶不需要搬資料，但已有專屬資料庫的租戶不能改回共用。', True, False);
  TenantPage.Add('單一租戶、單一資料庫 — 只有一家公司使用，不顯示租戶管理與登入的租戶欄位。最單純。');
  TenantPage.Add('多租戶、共用資料庫 — 多家公司共用一個資料庫，以租戶編號區隔資料。維運最簡單（預設）。');
  TenantPage.Add('多租戶、各租戶專屬資料庫 — 每家公司一個獨立資料庫，一家出問題或要升級、還原都不影響其他家。需要使用 MySQL／SQL Server／PostgreSQL（SQLite 也可，但每個租戶是一個檔案），資料庫帳號要有建立資料庫的權限。');
  m := ParamOr('TENANT', 'TenancyMode', 'shared');
  if SameText(m, 'single') then TenantPage.Values[0] := True
  else if SameText(m, 'isolated') then TenantPage.Values[2] := True
  else TenantPage.Values[1] := True;
end;

procedure CurPageChanged(CurPageID: Integer);
var i: Integer;
begin
  if CurPageID = PortPage.ID then
    for i := 1 to 3 do PortPage.Edits[i].Enabled := ModeIndex <> 2;
end;

// ---------- 驗證 ----------
function PortInUse(Port: Integer; var Who: String): Boolean;
var rc: Integer; res: AnsiString; resFile: String;
begin
  Result := False;
  ExtractTemporaryFile('Test-Port.ps1');
  resFile := ExpandConstant('{tmp}\port-result.txt');
  if Exec(Ps, '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\Test-Port.ps1') + '" -Port ' + IntToStr(Port) +
          ' -Mode ' + GetModeName('') + ' -ResultFile "' + resFile + '"', '', SW_HIDE, ewWaitUntilTerminated, rc) then
  begin
    if rc = 1 then
    begin
      Result := True;
      if LoadStringFromFile(resFile, res) then Who := Trim(String(res));
    end;
  end;
end;

function ValidateSettings(var Err: String): Boolean;
var p, hp, rc: Integer; who, cert: String; res: AnsiString;
begin
  Result := False;
  if ModeIndex = 2 then
  begin
    if not FileExists(ExpandConstant('{sys}\inetsrv\appcmd.exe')) then
    begin Err := '這台電腦沒有安裝 IIS。請先安裝 IIS（Windows 功能 > Internet Information Services），或改選「Windows 服務」。'; Exit; end;
    if not FileExists(ExpandConstant('{commonpf64}\IIS\Asp.Net Core Module\V2\aspnetcorev2.dll')) then
    begin Err := '找不到 ASP.NET Core Module。IIS 需要它才能執行 ASP.NET Core 網站，它隨「ASP.NET Core Hosting Bundle」安裝。' + #13#10 + #13#10 + '請安裝 Hosting Bundle，或改選「Windows 服務」。'; Exit; end;
  end;

  p := GetPort;
  if (p < 1) or (p > 65535) then begin Err := 'HTTP 連接埠必須是 1 到 65535 的數字。'; Exit; end;

  cert := GetCertPath('');
  if ModeIndex <> 2 then
  begin
    if (cert = '') and (Trim(PortPage.Values[1]) <> '') then
    begin Err := '填了 HTTPS 連接埠但沒有提供憑證檔。請提供 .pfx 憑證，或把 HTTPS 連接埠清空。'; Exit; end;
    if cert <> '' then
    begin
      if not FileExists(cert) then begin Err := '找不到憑證檔：' + cert; Exit; end;
      hp := GetHttpsPort;
      if (hp < 1) or (hp > 65535) then begin Err := 'HTTPS 連接埠必須是 1 到 65535 的數字。'; Exit; end;
      if hp = p then begin Err := 'HTTP 與 HTTPS 不能使用同一個連接埠。'; Exit; end;
    end;
  end;

  if DbProviderName <> 'Sqlite' then
  begin
    if GetDbHost('') = '' then begin Err := '請填資料庫伺服器位址。'; Exit; end;
    if GetDbName('') = '' then begin Err := '請填資料庫名稱。'; Exit; end;
    if (Pos(';', GetDbHost('') + GetDbName('') + GetDbUser('') + DbEdits[4].Text) > 0) then
    begin Err := '資料庫的位址、名稱、帳號與密碼不能包含分號（;）。請改用不含分號的密碼，或安裝後直接編輯 appsettings.Local.json。'; Exit; end;
    if (Pos('\', GetDbHost('')) = 0) and ((StrToIntDef(GetDbPort(''), -1) < 1) or (StrToIntDef(GetDbPort(''), -1) > 65535)) then
    begin Err := '資料庫連接埠必須是 1 到 65535 的數字。'; Exit; end;
    if (DbProviderName <> 'SqlServer') and (GetDbUser('') = '') then begin Err := '請填資料庫帳號。'; Exit; end;
    if Pos('\', GetDbHost('')) = 0 then
    begin
      ExtractTemporaryFile('Test-Tcp.ps1');
      if Exec(Ps, '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\Test-Tcp.ps1') + '" -HostName "' + GetDbHost('') + '" -Port ' + GetDbPort('') +
              ' -ResultFile "' + ExpandConstant('{tmp}\tcp-result.txt') + '"', '', SW_HIDE, ewWaitUntilTerminated, rc) and (rc = 1) then
      begin
        who := '';
        if LoadStringFromFile(ExpandConstant('{tmp}\tcp-result.txt'), res) then who := Trim(String(res));
        Err := '連不上資料庫伺服器 ' + GetDbHost('') + ':' + GetDbPort('') + '：' + who;
        Exit;
      end;
    end;
  end;

  if PortInUse(p, who) then
  begin
    Err := '連接埠 ' + IntToStr(p) + ' 已被其他程式使用：' + who + '。' + #13#10 + #13#10 + '請改用其他連接埠，或先停止該程式。';
    Exit;
  end;
  if (GetHttpsPort > 0) and PortInUse(GetHttpsPort, who) then
  begin
    Err := '連接埠 ' + IntToStr(GetHttpsPort) + ' 已被其他程式使用：' + who + '。' + #13#10 + #13#10 + '請改用其他連接埠，或先停止該程式。';
    Exit;
  end;
  Result := True;
end;

function ValidateSite(var Err: String): Boolean;
var rc: Integer; who: String; res: AnsiString;
begin
  Result := False;
  if Pos('"', GetSiteTitle('')) > 0 then begin Err := '網站標題不能包含雙引號。'; Exit; end;
  if UseRedis then
  begin
    if GetRedisHost('') = '' then begin Err := '請填 Redis 伺服器位址。'; Exit; end;
    if Pos(',', GetRedisHost('') + RedisEdits[2].Text) + Pos(';', GetRedisHost('') + RedisEdits[2].Text) > 0 then
    begin Err := 'Redis 位址與密碼不能包含逗號或分號。'; Exit; end;
    if (StrToIntDef(GetRedisPort(''), -1) < 1) or (StrToIntDef(GetRedisPort(''), -1) > 65535) then
    begin Err := 'Redis 連接埠必須是 1 到 65535 的數字。'; Exit; end;
    ExtractTemporaryFile('Test-Tcp.ps1');
    if Exec(Ps, '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{tmp}\Test-Tcp.ps1') + '" -HostName "' + GetRedisHost('') + '" -Port ' + GetRedisPort('') +
            ' -ResultFile "' + ExpandConstant('{tmp}\tcp-result.txt') + '"', '', SW_HIDE, ewWaitUntilTerminated, rc) and (rc = 1) then
    begin
      who := '';
      if LoadStringFromFile(ExpandConstant('{tmp}\tcp-result.txt'), res) then who := Trim(String(res));
      Err := '連不上 Redis ' + GetRedisHost('') + ':' + GetRedisPort('') + '：' + who;
      Exit;
    end;
  end;
  Result := True;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var err: String;
begin
  Result := True;
  if CurPageID = SitePage.ID then
  begin
    if not ValidateSite(err) then begin MsgBox(err, mbError, MB_OK); Result := False; end;
  end;
  if CurPageID = DbPage.ID then
  begin
    if not ValidateSettings(err) then begin MsgBox(err, mbError, MB_OK); Result := False; end;
  end;
end;

// ---------- 安裝前：升級時先停止舊版並備份資料庫；靜默安裝在這裡補驗證 ----------
function PrepareToInstall(var NeedsRestart: Boolean): String;
var err, prevDir, ver: String; rc: Integer;
begin
  Result := '';
  if not ValidateSettings(err) then begin Result := err; Exit; end;
  if not ValidateSite(err) then begin Result := err; Exit; end;

  prevDir := PrevValue('InstallDir');
  if prevDir = '' then prevDir := ExpandConstant('{app}');
  ver := PrevValue('Version');
  if DirExists(prevDir + '\scripts') or FileExists(prevDir + '\MarkKe.Admin.exe') then
  begin
    // 舊版的停止腳本可能不存在（第一版）：改用新版內含的腳本，先暫存到 {tmp}
    ExtractTemporaryFile('Test-Port.ps1');
    if FileExists(prevDir + '\scripts\Stop-MarkKe.ps1') then
      Exec(Ps, '-NoProfile -ExecutionPolicy Bypass -File "' + prevDir + '\scripts\Stop-MarkKe.ps1" -AppDir "' + prevDir + '" -DataDir "' + DataDir +
           '" -Version "' + ver + '"', '', SW_HIDE, ewWaitUntilTerminated, rc);
  end;
end;

// ---------- 安裝後設定 ----------
procedure RunConfigure;
var lines: TArrayOfString; argsFile: String; rc: Integer; fw: String;
begin
  argsFile := ExpandConstant('{tmp}\markke-setup.args');
  if WizardIsTaskSelected('firewall') and (ModeIndex <> 2) then fw := '1' else fw := '0';
  SetArrayLength(lines, 21);
  lines[0] := 'AppDir=' + ExpandConstant('{app}');
  lines[1] := 'DataDir=' + DataDir;
  lines[2] := 'Mode=' + GetModeName('');
  lines[3] := 'Port=' + IntToStr(GetPort);
  lines[4] := 'HttpsPort=' + IntToStr(GetHttpsPort);
  lines[5] := 'CertPath=' + GetCertPath('');
  lines[6] := 'CertPassword=' + PortPage.Values[3];
  lines[7] := 'Firewall=' + fw;
  lines[8] := 'Version={#AppVersion}';
  lines[9] := 'DbProvider=' + DbProviderName;
  lines[10] := 'DbHost=' + GetDbHost('');
  lines[11] := 'DbPort=' + GetDbPort('');
  lines[12] := 'DbName=' + GetDbName('');
  lines[13] := 'DbUser=' + GetDbUser('');
  lines[14] := 'DbPassword=' + DbEdits[4].Text;
  lines[15] := 'Title=' + GetSiteTitle('');
  lines[16] := 'CacheProvider=' + GetCacheProvider('');
  lines[17] := 'RedisHost=' + GetRedisHost('');
  lines[18] := 'RedisPort=' + GetRedisPort('');
  lines[19] := 'RedisPassword=' + RedisEdits[2].Text;
  lines[20] := 'TenancyMode=' + GetTenancyMode('');
  SaveStringsToUTF8File(argsFile, lines, False);
  WizardForm.StatusLabel.Caption := '正在設定伺服器（服務／網站／防火牆），並等待啟動...';
  WizardForm.Repaint;
  try
    if not Exec(Ps, '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\scripts\Configure-MarkKe.ps1') + '" -ArgsFile "' + argsFile + '"',
                '', SW_HIDE, ewWaitUntilTerminated, rc) then rc := 1;
  finally
    DeleteFile(argsFile);                       // 內含憑證密碼，用完立刻刪除
  end;
  if rc = 2 then
  begin
    ConfigFailed := True;
    SuppressibleMsgBox('已安裝並設定，但伺服器在 60 秒內沒有回應健康檢查。' + #13#10 + #13#10 +
      '請查看記錄：' + DataDir + '\logs\setup.log' + #13#10 + '服務模式也可在「事件檢視器 > Windows 記錄 > 應用程式」查看錯誤。', mbError, MB_OK, IDOK);
  end else if rc <> 0 then
  begin
    ConfigFailed := True;
    SuppressibleMsgBox('檔案已安裝，但伺服器設定失敗。' + #13#10 + #13#10 + '請查看記錄：' + DataDir + '\logs\setup.log' + #13#10 +
      '修正問題後可重新執行安裝程式。', mbError, MB_OK, IDOK);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then RunConfigure;
end;

function UpdateReadyMemo(Space, NewLine, MemoUserInfoInfo, MemoDirInfo, MemoTypeInfo, MemoComponentsInfo, MemoGroupInfo, MemoTasksInfo: String): String;
var s: String;
begin
  case ModeIndex of
    0: s := '獨立執行（手動啟動）';
    2: s := 'IIS 網站';
  else
    s := 'Windows 服務';
  end;
  Result := MemoDirInfo + NewLine + NewLine +
            '部署方式：' + NewLine + Space + s + NewLine + NewLine +
            '連接埠：' + NewLine + Space + 'HTTP ' + IntToStr(GetPort);
  if GetHttpsPort > 0 then Result := Result + '，HTTPS ' + IntToStr(GetHttpsPort) else if ModeIndex <> 2 then Result := Result + '（未提供憑證，不啟用 HTTPS）';
  case DbCombo.ItemIndex of
    1: s := 'MySQL / MariaDB';
    2: s := 'Microsoft SQL Server';
    3: s := 'PostgreSQL';
  else
    s := 'SQLite（內建）';
  end;
  if DbCombo.ItemIndex > 0 then s := s + '：' + GetDbHost('') + ':' + GetDbPort('') + ' / ' + GetDbName('');
  Result := Result + NewLine + NewLine + '資料庫：' + NewLine + Space + s;
  if UseRedis then s := 'Redis：' + GetRedisHost('') + ':' + GetRedisPort('') else s := '記憶體（內建）';
  Result := Result + NewLine + NewLine + '快取：' + NewLine + Space + s;
  if TenantPage.Values[0] then s := '單一租戶、單一資料庫'
  else if TenantPage.Values[2] then s := '多租戶、各租戶專屬資料庫'
  else s := '多租戶、共用資料庫';
  Result := Result + NewLine + NewLine + '租戶模式：' + NewLine + Space + s;
  if GetSiteTitle('') <> '' then Result := Result + NewLine + NewLine + '網站標題：' + NewLine + Space + GetSiteTitle('');
  Result := Result + NewLine + NewLine + '資料位置（升級與解除安裝時保留）：' + NewLine + Space + DataDir;
  if MemoTasksInfo <> '' then Result := Result + NewLine + NewLine + MemoTasksInfo;
end;

// ---------- 解除安裝 ----------
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var rc: Integer; delData: String;
begin
  if CurUninstallStep = usUninstall then
  begin
    delData := '';
    if UninstallSilent then
    begin
      if ExpandConstant('{param:DELETEDATA|0}') = '1' then delData := ' -DeleteData';
    end else if MsgBox('要同時刪除資料嗎？' + #13#10 + #13#10 + '包含資料庫、上傳的檔案、備份與記錄：' + #13#10 + ExpandConstant('{commonappdata}\MarkKe') + #13#10 + #13#10 +
                       '選「否」會保留資料，之後重新安裝可以接續使用。', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      delData := ' -DeleteData';
    Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
         '-NoProfile -ExecutionPolicy Bypass -File "' + ExpandConstant('{app}\scripts\Remove-MarkKe.ps1') + '" -AppDir "' + ExpandConstant('{app}') + '" -DataDir "' +
         ExpandConstant('{commonappdata}\MarkKe') + '"' + delData, '', SW_HIDE, ewWaitUntilTerminated, rc);
  end;
end;
