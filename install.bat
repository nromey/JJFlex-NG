@echo off
REM Robust install.bat
REM Usage: install.bat <solution_or_project_dir> <Configuration> <TargetName> [x64]
REM Creates the installer, named with the _x64 suffix. JJ Flexible ships
REM 64-bit only since 4.3 (#1260); the optional 4th arg is kept so existing
REM callers still work, and anything other than x64 is refused.
REM
REM OUTPUT FOLDER: asked of MSBuild (OutputPath for Release^|x64 or Debug^|x64),
REM never typed here, so a framework move changes nothing in this file.
REM
REM EXIT CODE 11 — the compiled help (JJFlexRadio.chm) is missing or stale, so
REM   no installer was built. See the HELP GUARD block below; the fix is
REM   always `docs\help\build-help.bat`, then rebuild, then package.
REM
REM EXIT CODE 12 — the WDSP helper is not in the build, or is not the pinned one.
REM   See the WDSP HELPER GUARD block below; the fix is always
REM   `scripts\stage-wdsp-helper.ps1`, then rebuild, then package.
REM
REM EXIT CODE 13 — makensis failed. Until 4.3 this only warned, and the caller saw
REM   success with no installer, or with an older one of the same name.
REM
REM NSIS 3.04 OR LATER. From that version x64.nsh recognises Windows on ARM. The
REM   template refuses to compile on an older one rather than turn ARM away.
REM
REM NAMES — two of them, kept deliberately separate:
REM   exe  (3rd arg, = MSBuild $(TargetName))  the built executable, "jjflexible".
REM        This is the signed file identity and what shortcuts point at.
REM   PKG  (constant below)                    the package identity, "JJFlexRadio".
REM        Drives the install directory, the HKLM registry keys, and the shortcut
REM        names. It must NOT follow the exe rename: keeping it fixed is what
REM        makes 4.2.x land on top of an existing 4.x install (same folder, same
REM        uninstall entry) instead of installing a second copy beside it.

REM capture inputs and provide sane defaults if missing
set "cfg=%~2"
set "exe=%~3"
set "FORCE_ARCH=%~4"
if "%cfg%"=="" set "cfg=Release"
if "%exe%"=="" set "exe=jjflexible"
set "PKG=JJFlexRadio"

REM NOTE: an old sweep here deleted *.pdb / *.xml from "bin\release\" — a path
REM dead since the .NET 10 migration, so XML doc files quietly shipped for
REM months. Exclusion now happens where packaging happens: the NSIS template's
REM File /r line excludes *.pdb and *.xml. Nothing is deleted from the build
REM tree — the NAS publish step archives the exe+pdb from it afterwards.

echo Params: configuration="%~2" package="%~3"
setlocal enabledelayedexpansion

REM Program name (strip surrounding quotes)
echo Package: %PKG%   Executable: %exe%.exe

REM change to the folder passed as first arg
cd /d "%~1" || (echo Failed to change directory to "%~1" & exit /b 2)

REM Sprint 29 Track J: sed lookup removed. install.nsi generation and
REM deleteList.txt generation both use PowerShell now (PowerShell handles paths
REM with backslashes more reliably than sed, and the deleteList step needs
REM recursive directory walking that sed can't do). The legacy src.sed file
REM is left in the tree for git history and may be removed in a follow-up.

if not exist "install template.nsi" (
    echo ERROR: install template 'install template.nsi' not found in %CD%.
    exit /b 4
)

echo Generating install.nsi by replacing MYPGM...

REM 64-bit only (#1260): refuse any other architecture outright, rather than
REM package something nobody built.
set "ARCH=x64"
if not "%FORCE_ARCH%"=="" if /i not "%FORCE_ARCH%"=="x64" (
    echo ERROR: JJ Flexible is 64-bit only. install.bat was asked for "%FORCE_ARCH%".
    exit /b 6
)

REM The output folder comes from the project itself. `dotnet msbuild
REM -getProperty` evaluates the project (about a second) and prints the one
REM property, e.g. bin\x64\Release\net11.0-windows\win-x64\ .
set "OUTREL="
for /f "usebackq delims=" %%o in (`dotnet msbuild "JJFlexRadio.vbproj" -getProperty:OutputPath -p:Configuration^=%cfg% -p:Platform^=x64 -nodeReuse:false 2^>nul`) do set "OUTREL=%%o"
if "%OUTREL%"=="" (
    echo ERROR: could not ask MSBuild for JJFlexRadio.vbproj's OutputPath ^(Configuration=%cfg%, Platform=x64^).
    exit /b 6
)
if "%OUTREL:~-1%"=="\" set "OUTREL=%OUTREL:~0,-1%"
set "OUTDIR=%CD%\%OUTREL%"

echo Using output folder: "%OUTDIR%"
echo Detected architecture: %ARCH%

if not exist "%OUTDIR%\*" (
    echo ERROR: Expected output folder "%OUTDIR%" not found. Please build the solution first.
    exit /b 6
)

REM ---------------------------------------------------------------------------
REM HELP GUARD (#556, and #543 is why it is worth an exit code).
REM
REM The CHM is the in-app help and it reaches the installer the same way every
REM other file does: NSIS `File /r` over the publish output. Until Sprint 46 a
REM committed copy of it was always sitting in docs\help\, so it was always
REM there to be copied. It is a build artifact and is no longer committed, so
REM "it exists" and "this build produced it" have become different statements.
REM
REM Nothing downstream would notice the difference. JJFlexRadio.vbproj copies
REM it under Condition="Exists(...)", NSIS `File /r` cannot miss what was never
REM there, and generate-deletelist.ps1 walks the same output - so an installer
REM with no help in it builds, packages, installs and runs, and the only
REM symptom is a Help menu that opens nothing on a blind operator's machine.
REM
REM The same check also catches a CHM that exists but is STALE, which is #543:
REM released builds carried help 21 pages behind from 2026-08-30 to 2026-09-05
REM and nobody noticed for six days, because nothing complained.
REM
REM Called with the `||` form deliberately: `if errorlevel 1` is a
REM greater-than-or-equal test and would sail straight past the negative exit
REM code that `powershell -File` returns for a bad path. The existence check
REM above it closes that case outright.
REM ---------------------------------------------------------------------------
if not exist "%~dp0docs\help\help-stamp.ps1" (
    echo ERROR: %~dp0docs\help\help-stamp.ps1 is missing.
    echo   It is the only thing that can tell whether the compiled help is
    echo   current, and packaging without that answer is how stale help ships.
    exit /b 11
)
echo Checking compiled help is present and current...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0docs\help\help-stamp.ps1" -Mode Check -HelpDir "%~dp0docs\help" -PackagedChm "!OUTDIR!\JJFlexRadio.chm" || (
    echo.
    echo REFUSING TO PACKAGE: the compiled help did not pass the check above.
    echo   No installer was built. The in-app help is not optional.
    exit /b 11
)

REM ---------------------------------------------------------------------------
REM WDSP HELPER GUARD (#1522), in the shape of the help guard above and called
REM with `||` for the reason given there.
REM
REM The helper is GPL and never committed, so a tree can build without it; the
REM app then says NR2, NNR and WDSP's expander are missing. The check also
REM refuses a helper staged for another commit than the pin, or swapped since,
REM because what ships must be the source we have made public.
REM ---------------------------------------------------------------------------
if not exist "%~dp0scripts\stage-wdsp-helper.ps1" (
    echo ERROR: %~dp0scripts\stage-wdsp-helper.ps1 is missing - the WDSP helper
    echo   cannot be checked, so nothing is packaged.
    exit /b 12
)
echo Checking the WDSP helper...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\stage-wdsp-helper.ps1" -Mode Check -OutputDir "!OUTDIR!" || (
    echo.
    echo REFUSING TO PACKAGE: the WDSP helper did not pass the check above.
    echo   No installer was built.
    exit /b 12
)

REM Always package the executable we just built. Infer version for naming installers.
set "PGM_EXE=%OUTDIR%\%exe%.exe"
if not exist "%PGM_EXE%" (
    echo ERROR: Expected exe "%PGM_EXE%" not found.
    exit /b 6
)
REM Read FileVersion (always a clean 4-part number). ProductVersion may carry a
REM +commit-hash suffix from SDK source-link metadata, which would pollute the
REM installer filename.
set "APPVER=0.0.0.0"
for /f "usebackq delims=" %%v in (`powershell -NoProfile -Command "(Get-Item '%PGM_EXE%').VersionInfo.FileVersion"`) do set "APPVER=%%v"
echo Program (final): %PKG%   Executable: %exe%.exe   Version: %APPVER%   Architecture: %ARCH%
set "VIAPPVER=%APPVER%.0.0.0"
for /f "tokens=1-4 delims=." %%a in ("%VIAPPVER%") do set "VIAPPVER=%%a.%%b.%%c.%%d"

REM Generate install.nsi with the resolved names and architecture-specific Program Files
REM Always use PowerShell for reliable path handling (avoids sed backslash issues)
powershell -NoProfile -Command "$c = Get-Content 'install template.nsi' -Raw; $c = $c.Replace('MYPGM','%PKG%').Replace('MYEXE','%exe%').Replace('MYVER','%VIAPPVER%').Replace('MYOUTDIR','%OUTDIR%'); Set-Content -Encoding ASCII 'install.nsi' $c" || (echo PowerShell replace failed & exit /b 5)

REM Sprint 29 Track J: build the deleteList.txt via generate-deletelist.ps1.
REM Self-contained .NET brings 13 satellite-resource subdirs (cs/, de/, es/,
REM ...) plus runtimes/, help/, Resources/. The legacy approach (top-level
REM `dir /b` + sed wrap into Delete lines) left every subdirectory dangling at
REM uninstall time because NSIS Delete silently no-ops on directories. The PS1
REM helper enumerates files recursively (one Delete each) and subdirectories
REM (one plain RMDir each, deepest first), and writes ASCII-without-BOM (NSIS !include chokes on
REM the BOM bytes the legacy fallback emitted).
echo Creating deleteList.txt by recursively enumerating output...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0generate-deletelist.ps1" -OutputDir "!OUTDIR!" -OutFile "%~dp0deleteList.txt" || (echo deleteList.txt generation failed & exit /b 8)

echo Finding makensis...
set "MAKENSIS="
if exist "%ProgramFiles(x86)%\NSIS\Bin\makensis.exe" set "MAKENSIS=%ProgramFiles(x86)%\NSIS\Bin\makensis.exe"
if not defined MAKENSIS if exist "%ProgramFiles%\NSIS\Bin\makensis.exe" set "MAKENSIS=%ProgramFiles%\NSIS\Bin\makensis.exe"
if not defined MAKENSIS if exist "NSIS\makensis.exe" set "MAKENSIS=NSIS\makensis.exe"
if not defined MAKENSIS if exist "JJRadio\NSIS\makensis.exe" set "MAKENSIS=JJRadio\NSIS\makensis.exe"
if not defined MAKENSIS (
    where makensis >nul 2>nul && for /f "usebackq delims=" %%m in (`where makensis`) do set "MAKENSIS=%%m"
)
if not defined MAKENSIS (
    echo ERROR: makensis not found. Install NSIS and ensure makensis is on PATH or in NSIS\makensis.exe
    exit /b 9
)
echo makensis found: %MAKENSIS%

echo Running makensis to create installer...
"%MAKENSIS%" install.nsi || (
    echo ERROR: makensis failed, so there is no installer. The reason is above.
    exit /b 13
)

REM Rename installer with architecture suffix (short name: JJFlex)
set "VERSIONED_SETUP=%~1\Setup %PKG%_%VIAPPVER%.exe"
set "ARCH_SETUP=%~1\Setup JJFlex_%APPVER%_%ARCH%.exe"
set "LEGACY_SETUP=%~1\Setup JJFlex_%ARCH%.exe"

if exist "%VERSIONED_SETUP%" (
    echo Renaming installer with architecture suffix...
    move /y "%VERSIONED_SETUP%" "%ARCH_SETUP%" >nul
    echo Created: "%ARCH_SETUP%"
    echo Updating legacy installer "%LEGACY_SETUP%"...
    copy /y "%ARCH_SETUP%" "%LEGACY_SETUP%" >nul
) else (
    echo WARNING: expected versioned installer "%VERSIONED_SETUP%" not found.
)

REM Remove legacy unversioned Setup .exe if it exists.
if exist "%~1\Setup .exe" del /q "%~1\Setup .exe"

exit /b %ERRORLEVEL%
