; PdfStudio Inno Setup 6 Installer Script
; Produces a signed-ready Setup.exe supporting per-user (no UAC) and per-machine installs
; plus opt-in Windows File Associations via OpenWithProgids and Default Programs.

#ifndef MyAppVersion
  #define MyAppVersion "2.0.0"
#endif
#ifndef MyAppArch
  #define MyAppArch "x64"
#endif
#ifndef MyPublishDir
  #define MyPublishDir "..\src\PdfStudio.App\bin\Release\net10.0-windows\win-" + MyAppArch + "\publish"
#endif

#define MyAppName "PdfStudio"
#define MyAppPublisher "PdfStudio"
#define MyAppURL "https://github.com/bakihadi82-hub/Doc_Editor"
#define MyAppExeName "PdfStudio.exe"

[Setup]
AppId={{7F6A9C3B-9E2E-4D1C-9B2A-6C4E8A3D5F10}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}/releases
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
LicenseFile=..\LICENSE
OutputDir=..\artifacts\installer
OutputBaseFilename=PdfStudio-Setup-{#MyAppVersion}-win-{#MyAppArch}
SetupIconFile=..\src\PdfStudio.App\Assets\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
ChangesAssociations=yes
#if MyAppArch == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "assoc_pdf";  Description: "Associate .pdf (PDF Documents)"; GroupDescription: "File Associations (Optional):"; Flags: unchecked
Name: "assoc_docx"; Description: "Associate .docx (Word Documents)"; GroupDescription: "File Associations (Optional):"; Flags: unchecked
Name: "assoc_odt";  Description: "Associate .odt (OpenDocument Text)"; GroupDescription: "File Associations (Optional):"; Flags: unchecked
Name: "assoc_rtf";  Description: "Associate .rtf (Rich Text Format)"; GroupDescription: "File Associations (Optional):"; Flags: unchecked
Name: "assoc_xlsx"; Description: "Associate .xlsx (Excel Workbooks)"; GroupDescription: "File Associations (Optional):"; Flags: unchecked
Name: "assoc_ods";  Description: "Associate .ods (OpenDocument Spreadsheets)"; GroupDescription: "File Associations (Optional):"; Flags: unchecked
Name: "assoc_csv";  Description: "Associate .csv (Comma-Separated Values)"; GroupDescription: "File Associations (Optional):"; Flags: unchecked
Name: "assoc_md";   Description: "Associate .md (Markdown Documents)"; GroupDescription: "File Associations (Optional):"; Flags: unchecked

[Files]
Source: "{#MyPublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
; Default Programs Registration (HKA maps to HKCU for per-user, HKLM for per-machine)
Root: HKA; Subkey: "Software\{#MyAppName}\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "{#MyAppName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\{#MyAppName}\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Desktop document suite for PDF, Word, Excel, OpenDocument, Markdown, Presentations, and Images."; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "{#MyAppName}"; ValueData: "Software\{#MyAppName}\Capabilities"; Flags: uninsdeletevalue

; Application Registration (Open With)
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Applications\{#MyAppExeName}\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""

; .pdf
Root: HKA; Subkey: "Software\Classes\PdfStudio.PDF"; ValueType: string; ValueName: ""; ValueData: "PDF Document"; Flags: uninsdeletekey; Tasks: assoc_pdf
Root: HKA; Subkey: "Software\Classes\PdfStudio.PDF\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName},0"; Tasks: assoc_pdf
Root: HKA; Subkey: "Software\Classes\PdfStudio.PDF\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assoc_pdf
Root: HKA; Subkey: "Software\Classes\.pdf\OpenWithProgids"; ValueType: string; ValueName: "PdfStudio.PDF"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assoc_pdf
Root: HKA; Subkey: "Software\{#MyAppName}\Capabilities\FileAssociations"; ValueType: string; ValueName: ".pdf"; ValueData: "PdfStudio.PDF"; Flags: uninsdeletevalue; Tasks: assoc_pdf

; .docx
Root: HKA; Subkey: "Software\Classes\PdfStudio.DOCX"; ValueType: string; ValueName: ""; ValueData: "Word Document"; Flags: uninsdeletekey; Tasks: assoc_docx
Root: HKA; Subkey: "Software\Classes\PdfStudio.DOCX\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName},0"; Tasks: assoc_docx
Root: HKA; Subkey: "Software\Classes\PdfStudio.DOCX\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assoc_docx
Root: HKA; Subkey: "Software\Classes\.docx\OpenWithProgids"; ValueType: string; ValueName: "PdfStudio.DOCX"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assoc_docx
Root: HKA; Subkey: "Software\{#MyAppName}\Capabilities\FileAssociations"; ValueType: string; ValueName: ".docx"; ValueData: "PdfStudio.DOCX"; Flags: uninsdeletevalue; Tasks: assoc_docx

; .odt
Root: HKA; Subkey: "Software\Classes\PdfStudio.ODT"; ValueType: string; ValueName: ""; ValueData: "OpenDocument Text"; Flags: uninsdeletekey; Tasks: assoc_odt
Root: HKA; Subkey: "Software\Classes\PdfStudio.ODT\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName},0"; Tasks: assoc_odt
Root: HKA; Subkey: "Software\Classes\PdfStudio.ODT\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assoc_odt
Root: HKA; Subkey: "Software\Classes\.odt\OpenWithProgids"; ValueType: string; ValueName: "PdfStudio.ODT"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assoc_odt
Root: HKA; Subkey: "Software\{#MyAppName}\Capabilities\FileAssociations"; ValueType: string; ValueName: ".odt"; ValueData: "PdfStudio.ODT"; Flags: uninsdeletevalue; Tasks: assoc_odt

; .rtf
Root: HKA; Subkey: "Software\Classes\PdfStudio.RTF"; ValueType: string; ValueName: ""; ValueData: "Rich Text Document"; Flags: uninsdeletekey; Tasks: assoc_rtf
Root: HKA; Subkey: "Software\Classes\PdfStudio.RTF\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName},0"; Tasks: assoc_rtf
Root: HKA; Subkey: "Software\Classes\PdfStudio.RTF\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assoc_rtf
Root: HKA; Subkey: "Software\Classes\.rtf\OpenWithProgids"; ValueType: string; ValueName: "PdfStudio.RTF"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assoc_rtf
Root: HKA; Subkey: "Software\{#MyAppName}\Capabilities\FileAssociations"; ValueType: string; ValueName: ".rtf"; ValueData: "PdfStudio.RTF"; Flags: uninsdeletevalue; Tasks: assoc_rtf

; .xlsx
Root: HKA; Subkey: "Software\Classes\PdfStudio.XLSX"; ValueType: string; ValueName: ""; ValueData: "Excel Workbook"; Flags: uninsdeletekey; Tasks: assoc_xlsx
Root: HKA; Subkey: "Software\Classes\PdfStudio.XLSX\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName},0"; Tasks: assoc_xlsx
Root: HKA; Subkey: "Software\Classes\PdfStudio.XLSX\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assoc_xlsx
Root: HKA; Subkey: "Software\Classes\.xlsx\OpenWithProgids"; ValueType: string; ValueName: "PdfStudio.XLSX"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assoc_xlsx
Root: HKA; Subkey: "Software\{#MyAppName}\Capabilities\FileAssociations"; ValueType: string; ValueName: ".xlsx"; ValueData: "PdfStudio.XLSX"; Flags: uninsdeletevalue; Tasks: assoc_xlsx

; .ods
Root: HKA; Subkey: "Software\Classes\PdfStudio.ODS"; ValueType: string; ValueName: ""; ValueData: "OpenDocument Spreadsheet"; Flags: uninsdeletekey; Tasks: assoc_ods
Root: HKA; Subkey: "Software\Classes\PdfStudio.ODS\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName},0"; Tasks: assoc_ods
Root: HKA; Subkey: "Software\Classes\PdfStudio.ODS\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assoc_ods
Root: HKA; Subkey: "Software\Classes\.ods\OpenWithProgids"; ValueType: string; ValueName: "PdfStudio.ODS"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assoc_ods
Root: HKA; Subkey: "Software\{#MyAppName}\Capabilities\FileAssociations"; ValueType: string; ValueName: ".ods"; ValueData: "PdfStudio.ODS"; Flags: uninsdeletevalue; Tasks: assoc_ods

; .csv
Root: HKA; Subkey: "Software\Classes\PdfStudio.CSV"; ValueType: string; ValueName: ""; ValueData: "CSV Spreadsheet"; Flags: uninsdeletekey; Tasks: assoc_csv
Root: HKA; Subkey: "Software\Classes\PdfStudio.CSV\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName},0"; Tasks: assoc_csv
Root: HKA; Subkey: "Software\Classes\PdfStudio.CSV\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assoc_csv
Root: HKA; Subkey: "Software\Classes\.csv\OpenWithProgids"; ValueType: string; ValueName: "PdfStudio.CSV"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assoc_csv
Root: HKA; Subkey: "Software\{#MyAppName}\Capabilities\FileAssociations"; ValueType: string; ValueName: ".csv"; ValueData: "PdfStudio.CSV"; Flags: uninsdeletevalue; Tasks: assoc_csv

; .md
Root: HKA; Subkey: "Software\Classes\PdfStudio.MD"; ValueType: string; ValueName: ""; ValueData: "Markdown Document"; Flags: uninsdeletekey; Tasks: assoc_md
Root: HKA; Subkey: "Software\Classes\PdfStudio.MD\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\{#MyAppExeName},0"; Tasks: assoc_md
Root: HKA; Subkey: "Software\Classes\PdfStudio.MD\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\{#MyAppExeName}"" ""%1"""; Tasks: assoc_md
Root: HKA; Subkey: "Software\Classes\.md\OpenWithProgids"; ValueType: string; ValueName: "PdfStudio.MD"; ValueData: ""; Flags: uninsdeletevalue; Tasks: assoc_md
Root: HKA; Subkey: "Software\{#MyAppName}\Capabilities\FileAssociations"; ValueType: string; ValueName: ".md"; ValueData: "PdfStudio.MD"; Flags: uninsdeletevalue; Tasks: assoc_md

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent
