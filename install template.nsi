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
;
; WINDOWS ON ARM: the same 64-bit build, run by Windows' own emulation. Windows
; 11 on ARM is let through; Windows 10 on ARM runs 32-bit programs only
; (learn.microsoft.com/windows/arm/apps-on-arm-x86-emulation) and is refused.
; Both answers need x64.nsh from NSIS 3.04 or later: it asks IsWow64Process2,
; where the call older versions used says "not 64-bit" on ARM. An older makensis
; is refused at compile time below, so it cannot quietly turn ARM away.

;--------------------------------

; The name of the installer
Name "MYPGM"
; The file to write (version appended via MYVER)
OutFile "Setup MYPGM_MYVER.exe"

; The default installation directory (64-bit Program Files)
InstallDir "$PROGRAMFILES64\MYPGM"

; There is deliberately no InstallDirRegKey. It named a key nothing ever wrote
; (Software\NSIS_MYPGM) until 4.3, so no installer ever found the copy already
; there (#1506). Naming the right key would have put 4.3 into Program Files (x86)
; over an old 32-bit copy, so .onInit reads it and decides. The key is
; SOFTWARE\MYPGM in the 32-bit view: every installer we shipped, for 32-bit and
; 64-bit alike, is itself a 32-bit program, and so is this one.

; Request application privileges for Windows Vista
RequestExecutionLevel admin

; A file that is open cannot be skipped. With skipping allowed, which is NSIS's
; default, a silent install steps over every locked file and ends as a mix of two
; versions (NSIS's own Examples\silent.nsi shows it). Off, it stops instead.
AllowSkipFiles off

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


; RunningX64 and IsNativeARM64 come from NSIS's own x64.nsh.
!include "x64.nsh"
!include "WinVer.nsh"
!include "FileFunc.nsh"
!ifndef IsNativeARM64
  !error "NSIS 3.04 or later is needed: this one's x64.nsh cannot recognise Windows on ARM."
!endif

; Set when an old 32-bit copy is on this computer, when removing one has begun,
; and why removing it failed.
Var OldCopyFound
Var OldCopyBegun
Var OldCopyProblem

; Two bytes of an open file, low byte first. At the end of the file it sets the
; error flag.
!macro ReadWord HANDLE OUT TEMP
  FileReadByte ${HANDLE} ${OUT}
  FileReadByte ${HANDLE} ${TEMP}
  IntOp ${TEMP} ${TEMP} * 256
  IntOp ${OUT} ${OUT} + ${TEMP}
!macroend

; What one program file was built for: push its path, call, pop "32" or "64", ""
; when there is no such file, or "?" when it cannot be told. "?" is a file that
; cannot be read, is cut short, is not a Windows program, or is for some other
; machine. Read from the file's own PE header, never from a name.
Function ExeKind
  Exch $0
  Push $1
  Push $2
  Push $3
  Push $4
  Push $5
  Push $6
  Push $7
  Push $8
  StrCpy $8 ""
  ${If} ${FileExists} $0
    StrCpy $8 "?"
    ClearErrors
    FileOpen $1 $0 r
    ${IfNot} ${Errors}
      !insertmacro ReadWord $1 $2 $7      ; "MZ"
      FileSeek $1 60
      !insertmacro ReadWord $1 $3 $7      ; where the PE header is,
      !insertmacro ReadWord $1 $4 $7      ; and the high half of that, always 0
      FileSeek $1 $3
      !insertmacro ReadWord $1 $5 $7      ; "PE"
      !insertmacro ReadWord $1 $6 $7      ; two zero bytes
      !insertmacro ReadWord $1 $3 $7      ; the machine
      FileClose $1
      ${IfNot} ${Errors}
      ${AndIf} $2 = 0x5A4D
      ${AndIf} $4 = 0
      ${AndIf} $5 = 0x4550
      ${AndIf} $6 = 0
        ${If} $3 = 0x014C
          StrCpy $8 "32"
        ${ElseIf} $3 = 0x8664
        ${OrIf} $3 = 0xAA64
          StrCpy $8 "64"
        ${EndIf}
      ${EndIf}
    ${EndIf}
  ${EndIf}
  StrCpy $0 $8
  Pop $8
  Pop $7
  Pop $6
  Pop $5
  Pop $4
  Pop $3
  Pop $2
  Pop $1
  Exch $0
FunctionEnd

; What kind of JJ Flexible is in a folder: push the folder, call, pop "32", "64",
; "" (none) or "?" (cannot tell). jjflexible.exe is the name since 4.2,
; JJFlexRadio.exe the one before; a folder where the two disagree is "?".
Function CopyKind
  Exch $0
  Push $1
  Push "$0\MYEXE.exe"
  Call ExeKind
  Pop $1
  Push "$0\JJFlexRadio.exe"
  Call ExeKind
  Pop $0
  ${If} $0 == ""
    StrCpy $0 $1
  ${ElseIf} $1 != ""
  ${AndIf} $1 != $0
    StrCpy $0 "?"
  ${EndIf}
  Pop $1
  Exch $0
FunctionEnd

; Push a folder as the registry or the operator gave it, call, pop it in one
; canonical form, or "" when it is not a folder that exists on a drive or a
; share. Quotes and wildcards are refused outright: Windows would match them
; against other names.
Function CleanFolder
  Exch $0
  Push $1
  Push $2
  ${Do}
    StrCpy $1 $0 1 -1
    ${If} $1 != "\"
      ${ExitDo}
    ${EndIf}
    StrCpy $0 $0 -1
  ${Loop}
  StrCpy $1 $0 2 1
  StrCpy $2 $0 2
  ${If} $1 != ":\"
  ${AndIf} $2 != "\\"
    StrCpy $0 ""
  ${EndIf}
  StrCpy $2 0
  ${Do}
    StrCpy $1 $0 1 $2
    ${If} $1 == ""
      ${ExitDo}
    ${EndIf}
    ${If} $1 == '"'
    ${OrIf} $1 == "*"
    ${OrIf} $1 == "?"
    ${OrIf} $1 == "<"
    ${OrIf} $1 == ">"
    ${OrIf} $1 == "|"
      StrCpy $0 ""
      ${ExitDo}
    ${EndIf}
    IntOp $2 $2 + 1
  ${Loop}
  ${If} $0 != ""
    ; Resolves "..", and leaves "" when there is no such folder.
    GetFullPathName $0 $0
  ${EndIf}
  Pop $2
  Pop $1
  Exch $0
FunctionEnd

; Push a clean folder, call, pop "1" when its last part is exactly the package
; name and it is a real folder on a drive of this computer: not a network path,
; and neither it nor its runtimes folder a junction or other link, because then
; the files in it are really in some other folder. Nothing is ever removed from
; any folder that is not ours: one that somebody else's files share could hold a
; Newtonsoft.Json.dll of their own. NSIS's folder picker
; adds the package name to what the operator picks, so nearly every custom folder
; still qualifies.
Function IsOurFolder
  Exch $0
  Push $1
  StrLen $1 "\MYPGM"
  IntOp $1 0 - $1
  StrCpy $1 $0 "" $1
  Push $2
  Push $3
  StrCpy $2 $0 2
  ${GetFileAttributes} "$0" "REPARSE_POINT" $3
  ${If} $1 == "\MYPGM"
  ${AndIf} $2 != "\\"
  ${AndIf} $3 == "0"
    ; "" here is no runtimes folder at all, which is fine.
    ${GetFileAttributes} "$0\runtimes" "REPARSE_POINT" $3
    ${If} $3 == "1"
      StrCpy $0 ""
    ${Else}
      StrCpy $0 "1"
    ${EndIf}
  ${Else}
    StrCpy $0 ""
  ${EndIf}
  Pop $3
  Pop $2
  Pop $1
  Exch $0
FunctionEnd

; Push a folder, call, pop "1" when a JJ Flexible program file in it is open (it
; cannot be opened for writing), else "". A silent install waits up to 60 seconds
; first: our own updater starts this installer while JJ Flexible is still closing
; its radio connection and its trace. Changes nothing.
!macro ProbeOpen FILE
  ${If} ${FileExists} "${FILE}"
    ClearErrors
    FileOpen $R3 "${FILE}" a
    ${If} ${Errors}
      StrCpy $R2 "1"
    ${Else}
      FileClose $R3
    ${EndIf}
  ${EndIf}
!macroend
Function StillOpen
  Exch $R0
  Push $R1
  Push $R2
  Push $R3
  StrCpy $R1 0
  ${Do}
    StrCpy $R2 ""
    !insertmacro ProbeOpen "$R0\MYEXE.exe"
    !insertmacro ProbeOpen "$R0\JJFlexRadio.exe"
    !insertmacro ProbeOpen "$R0\runtimes\win-x64\native\jjflex-wdsp-helper.exe"
    ${If} $R2 == ""
    ${OrIfNot} ${Silent}
    ${OrIf} $R1 >= 120
      ${ExitDo}
    ${EndIf}
    Sleep 500
    IntOp $R1 $R1 + 1
  ${Loop}
  StrCpy $R0 $R2
  Pop $R3
  Pop $R2
  Pop $R1
  Exch $R0
FunctionEnd

; Call FUNC with every folder an old 32-bit copy can be in: the one the registry
; names, then the two our 32-bit installers used by default (jjshaffer until
; 4.1.14). The registry remembers only the last install, so a 32-bit copy older
; than a 64-bit one is found by its folder.
!macro EachOldFolder FUNC
  ReadRegStr $R9 HKLM "SOFTWARE\MYPGM" "Install_Dir"
  ${If} $R9 != ""
  ${AndIf} $R9 != "$PROGRAMFILES32\MYPGM"
  ${AndIf} $R9 != "$PROGRAMFILES32\jjshaffer\MYPGM"
    Push $R9
    Call ${FUNC}
  ${EndIf}
  Push "$PROGRAMFILES32\MYPGM"
  Call ${FUNC}
  Push "$PROGRAMFILES32\jjshaffer\MYPGM"
  Call ${FUNC}
!macroend

; Before the operator chooses anything: remember a 32-bit copy the section will
; remove, and say so now about one it will leave alone.
Function NoteOldCopy
  Call CleanFolder
  Exch $0
  Push $1
  Push $2
  ${If} $0 != ""
    Push $0
    Call CopyKind
    Pop $1
    Push $0
    Call IsOurFolder
    Pop $2
    ${If} $1 == "32"
    ${AndIf} $2 == "1"
      StrCpy $OldCopyFound "1"
    ${ElseIf} $1 == "32"
    ${OrIf} $1 == "?"
      ; Not when it is where this version goes anyway, such as a damaged copy
      ; being repaired.
      ${If} $0 != $INSTDIR
        MessageBox MB_OK|MB_ICONINFORMATION "WORDING PLACEHOLDER: say that there is an older JJ Flexible in the folder below that this installer will not remove, because the folder is not named MYPGM, is a link to another folder, is on the network, or holds a program file that cannot be read; that this version is installed in its own folder; and that the operator can delete the old JJ Flexible's own files by hand (never the whole folder when others' files are in it), but must not run the uninstaller in it, because that also removes the new version's shortcuts and its entry in Windows' list of installed apps.$\r$\n$\r$\n$0" /SD IDOK
      ${EndIf}
    ${EndIf}
  ${EndIf}
  Pop $2
  Pop $1
  Pop $0
FunctionEnd

; Remove the 32-bit copy in the folder on the stack; do nothing when there is
; none, when it cannot be told, or when the folder is not ours by name (#1506,
; ruled 2026-12-24). Its own uninstaller first, silently. "_?=" keeps an NSIS
; uninstaller from copying itself away and returning at once, and also makes it
; leave itself and its folder behind. Then the files by name, because most of
; those uninstallers leave the program itself (the .nsh says why). It must finish
; before the section writes anything: the old uninstaller deletes the shortcuts
; and the uninstall entry both versions share.
;
; This installer never deletes a folder with what is in it. The old uninstallers
; do, for "runtimes" (4.1.15 and later) and, in development builds after them,
; "help" and "Resources". That is accepted inside a folder that is ours by name:
; those subfolders are ours too.
;
; Whose uninstall.exe it is, is not checked: it is the program Windows' own list
; of installed apps would run, as administrator, in a folder that is ours.
;
; Once removal has begun, a missing or unreadable program no longer means "nothing
; here": trying again finishes the job, with the uninstaller if it is still there
; and then the files by name. It has succeeded when the old program is gone.
;
; None of the uninstallers we shipped for this package name touches AppData.
Function RemoveOldCopy
  Call CleanFolder
  Exch $R0
  Push $R1
  Push $R2
  StrCmp $R0 "" done
  Push $R0
  Call IsOurFolder
  Pop $R1
  StrCmp $R1 "1" 0 done
  StrCpy $OldCopyBegun ""
  again:
  StrCmp $OldCopyBegun "1" begun
  Push $R0
  Call CopyKind
  Pop $R1
  StrCmp $R1 "32" 0 done
  begun:

  ; Asked before anything is removed, so a running copy is never left half there.
  Push $R0
  Call StillOpen
  Pop $R1
  ${If} $R1 == "1"
    StrCpy $OldCopyProblem "WORDING PLACEHOLDER: the old JJ Flexible is running, or its program file cannot be changed; close it and try again."
    Goto ask
  ${EndIf}

  ${IfNot} ${FileExists} "$R0\uninstall.exe"
    StrCmp $OldCopyBegun "1" by_name
    StrCpy $OldCopyProblem "WORDING PLACEHOLDER: the old copy's own uninstaller is missing, so it was not removed."
    Goto ask
  ${EndIf}
  DetailPrint "WORDING PLACEHOLDER: removing the old 32-bit copy from this folder: $R0"
  StrCpy $OldCopyBegun "1"
  ClearErrors
  ExecWait '"$R0\uninstall.exe" /S _?=$R0' $R1
  ${If} ${Errors}
  ${OrIf} $R1 <> 0
    StrCpy $OldCopyProblem "WORDING PLACEHOLDER: the old copy's uninstaller could not be run, or it reported a problem, so the old copy may be only partly removed."
    Goto ask
  ${EndIf}
  by_name:
!include "old-32bit-files.nsh"

  Push $R0
  Call CopyKind
  Pop $R1
  ${If} $R1 == ""
    Delete "$R0\uninstall.exe"
    ; Without /r both succeed only on an empty folder.
    RMDir "$R0"
    RMDir "$PROGRAMFILES32\jjshaffer"
    Goto done
  ${EndIf}
  StrCpy $OldCopyProblem "WORDING PLACEHOLDER: the old copy's uninstaller ran, but the old program is still there."

  ; Cancel stops the installation with nothing new written, and is what Escape
  ; and a silent install choose. Yes tries again; No leaves the old copy where it
  ; is and carries on. (makensis has no Cancel, Try Again, Continue box, and
  ; Abort, Retry, Ignore cannot be closed with Escape.)
  ask:
  Push $INSTDIR
  Call CleanFolder
  Pop $R2
  ${If} $R2 == $R0
    ; The new version goes into this very folder, so "leave it alone" is not on offer.
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "WORDING PLACEHOLDER: say that the old 32-bit copy in the folder below could not be removed, why (the reason is the last line), and that the new version was to go into that same folder, so it cannot be installed there until the old one is gone: Retry tries again, Cancel stops the installation.$\r$\n$\r$\n$R0$\r$\n$\r$\n$OldCopyProblem" /SD IDCANCEL IDRETRY again
    Abort
  ${EndIf}
  MessageBox MB_YESNOCANCEL|MB_ICONEXCLAMATION "WORDING PLACEHOLDER: say that the old 32-bit copy in the folder below could not be removed, why (the reason is the last line), and ask whether to try again: Yes tries again, No installs the new version and leaves the old copy, Cancel stops the installation.$\r$\n$\r$\n$R0$\r$\n$\r$\n$OldCopyProblem" /SD IDCANCEL IDYES again IDNO done
  Abort

  done:
  Pop $R2
  Pop $R1
  Pop $R0
FunctionEnd

; Get a welcome message
Function .onInit
; Refuse 32-bit Windows first, plainly, before the welcome: JJ Flexible ships
; 64-bit only from 4.3 (#1260). /SD IDOK lets a silent install end the same way.
${IfNot} ${RunningX64}
  MessageBox MB_OK|MB_ICONSTOP "WORDING PLACEHOLDER: say that this version of JJ Flexible Radio Access needs 64-bit Windows 10 or 11 and cannot be installed on this 32-bit Windows, name the last version that had a 32-bit installer and where to get it, and say that nothing was installed." /SD IDOK
  Abort
${EndIf}
; Windows 10 on ARM: no 64-bit emulation, so the program could not start there.
${If} ${IsNativeARM64}
${AndIfNot} ${AtLeastWin11}
  MessageBox MB_OK|MB_ICONSTOP "WORDING PLACEHOLDER: say that on a computer with an ARM processor JJ Flexible Radio Access needs Windows 11, that this Windows 10 cannot run it, and that nothing was installed." /SD IDOK
  Abort
${EndIf}
MessageBox MB_OK "\
Welcome to JJ Flexible Radio Access, an amateur radio monitoring/control program by Jim Shaffer, KE5AL (SK) and Noel Romey K5NER.$\r\
With assistance from Anthropic's Claude and ChatGPT's Codex.$\r\
JJ Flexible Radio Access is designed with blind users in mind, but anyone is encouraged to try it out.$\r\r\
The application works well with braille displays, but speech output continues to improve. Stay tuned!$\r\
JJ Flex Radio would not exist without the hard work of Jim Shaffer. JJ buddy, we miss you.$\r\
JJ Flex Radio lives on! RIP my friend." /SD IDOK

; Land on top of a 64-bit copy that is already here, wherever the operator put
; it. Anything else the registry names (a 32-bit copy, a folder since emptied)
; decides nothing. A folder given with /D= is kept, except one: /D= naming the
; default folder cannot be told from no /D= at all, and an existing custom copy
; then wins.
${If} $INSTDIR == "$PROGRAMFILES64\MYPGM"
  ReadRegStr $R9 HKLM "SOFTWARE\MYPGM" "Install_Dir"
  ${If} $R9 != ""
    Push $R9
    Call CleanFolder
    Pop $R9
    Push $R9
    Call CopyKind
    Pop $R8
    ${If} $R9 != ""
    ${AndIf} $R8 == "64"
      StrCpy $INSTDIR $R9
    ${EndIf}
  ${EndIf}
${EndIf}

; Say once that an old 32-bit copy will be replaced. The section removes it,
; after the operator has chosen Install.
!insertmacro EachOldFolder NoteOldCopy
${If} $OldCopyFound == "1"
  MessageBox MB_OK|MB_ICONINFORMATION "WORDING PLACEHOLDER: say once that the 32-bit JJ Flexible Radio Access on this computer will be removed and replaced by this 64-bit version, that the operator's settings are kept, and that JJ Flexible now needs 64-bit Windows, so this version does not work on 32-bit systems." /SD IDOK
${EndIf}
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
  
  ; Before anything is written or removed: the program that is about to be
  ; replaced must be closed.
  look_again:
  Push $INSTDIR
  Call StillOpen
  Pop $R9
  ${If} $R9 == "1"
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "WORDING PLACEHOLDER: say that JJ Flexible Radio Access is still running in the folder below, or its program file cannot be changed, and that nothing has been changed yet: close it and choose Retry, or Cancel to stop the installation.$\r$\n$\r$\n$INSTDIR" /SD IDCANCEL IDRETRY look_again
    Abort
  ${EndIf}

  ; Then an old 32-bit copy, wherever it is, the chosen folder included (#1506).
  !insertmacro EachOldFolder RemoveOldCopy
  Push $INSTDIR
  Call RemoveOldCopy

  ; Still a 32-bit copy where the new version was to go: the folder is not ours
  ; by name, so nothing was removed, and it is not installed over either.
  Push $INSTDIR
  Call CopyKind
  Pop $R9
  ${If} $R9 == "32"
    MessageBox MB_OK|MB_ICONSTOP "WORDING PLACEHOLDER: say that the chosen folder, below, holds an old 32-bit JJ Flexible that this installer does not remove because the folder is not named MYPGM, is a link to another folder, or is on the network, that nothing was changed there, and that the operator should run the installer again and choose another folder.$\r$\n$\r$\n$INSTDIR" /SD IDOK
    Abort
  ${EndIf}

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
  ; and NR4 when this merges"). The WDSP helper (jjflex-wdsp-helper.*) ships
  ; since 4.3 (#1522): its public repository holds the exact source, and
  ; install.bat refuses to package any other build of it. FFTW is inside the
  ; helper, so there is no DLL of it.
  ; generate-deletelist.ps1 mirrors the exclusions on this line.
  File /r /x "*.pdb" /x "*.xml" /x "runPgm.bat" "MYOUTDIR\*.*"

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
  ; (recursive walk) and a plain RMDir line for every subdir, deepest first,
  ; so a folder holding a file that is not ours stays. Generated by install.bat
  ; at build time so any new subdir the publish drops gets cleaned up
  ; automatically.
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
