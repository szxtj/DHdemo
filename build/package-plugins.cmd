@echo off
setlocal

REM One-click plugin packaging script.
REM Wraps build/scripts/package-plugins.ps1
REM Outputs to pkgs/

set SCRIPT=%~dp0scripts\package-plugins.ps1
if not exist "%SCRIPT%" (
  echo Script not found: %SCRIPT%
  exit /b 1
)

echo Packaging plugins...
pwsh -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT%" -Configuration Release

if %ERRORLEVEL% NEQ 0 (
  echo Packaging failed with error code %ERRORLEVEL%
  pause
  exit /b %ERRORLEVEL%
)

echo.
echo Packaging complete. Check the 'pkgs' directory.
pause
exit /b 0
