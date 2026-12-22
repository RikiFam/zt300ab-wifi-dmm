#ifndef Payload
  #error Payload must point to a clean portable directory
#endif
#ifndef Output
  #error Output must point to the release directory
#endif
[Setup]
AppId={{712B3826-62C0-4233-A481-165D19268172}
AppName=ZT300AB Wi-Fi DMM
AppVersion=0.2.0
AppPublisher=RikiFam
AppPublisherURL=https://github.com/RikiFam/zt300ab-wifi-dmm
AppSupportURL=https://github.com/RikiFam/zt300ab-wifi-dmm/issues
DefaultDirName={localappdata}\Programs\ZT300AB-WifiDMM
DefaultGroupName=ZT300AB Wi-Fi DMM
PrivilegesRequired=lowest
MinVersion=10.0.17763
OutputDir={#Output}
OutputBaseFilename=ZT300AB-WiFi-DMM-0.2.0-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\BluetoothDMM.exe
CloseApplications=yes
RestartApplications=no
LicenseFile={#Payload}\LICENSE
[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"
[Tasks]
Name: desktopicon; Description: "Создать ярлык на рабочем столе"; Flags: unchecked
[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
[Icons]
Name: "{group}\Мультиметр"; Filename: "{app}\BluetoothDMM.exe"; WorkingDir: "{app}"
Name: "{group}\Инструкция"; Filename: "{app}\START-HERE.txt"
Name: "{autodesktop}\Мультиметр"; Filename: "{app}\BluetoothDMM.exe"; WorkingDir: "{app}"; Tasks: desktopicon
[Run]
Filename: "{app}\BluetoothDMM.exe"; Description: "Открыть мультиметр"; Flags: nowait postinstall skipifsilent
[Code]
function InitializeSetup(): Boolean;
var
  ReleaseValue: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', ReleaseValue)
    and (ReleaseValue >= 461808);
  if not Result then
    MsgBox('Требуется .NET Framework 4.7.2 или новее. Установите его с сайта Microsoft и повторите запуск.', mbError, MB_OK);
end;
