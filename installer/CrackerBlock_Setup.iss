; =============================================================================
; CrackerBlock Guardian — Official Windows Installer Script (Inno Setup 6)
; Supports both Online (Hybrid .NET 9 Local/HTTPS Bootstrapper) & Offline Modes
; Zero-Data-Loss In-Place Upgrades + Master PIN-Gated Upgrade & Uninstall
; =============================================================================

#ifndef AppVersion
  #define AppVersion "2.0.0"
#endif

#ifndef InstallerMode
  #define InstallerMode "Online"
#endif

#ifndef SourceDir
  #define SourceDir "..\Release_v2.0"
#endif

#ifndef OutputBaseDir
  #define OutputBaseDir "..\Release_v2.0_Installers"
#endif

#define AppName "CrackerBlock Guardian"
#define AppPublisher "CrackerBlock Security"
#define AppURL "https://crackerblock.com"
#define AppExeName "CrackerBlock.exe"
#define ServiceName "AppBlockerService"
#define DotNet9DownloadUrl "https://aka.ms/dotnet/9.0/windowsdesktop-runtime-win-x64.exe"

[Setup]
; Stable AppId ensures future v2.1 / v2.2 upgrades overwrite cleanly in-place with zero data loss
AppId={{B7E4F29C-5C6A-4E12-8D93-94A2F0C8B3E1}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion} ({#InstallerMode})
AppPublisher={#AppPublisher}
AppPublisherURL={#AppURL}
AppSupportURL={#AppURL}/support
AppUpdatesURL={#AppURL}/download
DefaultDirName={autopf}\CrackerBlock
DefaultGroupName={#AppName}
DisableProgramGroupPage=no
DisableDirPage=no
AllowNoIcons=yes
LicenseFile=EULA_and_Privacy.txt
OutputDir={#OutputBaseDir}
OutputBaseFilename=CrackerBlock_Setup_v{#AppVersion}_{#InstallerMode}
SetupIconFile=assets\CrackerBlock.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName} {#AppVersion}
WizardImageFile=assets\wizard_banner.bmp
WizardSmallImageFile=assets\wizard_small.bmp
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
; Standard LZMA2 compression only (never UPX/packers to protect antivirus reputation)
Compression=lzma2/ultra64
SolidCompression=yes
CloseApplications=no
RestartApplications=no
VersionInfoVersion={#AppVersion}.0
VersionInfoCompany={#AppPublisher}
VersionInfoProductName={#AppName}
VersionInfoDescription={#AppName} Installer ({#InstallerMode} Edition)

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &Desktop shortcut"; GroupDescription: "Additional shortcuts:"
Name: "autostart"; Description: "Launch {#AppName} automatically when Windows starts"; GroupDescription: "System integration:"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\{#AppExeName}"
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; IconFilename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Registry]
; Optional auto-start registration for current user (opens dashboard visibly on Windows logon without UAC)
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "CrackerBlockGuardian"; ValueData: """{app}\Dashboard\AppBlocker.UI.exe"" --startup"; Tasks: autostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\Dashboard\AppBlocker.UI.exe"; Description: "Launch {#AppName} now"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Code]
var
  DotNetDownloadPage: TDownloadWizardPage;
  LocalDotNetInstallerPath: string;
  NeedDotNet9Install: Boolean;
  WipeDataOnUninstall: Boolean;

function SetEnvironmentVariableW(lpName, lpValue: string): Boolean;
  external 'SetEnvironmentVariableW@kernel32.dll stdcall';

// -----------------------------------------------------------------------------
// Native Password-Masked Dialog for Master PIN / Emergency Recovery Key
// -----------------------------------------------------------------------------
function PromptForMasterPin(const TitleText, PromptText: string; var EnteredPin: string): Boolean;
var
  Form: TSetupForm;
  Lbl: TNewStaticText;
  Edit: TNewEdit;
  OkBtn, CancelBtn: TNewButton;
begin
  Result := False;
  EnteredPin := '';

  Form := CreateCustomForm();
  try
    Form.ClientWidth := ScaleX(420);
    Form.ClientHeight := ScaleY(165);
    Form.Caption := TitleText;
    Form.BorderStyle := bsDialog;
    Form.Position := poScreenCenter;

    Lbl := TNewStaticText.Create(Form);
    Lbl.Parent := Form;
    Lbl.Left := ScaleX(16);
    Lbl.Top := ScaleY(16);
    Lbl.Width := ScaleX(388);
    Lbl.WordWrap := True;
    Lbl.AutoSize := True;
    Lbl.Caption := PromptText;

    Edit := TNewEdit.Create(Form);
    Edit.Parent := Form;
    Edit.Left := ScaleX(16);
    Edit.Top := Lbl.Top + Lbl.Height + ScaleY(14);
    Edit.Width := ScaleX(388);
    Edit.PasswordChar := '*';

    OkBtn := TNewButton.Create(Form);
    OkBtn.Parent := Form;
    OkBtn.Caption := 'Verify';
    OkBtn.Left := ScaleX(236);
    OkBtn.Top := Edit.Top + Edit.Height + ScaleY(18);
    OkBtn.Width := ScaleX(80);
    OkBtn.Height := ScaleY(26);
    OkBtn.ModalResult := mrOk;
    OkBtn.Default := True;

    CancelBtn := TNewButton.Create(Form);
    CancelBtn.Parent := Form;
    CancelBtn.Caption := 'Cancel';
    CancelBtn.Left := ScaleX(324);
    CancelBtn.Top := OkBtn.Top;
    CancelBtn.Width := ScaleX(80);
    CancelBtn.Height := ScaleY(26);
    CancelBtn.ModalResult := mrCancel;
    CancelBtn.Cancel := True;

    Form.ClientHeight := OkBtn.Top + OkBtn.Height + ScaleY(18);
    Form.ActiveControl := Edit;

    if Form.ShowModal() = mrOk then
    begin
      EnteredPin := Trim(Edit.Text);
      Result := True;
    end;
  finally
    Form.Free;
  end;
end;

// -----------------------------------------------------------------------------
// Locate Existing Installed AppBlocker.Watchdog.exe (for Upgrade or Uninstall)
// -----------------------------------------------------------------------------
function FindExistingWatchdogExe(): string;
var
  ImagePath, ServiceDir, Candidate: string;
  QuotePos: Integer;
begin
  Result := '';

  // 1. Check current target/installed directory first
  Candidate := ExpandConstant('{app}\Service\AppBlocker.Watchdog.exe');
  if FileExists(Candidate) then
  begin
    Result := Candidate;
    Exit;
  end;

  // 2. Check registered Windows Service ImagePath (catches upgrades from custom install paths or Release_v2.0)
  if RegQueryStringValue(HKLM, 'SYSTEM\CurrentControlSet\Services\{#ServiceName}', 'ImagePath', ImagePath) then
  begin
    ImagePath := Trim(ImagePath);
    if (Length(ImagePath) > 0) and (ImagePath[1] = '"') then
    begin
      Delete(ImagePath, 1, 1);
      QuotePos := Pos('"', ImagePath);
      if QuotePos > 0 then
        ImagePath := Copy(ImagePath, 1, QuotePos - 1);
    end;
    ServiceDir := ExtractFileDir(ImagePath);
    Candidate := AddBackslash(ServiceDir) + 'AppBlocker.Watchdog.exe';
    if FileExists(Candidate) then
    begin
      Result := Candidate;
      Exit;
    end;
  end;
end;

// -----------------------------------------------------------------------------
// Verify Master PIN (or Emergency Recovery Key) via AppBlocker.Watchdog.exe
// Uses Win32 SetEnvironmentVariableW so secret is NEVER exposed in CLI args
// -----------------------------------------------------------------------------
function AuthorizeExistingProtection(const ActionName: string): Boolean;
var
  WatchdogExe, EnteredSecret: string;
  ResultCode, Attempt: Integer;
begin
  Result := True;
  WatchdogExe := FindExistingWatchdogExe();
  if WatchdogExe = '' then
    Exit;

  // Exit code 10 means Master PIN protection is active
  if not Exec(WatchdogExe, '--has-pin', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    Exit;

  if ResultCode <> 10 then
  begin
    // No Master PIN set; signal clean shutdown so watchdog won't fight installer
    Exec(WatchdogExe, '--signal-shutdown', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exit;
  end;

  Result := False;
  for Attempt := 1 to 3 do
  begin
    if not PromptForMasterPin(
      'CrackerBlock Guardian — Authorization Required',
      'Master PIN protection is active on this PC.' + #13#10 +
      'Enter your Master PIN or Emergency Recovery Key (CB-XXXX-XXXX-XXXX) to ' + ActionName + ':',
      EnteredSecret) then
    begin
      Exit;
    end;

    if EnteredSecret = '' then
    begin
      MsgBox('Please enter your Master PIN or Emergency Recovery Key.', mbError, MB_OK);
      Continue;
    end;

    SetEnvironmentVariableW('CRACKERBLOCK_AUTH_SECRET', EnteredSecret);
    try
      if Exec(WatchdogExe, '--verify-auth', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0) then
      begin
        Result := True;
        Exit;
      end;
    finally
      SetEnvironmentVariableW('CRACKERBLOCK_AUTH_SECRET', '');
    end;

    if Attempt < 3 then
      MsgBox('Invalid Master PIN or Emergency Recovery Key. Please try again (' + IntToStr(3 - Attempt) + ' attempt(s) remaining).', mbError, MB_OK)
    else
      MsgBox('Authorization failed. ' + ActionName + ' aborted to protect your settings.', mbError, MB_OK);
  end;
end;

// -----------------------------------------------------------------------------
// Gracefully Stop Running CrackerBlock Processes & Windows Service
// -----------------------------------------------------------------------------
procedure StopExistingCrackerBlockProcesses();
var
  ResultCode, I: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM AppBlocker.Watchdog.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM AppBlocker.UI.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec(ExpandConstant('{sys}\sc.exe'), 'stop {#ServiceName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);

  for I := 1 to 15 do
  begin
    Sleep(500);
    if Exec(ExpandConstant('{sys}\cmd.exe'), '/c sc.exe query {#ServiceName} 2>&1 | find /I "STOPPED" >nul', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0) then
      Break;
    if Exec(ExpandConstant('{sys}\cmd.exe'), '/c sc.exe query {#ServiceName} 2>&1 | find /I "1060" >nul', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0) then
      Break;
  end;

  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM AppBlocker.Service.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(600);
end;

// -----------------------------------------------------------------------------
// Hybrid .NET 9.0 Windows Desktop Runtime (x64) Detection & Fallback
// -----------------------------------------------------------------------------
function HasDotNet9VersionInRegKey(const RootKey: Integer; const SubKey: string): Boolean;
var
  Names: TArrayOfString;
  I: Integer;
begin
  Result := False;
  if RegGetValueNames(RootKey, SubKey, Names) then
  begin
    for I := 0 to GetArrayLength(Names) - 1 do
    begin
      if Pos('9.', Names[I]) = 1 then
      begin
        Result := True;
        Exit;
      end;
    end;
  end;
end;

function IsDotNet9DesktopRuntimeInstalled(): Boolean;
var
  FindRec: TFindRec;
  SharedDir: string;
begin
  Result := False;

  if HasDotNet9VersionInRegKey(HKLM64, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App') then
  begin
    Result := True;
    Exit;
  end;

  if HasDotNet9VersionInRegKey(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64\sharedfx\Microsoft.WindowsDesktop.App') then
  begin
    Result := True;
    Exit;
  end;

  SharedDir := ExpandConstant('{commonpf64}\dotnet\shared\Microsoft.WindowsDesktop.App\9.*');
  if FindFirst(SharedDir, FindRec) then
  begin
    try
      Result := True;
    finally
      FindClose(FindRec);
    end;
  end;
end;

function FindLocalDotNet9Installer(): string;
var
  Candidate: string;
begin
  Result := '';

  Candidate := ExpandConstant('{src}\windowsdesktop-runtime-9.0-win-x64.exe');
  if FileExists(Candidate) then
  begin
    Result := Candidate;
    Exit;
  end;

  Candidate := ExpandConstant('{src}\redist\windowsdesktop-runtime-9.0-win-x64.exe');
  if FileExists(Candidate) then
  begin
    Result := Candidate;
    Exit;
  end;
end;

function OnDownloadProgress(const Url, FileName: String; const Progress, ProgressMax: Int64): Boolean;
begin
  if ProgressMax <> 0 then
    Log(Format('Downloading .NET 9 Desktop Runtime: %d of %d bytes', [Progress, ProgressMax]))
  else
    Log(Format('Downloading .NET 9 Desktop Runtime: %d bytes', [Progress]));
  Result := True;
end;

procedure InitializeWizard();
begin
  NeedDotNet9Install := False;
  LocalDotNetInstallerPath := '';

#if InstallerMode == "Online"
  DotNetDownloadPage := CreateDownloadPage(
    'Installing Microsoft .NET 9 Desktop Runtime',
    'CrackerBlock Guardian requires the official Microsoft .NET 9.0 Desktop Runtime (x64). Downloading automatically...',
    @OnDownloadProgress);
#endif
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;

  if CurPageID = wpReady then
  begin
    // 1. If upgrading an existing PIN-protected installation, verify Master PIN BEFORE modifying anything
    if not AuthorizeExistingProtection('upgrade CrackerBlock Guardian') then
    begin
      Result := False;
      Exit;
    end;

#if InstallerMode == "Online"
    // 2. Hybrid .NET 9 check: installed -> local offline file -> HTTPS download from Microsoft
    NeedDotNet9Install := not IsDotNet9DesktopRuntimeInstalled();
    if NeedDotNet9Install then
    begin
      LocalDotNetInstallerPath := FindLocalDotNet9Installer();
      if LocalDotNetInstallerPath <> '' then
      begin
        Log('Using local offline .NET 9 Desktop Runtime installer: ' + LocalDotNetInstallerPath);
      end
      else
      begin
        DotNetDownloadPage.Clear;
        DotNetDownloadPage.Add('{#DotNet9DownloadUrl}', 'windowsdesktop-runtime-9.0-win-x64.exe', '');
        DotNetDownloadPage.Show;
        try
          try
            DotNetDownloadPage.Download;
            LocalDotNetInstallerPath := ExpandConstant('{tmp}\windowsdesktop-runtime-9.0-win-x64.exe');
          except
            if DotNetDownloadPage.AbortedByUser then
            begin
              MsgBox('Download cancelled. CrackerBlock requires Microsoft .NET 9.0 Desktop Runtime (x64) to run.', mbInformation, MB_OK);
            end
            else
            begin
              MsgBox(
                'Could not download Microsoft .NET 9.0 Desktop Runtime (x64). You may be offline or behind a firewall.' + #13#10 + #13#10 +
                'Offline installation options:' + #13#10 +
                '  1. Place "windowsdesktop-runtime-9.0-win-x64.exe" in the same folder as this Setup file and click Install again; OR' + #13#10 +
                '  2. Run the CrackerBlock Offline Full Installer (CrackerBlock_Setup_v{#AppVersion}_Offline.exe), which needs no internet.',
                mbError, MB_OK);
            end;
            Result := False;
          end;
        finally
          DotNetDownloadPage.Hide;
        end;
      end;
    end;
#endif
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := '';

  // 1. Stop any running CrackerBlock service/UI cleanly so binaries replace with zero file-lock errors
  StopExistingCrackerBlockProcesses();

  // 2. Install .NET 9 Desktop Runtime silently if needed (Online mode)
  if NeedDotNet9Install and (LocalDotNetInstallerPath <> '') and FileExists(LocalDotNetInstallerPath) then
  begin
    if not Exec(LocalDotNetInstallerPath, '/install /quiet /norestart', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
    begin
      Result := 'Failed to launch the Microsoft .NET 9.0 Desktop Runtime installer.';
      Exit;
    end;
    if (ResultCode <> 0) and (ResultCode <> 3010) and (ResultCode <> 1638) then
    begin
      Result := Format('Microsoft .NET 9.0 Desktop Runtime installation returned error code %d. Please install it manually or use the Offline Full Installer.', [ResultCode]);
      Exit;
    end;
    if ResultCode = 3010 then
      NeedsRestart := True;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ServiceExe, ProgramDataDir, ScExe: string;
  ResultCode: Integer;
begin
  if CurStep = ssPostInstall then
  begin
    ServiceExe := ExpandConstant('{app}\Service\AppBlocker.Service.exe');
    ProgramDataDir := ExpandConstant('{commonappdata}\AppBlocker');
    ScExe := ExpandConstant('{sys}\sc.exe');

    // Ensure isolated ProgramData folder exists with Modify rights for Users (never overwrites existing DB/license!)
    if not DirExists(ProgramDataDir) then
      ForceDirectories(ProgramDataDir);

    Exec(ExpandConstant('{sys}\icacls.exe'), '"' + ProgramDataDir + '" /grant *S-1-5-32-545:(OI)(CI)M /T /Q', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);

    // Register or update AppBlockerService with automatic startup, SafeBoot protection, failure recovery, and start it
    if not (Exec(ScExe, 'query {#ServiceName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0)) then
      Exec(ScExe, 'create {#ServiceName} binPath= "\"' + ServiceExe + '\"" start= auto DisplayName= "CrackerBlock Enforcement Engine"', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);

    Exec(ScExe, 'config {#ServiceName} binPath= "\"' + ServiceExe + '\"" start= auto', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec(ScExe, 'description {#ServiceName} "Protects applications and websites with anti-tamper parental and focus enforcement."', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec(ScExe, 'failure {#ServiceName} reset= 86400 actions= restart/5000/restart/5000/restart/5000', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec(ScExe, 'failureflag {#ServiceName} 1', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);

    RegWriteStringValue(HKLM, 'SYSTEM\CurrentControlSet\Control\SafeBoot\Minimal\{#ServiceName}', '', 'Service');
    RegWriteStringValue(HKLM, 'SYSTEM\CurrentControlSet\Control\SafeBoot\Network\{#ServiceName}', '', 'Service');

    Exec(ScExe, 'start {#ServiceName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end;
end;

// -----------------------------------------------------------------------------
// PIN-Gated Clean Uninstall + Optional Factory Wipe (PDPA & Consumer Compliant)
// -----------------------------------------------------------------------------
function InitializeUninstall(): Boolean;
var
  Answer: Integer;
begin
  WipeDataOnUninstall := False;

  if not AuthorizeExistingProtection('uninstall CrackerBlock Guardian') then
  begin
    Result := False;
    Exit;
  end;

  if not UninstallSilent() then
  begin
    Answer := MsgBox(
      'Do you want to perform a COMPLETE FACTORY WIPE and erase all saved rules, Master PIN, license file, and anti-reset registry markers?' + #13#10 + #13#10 +
      '  • Click YES to permanently delete all CrackerBlock data from this PC.' + #13#10 +
      '  • Click NO to uninstall the app while keeping your rules and license in C:\ProgramData\AppBlocker\ for a future reinstall.',
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2);
    WipeDataOnUninstall := (Answer = IDYES);
  end;

  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ResultCode: Integer;
  PsCleanupCmd, ProgramDataDir: string;
begin
  if CurUninstallStep = usUninstall then
  begin
    // 1. Stop service, watchdog, and UI cleanly before removing files
    StopExistingCrackerBlockProcesses();

    // 2. Delete Windows Service & SafeBoot registration
    Exec(ExpandConstant('{sys}\sc.exe'), 'delete {#ServiceName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec(ExpandConstant('{sys}\reg.exe'), 'delete "HKLM\SYSTEM\CurrentControlSet\Control\SafeBoot\Minimal\{#ServiceName}" /f', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec(ExpandConstant('{sys}\reg.exe'), 'delete "HKLM\SYSTEM\CurrentControlSet\Control\SafeBoot\Network\{#ServiceName}" /f', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);

    // 3. Restore Windows Proxy across all hives, remove AppBlocker Root CA, restore browser policies & Task Manager, flush DNS
    PsCleanupCmd :=
      '-NoProfile -ExecutionPolicy Bypass -Command "' +
      '$hives = @(''HKCU:'',''HKLM:'',''Registry::HKEY_USERS\.DEFAULT'',''Registry::HKEY_USERS\S-1-5-18''); ' +
      'Get-ChildItem Registry::HKEY_USERS -ErrorAction SilentlyContinue | Where-Object { $_.PSChildName -like ''S-1-5-21-*'' -and $_.PSChildName -notlike ''*_Classes'' } | ForEach-Object { $hives += $_.PSPath }; ' +
      'foreach ($h in $hives) { ' +
      '  $p = Join-Path $h ''Software\Microsoft\Windows\CurrentVersion\Internet Settings''; ' +
      '  if (Test-Path $p) { Set-ItemProperty -Path $p -Name ProxyEnable -Value 0 -Type DWord -ErrorAction SilentlyContinue; $srv = (Get-ItemProperty -Path $p -Name ProxyServer -ErrorAction SilentlyContinue).ProxyServer; if ($srv -and $srv -like ''*18888*'') { Remove-ItemProperty -Path $p -Name ProxyServer -ErrorAction SilentlyContinue } }; ' +
      '  foreach ($b in @(''Software\Policies\Google\Chrome'',''Software\Policies\Microsoft\Edge'',''Software\Policies\BraveSoftware\Brave'')) { $kp = Join-Path $h $b; if (Test-Path $kp) { foreach ($v in @(''IncognitoModeAvailability'',''InPrivateModeAvailability'',''DnsOverHttpsMode'',''BuiltInDnsClientEnabled'',''ProxyMode'')) { Remove-ItemProperty -Path $kp -Name $v -ErrorAction SilentlyContinue } } }; ' +
      '  $ff = Join-Path $h ''Software\Policies\Mozilla\Firefox''; if (Test-Path $ff) { Remove-ItemProperty -Path $ff -Name DisablePrivateBrowsing -ErrorAction SilentlyContinue; foreach ($sub in @(''DNSOverHTTPS'',''Proxy'',''Certificates'')) { $sp = Join-Path $ff $sub; if (Test-Path $sp) { Remove-Item -Path $sp -Recurse -Force -ErrorAction SilentlyContinue } } }; ' +
      '  $tm = Join-Path $h ''Software\Microsoft\Windows\CurrentVersion\Policies\System''; if (Test-Path $tm) { Remove-ItemProperty -Path $tm -Name DisableTaskMgr -ErrorAction SilentlyContinue }; ' +
      '  $run = Join-Path $h ''Software\Microsoft\Windows\CurrentVersion\Run''; if (Test-Path $run) { Remove-ItemProperty -Path $run -Name CrackerBlockGuardian -ErrorAction SilentlyContinue }; ' +
      '  $sa = Join-Path $h ''Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run''; if (Test-Path $sa) { Remove-ItemProperty -Path $sa -Name CrackerBlockGuardian -ErrorAction SilentlyContinue }; ' +
      '}; ' +
      'Get-ChildItem Cert:\LocalMachine\Root, Cert:\CurrentUser\Root -ErrorAction SilentlyContinue | Where-Object { $_.Subject -like ''*AppBlocker*'' } | Remove-Item -Force -ErrorAction SilentlyContinue; ' +
      'Add-Type -TypeDefinition ''using System; using System.Runtime.InteropServices; public class WinInet { [DllImport(\"wininet.dll\")] public static extern bool InternetSetOption(IntPtr h, int o, IntPtr b, int l); }''; ' +
      '[WinInet]::InternetSetOption([IntPtr]::Zero, 39, [IntPtr]::Zero, 0) | Out-Null; [WinInet]::InternetSetOption([IntPtr]::Zero, 37, [IntPtr]::Zero, 0) | Out-Null"';

    Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), PsCleanupCmd, '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Exec(ExpandConstant('{sys}\ipconfig.exe'), '/flushdns', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  end
  else if CurUninstallStep = usPostUninstall then
  begin
    // 4. Optional Factory Wipe (only after Master PIN verification + explicit YES)
    if WipeDataOnUninstall then
    begin
      ProgramDataDir := ExpandConstant('{commonappdata}\AppBlocker');
      if DirExists(ProgramDataDir) then
        DelTree(ProgramDataDir, True, True, True);
      Exec(ExpandConstant('{sys}\reg.exe'), 'delete "HKLM\SOFTWARE\AppBlocker" /f', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    end;
  end;
end;
