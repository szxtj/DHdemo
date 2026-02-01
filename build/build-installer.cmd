@echo off
setlocal

REM One-click installer build entrypoint.
REM - Builds a fresh publish to dist\windows
REM - Reuses existing bundled toolchain if present
REM - If no bundled toolchain exists, it tries the common MSYS2 location D:\msys64\mingw64\bin

set SCRIPT=%~dp0scripts\build-inno-installer.ps1
if not exist "%SCRIPT%" (
  echo Script not found: %SCRIPT%
  exit /b 1
)

set TOOLCHAIN=
if exist "%~dp0..\dist\windows\Toolchains\mingw64\bin\g++.exe" (
  echo Using existing bundled toolchain in dist\windows
  pwsh -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT%" -Configuration Release -UseExistingToolchain
  exit /b %ERRORLEVEL%
)

if exist "D:\msys64\mingw64\bin\g++.exe" (
  echo Using MSYS2 toolchain: D:\msys64\mingw64\bin
  pwsh -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT%" -Configuration Release -ToolchainDir "D:\msys64\mingw64\bin"
  exit /b %ERRORLEVEL%
)

echo No bundled toolchain found under dist\windows\Toolchains\mingw64\bin
echo And MSYS2 g++ was not found at D:\msys64\mingw64\bin
echo.
echo Options:
echo 1^) Install MSYS2 and ensure g++ exists
echo 2^) Or rerun with: pwsh -File build\scripts\build-inno-installer.ps1 -ToolchainDir "...\mingw64\bin"
echo.
pause
exit /b 1
