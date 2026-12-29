[Setup]
AppId=NetSecForge2
AppName=NetSec Forge
AppVersion=2.0.0-preview.1
AppPublisher=GLORY-2016
AppPublisherURL=https://github.com/GLORY-2016/NetSec-Forge
DefaultDirName={localappdata}\Programs\NetSec Forge
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=NetSecForge-Setup
SetupIconFile=..\assets\logo.ico
UninstallDisplayIcon={app}\NetSecForge.exe
WizardStyle=modern
Compression=zip
[Files]
Source: "..\dist\NetSecForge.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\NOTICE.md"; DestDir: "{app}"
Source: "..\LICENSE"; DestDir: "{app}"
[Icons]
Name: "{userprograms}\NetSec Forge"; Filename: "{app}\NetSecForge.exe"
