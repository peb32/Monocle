; Build: dotnet publish src -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o dist/win
;        makensis /DVERSION=0.2.0 installer/windows.nsi
Unicode true
ManifestDPIAware true
!include MUI2.nsh
!ifndef VERSION
  !define VERSION 0.0.0
!endif
!define UNINSTALL "Software\Microsoft\Windows\CurrentVersion\Uninstall\Monocle"
!define RUN "Software\Microsoft\Windows\CurrentVersion\Run"

Name "Monocle"
OutFile "..\dist\Monocle-${VERSION}-windows-x64-setup.exe"
InstallDir "$LOCALAPPDATA\Programs\Monocle"
RequestExecutionLevel user
SetCompressor /SOLID lzma
BrandingText "Monocle ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "Monocle"
VIAddVersionKey "FileDescription" "Monocle setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "Copyright (c) 2026 Johnny"

!define MUI_ICON "..\src\Assets\icon.ico"
!define MUI_UNICON "..\src\Assets\icon.ico"
!define MUI_FINISHPAGE_RUN "$INSTDIR\Monocle.exe"
!define MUI_FINISHPAGE_RUN_PARAMETERS "--tray"
!define MUI_FINISHPAGE_RUN_TEXT "Start Monocle in the tray and wait for shortcuts"
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

; Running files cannot be replaced. Matching the full path leaves other programs with this name alone.
; sysnative: 32-bit PowerShell cannot read the path of a 64-bit process.
!macro StopApp
  nsExec::Exec `"$WINDIR\sysnative\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -Command "Get-Process Monocle -ErrorAction SilentlyContinue | Where-Object Path -eq '$INSTDIR\Monocle.exe' | Stop-Process -Force"`
  Pop $0
  Sleep 500
!macroend

Section "Monocle" Main
  SectionIn RO
  !insertmacro StopApp
  SetOutPath "$INSTDIR"
  File /x *.pdb "..\dist\win\*"
  File "..\LICENSE"
  File "..\THIRD-PARTY-NOTICES.txt"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\Monocle.lnk" "$INSTDIR\Monocle.exe"
  WriteRegStr HKCU "${UNINSTALL}" "DisplayName" "Monocle"
  WriteRegStr HKCU "${UNINSTALL}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTALL}" "DisplayIcon" "$INSTDIR\Monocle.exe"
  WriteRegStr HKCU "${UNINSTALL}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "${UNINSTALL}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL}" "NoRepair" 1
SectionEnd

Section "Start at login" Login
  WriteRegStr HKCU "${RUN}" "Monocle" '"$INSTDIR\Monocle.exe" --tray'
SectionEnd

Section "Uninstall"
  !insertmacro StopApp
  Delete "$INSTDIR\Monocle.exe"
  Delete "$INSTDIR\*.dll"
  Delete "$INSTDIR\LICENSE"
  Delete "$INSTDIR\THIRD-PARTY-NOTICES.txt"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  Delete "$SMPROGRAMS\Monocle.lnk"
  DeleteRegKey HKCU "${UNINSTALL}"
  DeleteRegValue HKCU "${RUN}" "Monocle"
SectionEnd
