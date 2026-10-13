@echo off
setlocal
cd /d "%~dp0"

echo ============================================================
echo   MobileConnector 4.8.20 - Core-only Update Builder
echo ============================================================
echo.

set "PS=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
if not exist "%PS%" (
  echo Windows PowerShell was not found.
  echo.
  pause
  exit /b 1
)

"%PS%" -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-CoreUpdate.ps1"
set "ERR=%ERRORLEVEL%"

echo.
if not "%ERR%"=="0" (
  echo Build failed with exit code %ERR%.
  echo Read the error above, fix it, then run this file again.
) else (
  echo Build succeeded.
  echo Output folder: %~dp0IncrementalOutput
)
echo.
pause
exit /b %ERR%
