@echo off
rem Build libopus.dll for both architectures, exactly at the pinned tag, with the
rem STATIC C runtime, and copy the results into runtimes\win-x64\native and
rem runtimes\win-x86\native.
rem
rem Why the static runtime (#1266): a DLL built with the default /MD imports
rem VCRUNTIME140.dll, which is part of the Visual C++ redistributable, and our
rem installer never installs it. On a machine without the redistributable Opus
rem would fail to load, and remote audio with it. Radios.Tests'
rem NativeRuntimeImportsTests reads every shipped native DLL's import table and
rem fails on any such import.
rem
rem The flag is OPUS_STATIC_RUNTIME, NOT CMAKE_MSVC_RUNTIME_LIBRARY. Opus's own
rem CMakeLists.txt sets CMAKE_MSVC_RUNTIME_LIBRARY from OPUS_STATIC_RUNTIME and
rem overwrites a value passed on the command line, so
rem -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded alone still builds /MD and still
rem imports VCRUNTIME140.dll (measured 2026-12-15). OPUS_STATIC_RUNTIME=ON makes
rem it MultiThreaded, which is what we want.
rem
rem Usage:  tools\native-build\build-opus.bat <scratch folder OUTSIDE every repo>
rem Needs:  git, and Visual Studio's CMake and C++ tools (the script finds
rem         Visual Studio's bundled cmake.exe if none is on PATH).
rem
rem Afterwards, record three things (2026-12-15's figures in brackets):
rem   1. the version string: search each DLL for "libopus 1." [libopus 1.6.1]
rem   2. the imports: dumpbin /dependents ...  [KERNEL32.dll only]
rem   3. the exports match the DLL being replaced: dumpbin /exports on both
rem      [87 of 87, the same names]

setlocal enabledelayedexpansion
set TAG=v1.6.1
set UPSTREAM=https://gitlab.xiph.org/xiph/opus.git

if "%~1"=="" (
  echo Usage: %~nx0 ^<scratch folder outside every repo^>
  exit /b 64
)
set SCRATCH=%~f1
set REPO=%~dp0..\..
for %%I in ("%REPO%") do set REPO=%%~fI

if not exist "%REPO%\runtimes\win-x64\native" (
  echo Cannot find runtimes\win-x64\native under %REPO%
  exit /b 66
)

where cmake >nul 2>nul
if errorlevel 1 (
  for /f "usebackq delims=" %%V in (`"%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe" -latest -property installationPath`) do set VS=%%V
  set CMAKE=!VS!\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe
) else (
  set CMAKE=cmake
)
if not "%CMAKE%"=="cmake" if not exist "%CMAKE%" (
  echo No cmake on PATH and none in Visual Studio at "%CMAKE%"
  exit /b 69
)

if not exist "%SCRATCH%" mkdir "%SCRATCH%"
if exist "%SCRATCH%\opus" (
  echo %SCRATCH%\opus already exists; give an empty scratch folder.
  exit /b 73
)

git clone --quiet %UPSTREAM% "%SCRATCH%\opus" || exit /b 1
pushd "%SCRATCH%\opus"
git -c advice.detachedHead=false checkout --quiet %TAG% || (popd & exit /b 1)

rem Exactly at the tag, and a clean tree: a build past the tag or with local
rem changes would still report the tag's version string.
for /f "delims=" %%T in ('git describe --tags --exact-match') do set AT=%%T
if not "%AT%"=="%TAG%" (
  echo HEAD is not exactly at %TAG% ^(%AT%^)
  popd & exit /b 1
)
for /f "delims=" %%S in ('git status --porcelain --ignored') do (
  echo The tree is not clean: %%S
  popd & exit /b 1
)

for %%A in (x64 x86) do (
  if "%%A"=="x64" (set GEN=x64) else (set GEN=Win32)
  "%CMAKE%" -S . -B "%SCRATCH%\build-%%A" -A !GEN! -DCMAKE_BUILD_TYPE=Release -DOPUS_BUILD_SHARED_LIBRARY=ON -DOPUS_STATIC_RUNTIME=ON || (popd & exit /b 1)
  "%CMAKE%" --build "%SCRATCH%\build-%%A" --config Release || (popd & exit /b 1)
  rem Renamed to match the DllImport declarations.
  copy /y "%SCRATCH%\build-%%A\Release\opus.dll" "%REPO%\runtimes\win-%%A\native\libopus.dll" >nul || (popd & exit /b 1)
  echo Copied runtimes\win-%%A\native\libopus.dll
)
popd

echo Done. Now run Radios.Tests ^(NativeRuntimeImportsTests and the Opus tests^) and record the three checks above.
exit /b 0
