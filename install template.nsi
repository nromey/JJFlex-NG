; based on example2.nsi
;
; This script is based on example1.nsi, but it remember the directory, 
; has uninstall support and (optionally) installs start menu shortcuts.
;
; It will install JJFlexRadio.nsi into a directory that the user selects,
;
; TOKENS substituted by install.bat:
;   MYPGM        package identity — "JJFlexRadio". Drives the install directory,
;                the registry keys, and the shortcut names. Deliberately NOT the
;                executable name: keeping it stable is what makes an upgrade land
;                on top of an existing 4.x install instead of beside it.
;   MYEXE        executable base name — "jjflexible" (so "$INSTDIR\MYEXE.exe").
;   MYVER        4-part version
;   MYOUTDIR     build output directory to package
;
; 64-bit only (#1260): the default directory is always $PROGRAMFILES64, and
; .onInit refuses to run on 32-bit Windows before anything is shown.

;--------------------------------

; The name of the installer
Name "MYPGM"
; The file to write (version appended via MYVER)
OutFile "Setup MYPGM_MYVER.exe"

; The default installation directory (64-bit Program Files)
InstallDir "$PROGRAMFILES64\MYPGM"

; Registry key to check for directory (so if you install again, it will 
; overwrite the old one automatically)
InstallDirRegKey HKLM "Software\NSIS_MYPGM" "Install_Dir"

; Request application privileges for Windows Vista
RequestExecutionLevel admin

; LZMA solid compression - compresses all files as one stream for best size
SetCompressor /SOLID lzma
SetCompressorDictSize 64


; Version information for the installer bundle
VIProductVersion "MYVER"
VIFileVersion "MYVER"
VIAddVersionKey /LANG=1033 "ProductVersion" "MYVER"
VIAddVersionKey /LANG=1033 "FileVersion" "MYVER"
VIAddVersionKey /LANG=1033 "ProductName" "JJ Flexible Radio Access"
VIAddVersionKey /LANG=1033 "FileDescription" "JJ Flexible Radio Access installer"


; RunningX64 comes from NSIS's own x64.nsh.
!include "x64.nsh"

; Get a welcome message
Function .onInit
; Refuse 32-bit Windows first, plainly, before the welcome: JJ Flexible ships
; 64-bit only from 4.3 (#1260). /SD IDOK lets a silent install end the same way.
${IfNot} ${RunningX64}
  MessageBox MB_OK|MB_ICONSTOP "WORDING PLACEHOLDER: say that this version of JJ Flexible Radio Access needs 64-bit Windows 10 or 11 and cannot be installed on this 32-bit Windows, name the last version that had a 32-bit installer and where to get it, and say that nothing was installed." /SD IDOK
  Abort
${EndIf}
MessageBox MB_OK "\
Welcome to JJ Flexible Radio Access, an amateur radio monitoring/control program by Jim Shaffer, KE5AL (SK) and Noel Romey K5NER.$\r\
With assistance from Anthropic's Claude and ChatGPT's Codex.$\r\
JJ Flexible Radio Access is designed with blind users in mind, but anyone is encouraged to try it out.$\r\r\
The application works well with braille displays, but speech output continues to improve. Stay tuned!$\r\
JJ Flex Radio would not exist without the hard work of Jim Shaffer. JJ buddy, we miss you.$\r\
JJ Flex Radio lives on! RIP my friend."
FunctionEnd

;--------------------------------

; Pages

Page components
Page directory
Page instfiles

UninstPage uninstConfirm
UninstPage instfiles

;--------------------------------

; The stuff to install
Section "MYPGM (required)"

  SectionIn RO

  ; install for all users.
  SetShellVarContext all  
  
  ; Set output path to the installation directory.
  SetOutPath $INSTDIR
  
  ; Put files there - recurse all built outputs.
  ; *.xml is compiler-generated API documentation (JJLogIO.xml, JJTrace.xml)
  ; that had been shipping since the .NET 10 migration: install.bat's old
  ; pre-package sweep deleted them from bin\release\, a path that no longer
  ; exists. Excluded here instead — the app reads no .xml from its install
  ; directory (its config XMLs live in AppData).
  ; DeepFilterNet3 (deepfilter.*, DeepFilterNet3_onnx.tar.gz) and NR4
  ; (specbleach.*) ship now: the noise surface offers them (Sprint 49 Track E,
  ; the plan's "remove the release-installer exclusions for DeepFilterNet3
  ; and NR4 when this merges"). The WDSP helper (jjflex-wdsp-helper.*) and
  ; its FFTW (libfftw3*.dll) stay held out of the release installer until
  ; the public repository holds the exact source of the shipped helper; they
  ; remain in the build tree for debug builds and the offline bench.
  File /r /x "*.pdb" /x "*.xml" /x "runPgm.bat" /x "jjflex-wdsp-helper.*" /x "libfftw3*.dll" "MYOUTDIR\*.*"

  ; Include changelog
  File "docs\CHANGELOG.md"

  ; --- Upgrade cleanup: retire the pre-rename executable -------------------
  ; Up to 4.x the app shipped as JJFlexRadio.exe. deleteList.txt is generated
  ; from the NEW publish output, so nothing else removes the old file set —
  ; an upgraded machine would keep a launchable stale exe sitting next to the
  ; new one. Delete the old exe and its paired runtime files explicitly.
  ; NOTE: JJFlexRadio.chm is NOT in this list. The help file keeps its name
  ; (HelpLauncher.cs looks it up literally) and is still shipped.
  Delete "$INSTDIR\JJFlexRadio.exe"
  Delete "$INSTDIR\JJFlexRadio.dll"
  Delete "$INSTDIR\JJFlexRadio.pdb"
  Delete "$INSTDIR\JJFlexRadio.deps.json"
  Delete "$INSTDIR\JJFlexRadio.runtimeconfig.json"
  Delete "$INSTDIR\JJFlexRadio.dll.config"
  Delete "$INSTDIR\JJFlexRadio.xml"

  ; Retire the API-doc XMLs earlier installers shipped (see the File /r note
  ; above) — the new install no longer carries them, so without this an
  ; upgraded machine keeps stale copies forever.
  Delete "$INSTDIR\JJLogIO.xml"
  Delete "$INSTDIR\JJTrace.xml"

  ; Old shortcuts point at the exe we just deleted. Remove them here rather
  ; than only in the shortcut sections below — those are optional components,
  ; and a user who unticks them on upgrade would otherwise be left with Start
  ; Menu and desktop shortcuts that launch nothing. The sections re-create
  ; them immediately after if selected.
  Delete "$SMPROGRAMS\MYPGM.lnk"
  Delete "$DESKTOP\MYPGM.lnk"

  ; Write the installation path into the registry
  WriteRegStr HKLM "SOFTWARE\MYPGM" "Install_Dir" "$INSTDIR"
  
  ; Write the uninstall keys for Windows
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\MYPGM" "DisplayName" "JJ Flexible Radio Access"
  WriteRegStr HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\MYPGM" "UninstallString" '"$INSTDIR\uninstall.exe"'
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\MYPGM" "NoModify" 1
  WriteRegDWORD HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\MYPGM" "NoRepair" 1
  WriteUninstaller "$INSTDIR\uninstall.exe"
  
SectionEnd

; Optional section (can be disabled by the user)
Section "Start Menu Shortcuts"

  ; install for all users.
  SetShellVarContext all  
  
  ; working dirrectory
  SetOutPath $INSTDIR
  
  CreateShortcut "$SMPROGRAMS\MYPGM.lnk" "$INSTDIR\MYEXE.exe" ""
  
SectionEnd

; Optional section (can be disabled by the user)
Section "Desktop Shortcuts"

  ; install for all users.
  SetShellVarContext all  
  
  ; working dirrectory
  SetOutPath $INSTDIR
  
  CreateShortcut "$DESKTOP\MYPGM.lnk" "$INSTDIR\MYEXE.exe" ""
  
SectionEnd
;--------------------------------

; Uninstaller

Section "Uninstall"

  ; uninstall for all users.
  SetShellVarContext all  
  
  ; Remove registry keys
  DeleteRegKey HKLM "Software\Microsoft\Windows\CurrentVersion\Uninstall\MYPGM"
  DeleteRegKey HKLM "SOFTWARE\MYPGM"

  ; Remove files and subdirectories.
  ; Sprint 29 Track J: deleteList.txt now carries Delete lines for every file
  ; (recursive walk) and RMDir /r lines for every top-level subdir of the
  ; install (runtimes, help, Resources, satellite-resource dirs cs/de/es/...
  ; introduced by the self-contained .NET 10 publish). Generated by
  ; install.bat at build time so any new subdir the publish drops gets cleaned
  ; up automatically.
!include "deleteList.txt"
  Delete "$INSTDIR\uninstall.exe"

  ; Pre-rename leftovers, in case this install dir was upgraded from a 4.x
  ; JJFlexRadio.exe build before the install-time cleanup above existed.
  Delete "$INSTDIR\JJFlexRadio.exe"
  Delete "$INSTDIR\JJFlexRadio.dll"
  Delete "$INSTDIR\JJFlexRadio.pdb"
  Delete "$INSTDIR\JJFlexRadio.deps.json"
  Delete "$INSTDIR\JJFlexRadio.runtimeconfig.json"
  Delete "$INSTDIR\JJFlexRadio.dll.config"
  Delete "$INSTDIR\JJFlexRadio.xml"

  ; Remove shortcuts, if any
  Delete "$SMPROGRAMS\MYPGM.lnk"
  Delete "$DESKTOP\MYPGM.lnk"

  ; Final cleanup of the install root (only succeeds if empty — by design,
  ; so any user-added files in the install dir are not silently destroyed).
  RMDir "$INSTDIR"

SectionEnd
