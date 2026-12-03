Unicode true
SetCompressor zlib
!include "MUI2.nsh"

!ifndef PACKAGE_DIR
  !error "Set /DPACKAGE_DIR to the dotnet publish win-x64 directory."
!endif
!ifndef OUTPUT
  !error "Set /DOUTPUT to the installer .exe path."
!endif
!ifndef VERSION
  !error "Set /DVERSION to the release version."
!endif
!ifndef PRODUCT_ID
  !define PRODUCT_ID "EkranKalem"
!endif
!ifndef PRODUCT_NAME
  !define PRODUCT_NAME "EkranKalem"
!endif
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${PRODUCT_ID}"

Name "${PRODUCT_NAME} ${VERSION}"
OutFile "${OUTPUT}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "${PRODUCT_NAME}"
VIAddVersionKey "FileDescription" "${PRODUCT_NAME} kurulumu"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "EkranKalem"
InstallDir "$LOCALAPPDATA\Programs\${PRODUCT_ID}"
InstallDirRegKey HKCU "${UNINSTALL_KEY}" "InstallLocation"
RequestExecutionLevel user
ShowInstDetails show
ShowUninstDetails show
!define MUI_ICON "..\windows\ControlPanel\Assets\EkranKalem.ico"
!define MUI_UNICON "..\windows\ControlPanel\Assets\EkranKalem.ico"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Turkish"

Function CheckDestination
  ; The install directory may not exist yet; GetFullPathName can fail on a clean profile.
  StrCmp "$INSTDIR" "$LOCALAPPDATA\Programs\${PRODUCT_ID}" 0 unsafe

  ReadRegStr $0 HKCU "${UNINSTALL_KEY}" "InstallLocation"
  StrCmp $0 "" checkContents
  StrCmp $0 "$INSTDIR" checkContents mismatch

checkContents:
  IfFileExists "$INSTDIR" 0 checkWritable
  IfFileExists "$INSTDIR\*.*" 0 checkWritable
  IfFileExists "$INSTDIR\${PRODUCT_ID}.install" checkWritable foreignDirectory

checkWritable:
  IfFileExists "$SMPROGRAMS\${PRODUCT_NAME}.lnk" 0 checkFiles
  IfFileExists "$INSTDIR\${PRODUCT_ID}.install" checkFiles shortcutCollision
checkFiles:
  CreateDirectory "$INSTDIR"
  ClearErrors
  GetTempFileName $0 "$INSTDIR"
  IfErrors notWritable
  Delete "$0"

  ; An open image or a read-only release file must stop the upgrade before File replaces the EXE.
  FindFirst $1 $2 "$INSTDIR\*.*"
  IfErrors done
checkExisting:
  IfFileExists "$INSTDIR\$2\*.*" nextExisting 0
  ClearErrors
  FileOpen $0 "$INSTDIR\$2" a
  IfErrors lockedExisting
  FileClose $0
nextExisting:
  FindNext $1 $2
  IfErrors closeExisting checkExisting
closeExisting:
  FindClose $1
done:
  Return

lockedExisting:
  FindClose $1
  MessageBox MB_ICONSTOP "Kurulu sürüm açık veya dosyaları yazılamıyor. EkranKalem'i kapatıp yeniden dene: $2" /SD IDOK
  SetErrorLevel 11
  Quit
notWritable:
  MessageBox MB_ICONSTOP "Kurulum klasörüne yazılamıyor: $INSTDIR" /SD IDOK
  SetErrorLevel 12
  Quit
foreignDirectory:
  MessageBox MB_ICONSTOP "Klasör başka dosyalar içeriyor; boş bir kurulum klasörü seç." /SD IDOK
  SetErrorLevel 13
  Quit
shortcutCollision:
  MessageBox MB_ICONSTOP "Var olan Başlat menüsü kısayolu korunuyor; önce ad çakışmasını gider." /SD IDOK
  SetErrorLevel 14
  Quit
mismatch:
  MessageBox MB_ICONSTOP "Bu kurulum kimliği başka bir klasöre kayıtlı; önce o sürümü kaldır." /SD IDOK
  SetErrorLevel 15
  Quit
unsafe:
  MessageBox MB_ICONSTOP "Yalnızca standart kullanıcı kurulum klasörü kullanılabilir." /SD IDOK
  SetErrorLevel 16
  Quit
FunctionEnd

Section "EkranKalem" Core
  SectionIn RO
  Call CheckDestination
  SetOutPath "$INSTDIR"
  File "${PACKAGE_DIR}\EkranKalem.exe"
  File "${PACKAGE_DIR}\EkranKalem.dll"
  File "${PACKAGE_DIR}\EkranKalem.deps.json"
  File "${PACKAGE_DIR}\EkranKalem.runtimeconfig.json"
  File "${PACKAGE_DIR}\StreamHost.dll"
  File "${PACKAGE_DIR}\AnnotationInk.dll"
  File /oname=LICENSE.txt "..\LICENSE"
  File /oname=THIRD-PARTY.md "..\licenses\THIRD-PARTY.md"
  File /oname=NSIS-LICENSE.txt "..\licenses\COPYING"
  FileOpen $0 "$INSTDIR\${PRODUCT_ID}.install" w
  FileWrite $0 "${VERSION}"
  FileClose $0
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  CreateShortCut "$SMPROGRAMS\${PRODUCT_NAME}.lnk" "$INSTDIR\EkranKalem.exe" "" "$INSTDIR\EkranKalem.exe"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "${PRODUCT_NAME}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher" "EkranKalem"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\EkranKalem.exe"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" "$\"$INSTDIR\Uninstall.exe$\""
  WriteRegStr HKCU "${UNINSTALL_KEY}" "QuietUninstallString" "$\"$INSTDIR\Uninstall.exe$\" /S"
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
SectionEnd

Section /o "Masaüstü kısayolu" DesktopShortcut
  IfFileExists "$DESKTOP\${PRODUCT_NAME}.lnk" 0 makeDesktopShortcut
    DetailPrint "Var olan masaüstü kısayolu korundu."
    Goto desktopDone
makeDesktopShortcut:
  CreateShortCut "$DESKTOP\${PRODUCT_NAME}.lnk" "$INSTDIR\EkranKalem.exe" "" "$INSTDIR\EkranKalem.exe"
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "DesktopShortcut" 1
desktopDone:
SectionEnd

Function un.onInit
  StrCmp "$INSTDIR" "$LOCALAPPDATA\Programs\${PRODUCT_ID}" 0 invalidUninstall
  ReadRegStr $0 HKCU "${UNINSTALL_KEY}" "InstallLocation"
  StrCmp $0 "$INSTDIR" 0 invalidUninstall
  IfFileExists "$INSTDIR\${PRODUCT_ID}.install" validUninstall invalidUninstall
validUninstall:
  Return
invalidUninstall:
  MessageBox MB_ICONSTOP "Kurulum konumu doğrulanamadı; hiçbir dosya kaldırılmadı." /SD IDOK
  Abort
FunctionEnd

Section "Uninstall"
  ; Delete the installed files, not arbitrary files later saved beside the program.
  SetOutPath "$TEMP"
  ClearErrors
  Delete "$INSTDIR\EkranKalem.exe"
  Delete "$INSTDIR\EkranKalem.dll"
  Delete "$INSTDIR\EkranKalem.deps.json"
  Delete "$INSTDIR\EkranKalem.runtimeconfig.json"
  Delete "$INSTDIR\StreamHost.dll"
  Delete "$INSTDIR\AnnotationInk.dll"
  Delete "$INSTDIR\LICENSE.txt"
  Delete "$INSTDIR\THIRD-PARTY.md"
  Delete "$INSTDIR\NSIS-LICENSE.txt"
  IfErrors uninstallFailed
  Delete "$INSTDIR\${PRODUCT_ID}.install"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  ReadRegDWORD $0 HKCU "${UNINSTALL_KEY}" "DesktopShortcut"
  StrCmp $0 1 0 +2
    Delete "$DESKTOP\${PRODUCT_NAME}.lnk"
  Delete "$SMPROGRAMS\${PRODUCT_NAME}.lnk"
  DeleteRegKey HKCU "${UNINSTALL_KEY}"
  Goto uninstallDone
uninstallFailed:
  MessageBox MB_ICONSTOP "Kurulum dosyaları kaldırılamadı; EkranKalem'i kapatıp yeniden dene." /SD IDOK
  Abort
uninstallDone:
SectionEnd
