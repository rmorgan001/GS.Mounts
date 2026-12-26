; Copyright(C) 2019-2026 Rob Morgan. Licensed under the GNU GPL v3 or later.
; Setup for GreenSwamp Mounts, based on GSServer's GreenSwampSetup.iss (spec section 16).
; Keep this file UTF-8 with a byte order mark.
;
; Build the server first, then this script:
;   dotnet publish src/GS.Mounts.LocalServer -c Release -o out/server
;   dotnet publish src/GS.Mounts.Desktop -c Release -o out/server
;   ISCC installer\GreenSwampMountsSetup.iss
; A version can be given with /DMyAppVersion=1.2.3.

#ifndef MyAppVersion
  #define MyAppVersion "0.1.12"
#endif
#define MyAppName "GreenSwamp Mounts"
#define MyAppExe "GS.Mounts.LocalServer.exe"

[Setup]
AppId={{CC1B52BD-3B7B-4062-BACC-7075B2BCACA6}
AppName={#MyAppName}
AppVerName={#MyAppName} {#MyAppVersion}
AppVersion={#MyAppVersion}
AppPublisher=Rob Morgan
VersionInfoVersion={#MyAppVersion}
OutputDir=..\out\installer
OutputBaseFilename=GSMounts-{#MyAppVersion}Setup
; "x64compatible" is Inno Setup 6.3 and later; older versions know only "x64".
#if Ver >= 0x06030000
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#else
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
#endif
MinVersion=10.0
PrivilegesRequired=admin
DefaultDirName={commoncf}\ASCOM\Telescope\GreenSwampMounts
UninstallFilesDir={commoncf}\ASCOM\Uninstall\Telescope\GreenSwampMounts
DisableDirPage=yes
DisableProgramGroupPage=yes
; The server's, and the desktop window's (which is per signed-in user).
AppMutex=Global\GreenSwampMounts.LocalServer,GreenSwampMounts.Desktop
LicenseFile=..\LICENSE
Compression=lzma2
SolidCompression=yes
SetupLogging=yes
ShowLanguageDialog=auto
WizardStyle=modern
; Sign the server and this setup when a certificate is available:
;SignTool=signtool
; Signed in CI: iscc /DSign "/Sssign=..." (see .github/workflows/build.yml)
#ifdef Sign
SignTool=ssign
SignedUninstaller=yes
#endif

[Languages]
; The names are what setup passes to the server: /register /{language}
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "de"; MessagesFile: "compiler:Languages\German.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"
; A translation Inno Setup does not ship, so a copy is kept here, from
; https://github.com/kira-96/Inno-Setup-Chinese-Simplified-Translation
Name: "zh"; MessagesFile: "Languages\ChineseSimplified.isl"

[CustomMessages]
en.RemoveSettings=Remove my settings when uninstalling
fr.RemoveSettings=Supprimer mes réglages à la désinstallation
de.RemoveSettings=Meine Einstellungen beim Deinstallieren entfernen
it.RemoveSettings=Rimuovi le mie impostazioni alla disinstallazione
zh.RemoveSettings=卸载时删除我的设置
en.PreviousVersion=Setup will now remove the previous version. Your settings are kept.
fr.PreviousVersion=Le programme d'installation va supprimer la version précédente. Vos réglages sont conservés.
de.PreviousVersion=Das Setup entfernt nun die vorherige Version. Ihre Einstellungen bleiben erhalten.
it.PreviousVersion=Il programma di installazione rimuoverà ora la versione precedente. Le impostazioni vengono conservate.
zh.PreviousVersion=安装程序现在将移除以前的版本。您的设置会保留。
en.NoPlatform=ASCOM Platform 7 or later is required and none is installed. You will find it at https://ascom-standards.org
fr.NoPlatform=La plateforme ASCOM 7 ou ultérieure est requise et aucune n'est installée. Vous la trouverez sur https://ascom-standards.org
de.NoPlatform=ASCOM Platform 7 oder neuer wird benötigt, aber keine ist installiert. Sie finden sie unter https://ascom-standards.org
it.NoPlatform=È richiesta la piattaforma ASCOM 7 o successiva, ma non è installata. La trovi su https://ascom-standards.org
zh.NoPlatform=需要 ASCOM Platform 7 或更高版本，但尚未安装。可从 https://ascom-standards.org 获取
en.OldPlatform=ASCOM Platform 7 or later is required, but Platform %1 is installed. You will find the latest at https://ascom-standards.org
fr.OldPlatform=La plateforme ASCOM 7 ou ultérieure est requise, mais la version %1 est installée. La dernière se trouve sur https://ascom-standards.org
de.OldPlatform=ASCOM Platform 7 oder neuer wird benötigt, installiert ist %1. Die neueste finden Sie unter https://ascom-standards.org
it.OldPlatform=È richiesta la piattaforma ASCOM 7 o successiva, ma è installata la %1. L'ultima si trova su https://ascom-standards.org
zh.OldPlatform=需要 ASCOM Platform 7 或更高版本，当前安装的是 %1。最新版本见 https://ascom-standards.org

[Tasks]
; Ticked unless the user unticks it: the owner looked for the shortcut after a first install on a laptop,
; 2026-12-25. An upgrade keeps what was chosen at the last install, so there the box must be ticked once.
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "removesettings"; Description: "{cm:RemoveSettings}"; Flags: unchecked

[Dirs]
; The server's settings. Never removed by the uninstaller itself. Logs go to each user's Documents\GS.Mounts.
Name: "{commonappdata}\GreenSwampMounts"; Permissions: users-modify; Flags: uninsneveruninstall

[Files]
Source: "..\out\server\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; Tasks: desktopicon

[Registry]
; Start with Windows is the server's own entry, written when the person turns it on. Removed for whoever uninstalls;
; another person's own entry is not reachable from here.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "GreenSwampMounts"; Flags: uninsdeletevalue dontcreatekey
; Read by the uninstaller.
Root: HKLM; Subkey: "Software\GreenSwamp\Mounts"; ValueType: dword; ValueName: "RemoveSettings"; ValueData: "1"; Tasks: removesettings; Flags: uninsdeletekey

[Run]
Filename: "{app}\{#MyAppExe}"; Parameters: "/register /{language}"; Flags: waituntilterminated

[UninstallRun]
Filename: "{app}\{#MyAppExe}"; Parameters: "/unregister /unprofile"; Flags: waituntilterminated; RunOnceId: "Unregister"

[Code]
const
  REQUIRED_PLATFORM = 7;

var
  RemoveSettings: Boolean;

// The version is text such as 7.1; only its first number matters, and it is read without regard to locale.
function InitializeSetup(): Boolean;
var
  Version: String;
  Dot, Major: Integer;
begin
  Version := '';
  RegQueryStringValue(HKEY_LOCAL_MACHINE_32, 'Software\ASCOM', 'PlatformVersion', Version);
  Dot := Pos('.', Version);
  if Dot > 0 then
    Major := StrToIntDef(Copy(Version, 1, Dot - 1), 0)
  else
    Major := StrToIntDef(Version, 0);
  Result := Major >= REQUIRED_PLATFORM;
  if not Result then
  begin
    if Version = '' then
      SuppressibleMsgBox(CustomMessage('NoPlatform'), mbCriticalError, MB_OK, IDOK)
    else
      SuppressibleMsgBox(FmtMessage(CustomMessage('OldPlatform'), [Version]), mbCriticalError, MB_OK, IDOK);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Key, Uninstaller: String;
  ResultCode: Integer;
begin
  if CurStep = ssInstall then
  begin
    Key := ExpandConstant('Software\Microsoft\Windows\CurrentVersion\Uninstall\{#SetupSetting("AppId")}_is1');
    if RegQueryStringValue(HKLM, Key, 'UninstallString', Uninstaller) then
    begin
      SuppressibleMsgBox(CustomMessage('PreviousVersion'), mbInformation, MB_OK, IDOK);
      Exec(RemoveQuotes(Uninstaller), '/VERYSILENT /SUPPRESSMSGBOXES /KEEPSETTINGS', '', SW_SHOWNORMAL,
        ewWaitUntilTerminated, ResultCode);
      Sleep(1000);
    end;
  end;
  if CurStep = ssDone then
    FileCopy(ExpandConstant('{log}'), ExpandConstant('{app}\') + ExtractFileName(ExpandConstant('{log}')), False);
end;

function InitializeUninstall(): Boolean;
var
  Chosen: Cardinal;
  I: Integer;
begin
  RemoveSettings := RegQueryDWordValue(HKLM, 'Software\GreenSwamp\Mounts', 'RemoveSettings', Chosen) and (Chosen = 1);
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), '/KEEPSETTINGS') = 0 then
      RemoveSettings := False;
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and RemoveSettings then
    DelTree(ExpandConstant('{commonappdata}\GreenSwampMounts'), True, True, True);
end;
