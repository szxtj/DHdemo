; Inno Setup script for DH
; Build with ISCC.exe. See build/scripts/build-inno-installer.ps1

; Defaults (can be overridden by ISCC /D... defines)
#ifndef MyAppName
	#define MyAppName "DH"
#endif
#ifndef MyAppVersion
	#define MyAppVersion "0.0.0"
#endif
#ifndef MyPublisher
	#define MyPublisher "DH"
#endif
#ifndef MySourceDir
	#define MySourceDir "dist\\windows"
#endif
#ifndef MyExeName
	#define MyExeName "DH.AppHost.exe"
#endif
#ifndef MyOutputDir
	#define MyOutputDir "dist"
#endif
#ifndef MyOutputBaseName
	#define MyOutputBaseName "DH-Setup"
#endif

[Setup]
AppId={{B3B56F63-0D05-4D45-8E8F-1A7C9D5E3F6E}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyPublisher}
DefaultDirName={autopf}\\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\\{#MyExeName}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
Compression=lzma2
SolidCompression=yes
OutputDir={#MyOutputDir}
OutputBaseFilename={#MyOutputBaseName}
WizardStyle=modern
ChangesEnvironment=yes

[Tasks]
Name: "desktopicon"; Description: "Create a Desktop icon"; GroupDescription: "Additional icons:"; Flags: unchecked

[Files]
Source: "{#MySourceDir}\\*"; DestDir: "{app}"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{group}\\{#MyAppName}"; Filename: "{app}\\{#MyExeName}"; WorkingDir: "{app}"
Name: "{commondesktop}\\{#MyAppName}"; Filename: "{app}\\{#MyExeName}"; Tasks: desktopicon; WorkingDir: "{app}"

[Registry]
; Optional: help runtime C++ compilation find the bundled toolchain
Root: HKCU; Subkey: "Environment"; ValueType: expandsz; ValueName: "DH_CPP_TOOLCHAIN_BIN"; ValueData: "{app}\\Toolchains\\mingw64\\bin"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\\{#MyExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent; WorkingDir: "{app}"
