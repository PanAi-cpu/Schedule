@echo off
setlocal
tasklist /FI "IMAGENAME eq TodayPanel.exe" /NH | findstr /i /c:"TodayPanel.exe" >nul
if not errorlevel 1 (
  echo Please exit TodayPanel from the tray first.
  pause
  exit /b 1
)
set "TODAYPANEL_DATA_DIR=%LOCALAPPDATA%\TodayPanel\MealsPreview"
start "" "%~dp0TodayPanel.exe"
