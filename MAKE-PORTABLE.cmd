@echo off
setlocal
cd /d "%~dp0"
echo Building Mobile Connector v4.8.3 portable release...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-Release.ps1"
if errorlevel 1 (
  echo.
  echo Build failed. Check the messages above.
  pause
  exit /b 1
)
echo.
echo Portable ZIP is ready inside the Release folder.
pause
