@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Build-App.ps1"
if errorlevel 1 (
    echo Build failed.
    pause
    exit /b 1
)
echo.
echo Built MouseJiggler.exe successfully.
pause
