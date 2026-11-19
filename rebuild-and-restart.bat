@echo off
rem Rebuilds Namaz from this folder, installs it over the installed copy, and restarts it.
rem Prayer data in %LOCALAPPDATA%\Namaz is never touched.
cd /d "%~dp0"

echo Closing Namaz if it is running...
taskkill /IM Namaz.exe /F >nul 2>&1
timeout /t 2 /nobreak >nul

echo Building and installing (this takes a minute)...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\install.ps1"
if errorlevel 1 (
    echo.
    echo BUILD FAILED. Copy the error text above and send it to Claude.
    pause
    exit /b 1
)

echo Starting Namaz...
start "" "%LOCALAPPDATA%\Programs\Namaz\Namaz.exe"
exit /b 0
