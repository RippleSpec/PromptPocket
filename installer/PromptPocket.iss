; Compile with tools/build-installer.ps1, which supplies the application version.
#ifndef AppVersion
  #error Build with tools/build-installer.ps1.
#endif

[Setup]
AppId=PromptPocket.Desktop
AppName=PromptPocket
AppVersion={#AppVersion}
VersionInfoVersion={#AppNumericVersion}
VersionInfoProductTextVersion={#AppVersion}
AppPublisher=PromptPocket
DefaultDirName={localappdata}\Programs\PromptPocket
DefaultGroupName=PromptPocket
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=PromptPocket-v{#AppVersion}-Setup
SetupIconFile=..\assets\PromptPocket.ico
InfoBeforeFile=安装前请读.txt
UninstallDisplayIcon={app}\PromptPocket.exe
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
AppMutex=Local\PromptPocket.SingleInstance
CloseApplications=no

[Files]
Source: "..\dist\PromptPocket-v{#AppVersion}-share\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; Flags: unchecked

[Icons]
Name: "{group}\PromptPocket"; Filename: "{app}\PromptPocket.exe"; WorkingDir: "{app}"
Name: "{group}\卸载 PromptPocket"; Filename: "{uninstallexe}"
Name: "{autodesktop}\PromptPocket"; Filename: "{app}\PromptPocket.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  RegisteredCommand: String;
  InstalledCommand: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    InstalledCommand := '"' + ExpandConstant('{app}\PromptPocket.exe') + '" --startup';
    if RegQueryStringValue(HKEY_CURRENT_USER,
      'Software\Microsoft\Windows\CurrentVersion\Run',
      'PromptPocket', RegisteredCommand) then
    begin
      if Lowercase(RegisteredCommand) = Lowercase(InstalledCommand) then
        RegDeleteValue(HKEY_CURRENT_USER,
          'Software\Microsoft\Windows\CurrentVersion\Run', 'PromptPocket');
    end;
  end;
end;
