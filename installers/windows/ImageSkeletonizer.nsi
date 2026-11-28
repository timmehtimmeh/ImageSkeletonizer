; Windows installer for ImageSkeletonizer (NSIS 3).
;
; Installs for the current user only: no administrator rights, files go to %LOCALAPPDATA%\Programs\ImageSkeletonizer,
; shortcuts to the user's Start menu (and optionally the desktop), and the uninstaller is listed in
; Settings > Apps. Built by installers/build-installers.sh, which passes:
;   /DVERSION=1.2.3  /DSRCEXE=path\to\ImageSkeletonizer.exe  /DOUTFILE=path\to\Setup.exe

Unicode true
!include "MUI2.nsh"
!include "FileFunc.nsh"
!include "LogicLib.nsh"
!include "Sections.nsh"

!ifndef VERSION
  !error "Pass /DVERSION=x.y.z"
!endif
!ifndef SRCEXE
  !error "Pass /DSRCEXE=path to the published ImageSkeletonizer.exe"
!endif
!ifndef OUTFILE
  !define OUTFILE "ImageSkeletonizer-${VERSION}-Setup.exe"
!endif

!define APPNAME "ImageSkeletonizer"
!define DISPLAYNAME "Image Skeletonizer"
!define PUBLISHER "timmehtimmeh"
!define URL "https://github.com/timmehtimmeh/ImageSkeletonizer"
!define EXE "ImageSkeletonizer.exe"
!define UNINSTKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APPNAME}"

Name "${DISPLAYNAME}"
OutFile "${OUTFILE}"
InstallDir "$LOCALAPPDATA\Programs\${APPNAME}"
InstallDirRegKey HKCU "${UNINSTKEY}" "InstallLocation"
RequestExecutionLevel user
SetCompressor /SOLID lzma
BrandingText "${DISPLAYNAME} ${VERSION}"

VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "${DISPLAYNAME}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "FileDescription" "${DISPLAYNAME} installer"
VIAddVersionKey "CompanyName" "${PUBLISHER}"
VIAddVersionKey "LegalCopyright" "MIT licence, ${PUBLISHER}"

!define MUI_ICON "..\..\src\ImageSkeletonizer\Assets\icon.ico"
!define MUI_UNICON "..\..\src\ImageSkeletonizer\Assets\icon.ico"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\${EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "Start ${DISPLAYNAME}"
!define MUI_FINISHPAGE_LINK "Project page and help"
!define MUI_FINISHPAGE_LINK_LOCATION "${URL}"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "..\..\LICENSE"
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"

Section "!${DISPLAYNAME}" SecApp
  SectionIn RO
  SetOutPath "$INSTDIR"
  ; Retries with a message if the app is still running and the exe is locked.
  File "/oname=${EXE}" "${SRCEXE}"
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  CreateShortcut "$SMPROGRAMS\${DISPLAYNAME}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\${EXE}" 0

  ; Settings > Apps entry (per user).
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayName" "${DISPLAYNAME}"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTKEY}" "Publisher" "${PUBLISHER}"
  WriteRegStr HKCU "${UNINSTKEY}" "URLInfoAbout" "${URL}"
  WriteRegStr HKCU "${UNINSTKEY}" "DisplayIcon" "$INSTDIR\${EXE},0"
  WriteRegStr HKCU "${UNINSTKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNINSTKEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTKEY}" "NoRepair" 1
  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKCU "${UNINSTKEY}" "EstimatedSize" "$0"
SectionEnd

Section "Thumbnails and double-click for .isk projects" SecAssoc
  ; Registers the .isk file type, its Explorer thumbnail handler and "open with" for this user.
  ExecWait '"$INSTDIR\${EXE}" --register-file-type'
SectionEnd

Section "Desktop shortcut" SecDesktop
  CreateShortcut "$DESKTOP\${DISPLAYNAME}.lnk" "$INSTDIR\${EXE}" "" "$INSTDIR\${EXE}" 0
SectionEnd

Section "-ApplyFileTypeChoice"
  ; Unticked: tell the app not to register the file type when it starts (it does by default).
  ${IfNot} ${SectionIsSelected} ${SecAssoc}
    ExecWait '"$INSTDIR\${EXE}" --unregister-file-type'
  ${EndIf}
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecApp} "The ${DISPLAYNAME} program."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecAssoc} "Show a preview of the drawing for .isk project files in Explorer and open them in ${DISPLAYNAME} when double-clicked."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} "Put a ${DISPLAYNAME} shortcut on the desktop."
!insertmacro MUI_FUNCTION_DESCRIPTION_END

Section "Uninstall"
  ; Remove the .isk file type and thumbnail handler registration first, while the exe still exists.
  IfFileExists "$INSTDIR\${EXE}" 0 +2
    ExecWait '"$INSTDIR\${EXE}" --unregister-file-type'

  Delete "$SMPROGRAMS\${DISPLAYNAME}.lnk"
  Delete "$DESKTOP\${DISPLAYNAME}.lnk"
  Delete "$INSTDIR\${EXE}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"

  ; The extracted thumbnail handler. Explorer may still have it loaded; then it goes at the next restart.
  RMDir /r /REBOOTOK "$LOCALAPPDATA\${APPNAME}"

  DeleteRegKey HKCU "${UNINSTKEY}"
  ; Your settings (%APPDATA%\ImageSkeletonizer\settings.json) and your projects are kept.
SectionEnd
