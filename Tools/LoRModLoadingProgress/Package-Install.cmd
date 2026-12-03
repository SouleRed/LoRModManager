@echo off
chcp 65001 >nul
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install.ps1" %*
set "installExitCode=%ERRORLEVEL%"
echo.
if not "%installExitCode%"=="0" echo Installation failed with exit code %installExitCode%.
pause
exit /b %installExitCode%
