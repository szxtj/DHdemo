@echo off
setlocal

REM One-click installer build for Windows 7 (experimental).
REM Uses publish-windows.ps1 -Win7Compat (InvariantGlobalization=true) to avoid ICU data errors.
REM Requires Inno Setup 6 (ISCC.exe).

set SCRIPT=%~dp0scripts\build-inno-installer.ps1
if not exist "%SCRIPT%" (
  echo Script not found: %SCRIPT%
  exit /b 1
)

set OUTDIR=dist\windows7
set OUTEXE=dist
set BASENAME=DH-Setup-win7

REM Prefer existing bundled toolchain if present in dist\windows7
if exist "%~dp0..\%OUTDIR%\Toolchains\mingw64\bin\g++.exe" (
  echo Using existing bundled toolchain in %OUTDIR%
  pwsh -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT%" -Configuration Release -Runtime win-x64 -SourceDir "%OUTDIR%" -OutputDir "%OUTEXE%" -OutputBaseName "%BASENAME%" -Win7Compat -UseExistingToolchain
  exit /b %ERRORLEVEL%
)

REM Fallback: try MSYS2 toolchain
if exist "D:\msys64\mingw64\bin\g++.exe" (
  echo Using MSYS2 toolchain: D:\msys64\mingw64\bin
  pwsh -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT%" -Configuration Release -Runtime win-x64 -SourceDir "%OUTDIR%" -OutputDir "%OUTEXE%" -OutputBaseName "%BASENAME%" -Win7Compat -ToolchainDir "D:\msys64\mingw64\bin"
  exit /b %ERRORLEVEL%
)

echo No bundled toolchain found under %OUTDIR%\Toolchains\mingw64\bin
echo And MSYS2 g++ was not found at D:\msys64\mingw64\bin
echo.
echo Options:
echo 1^) Install MSYS2 and ensure g++ exists
echo 2^) Or rerun with: pwsh -File build\scripts\build-inno-installer.ps1 -Win7Compat -ToolchainDir "...\mingw64\bin"
echo.
pause
exit /b 1
