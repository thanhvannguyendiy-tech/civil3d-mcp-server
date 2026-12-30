@echo off
chcp 65001 >nul
setlocal
echo.
echo === Civil 3D MCP Server - 1-Click Prebuilt Installer ===
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-prebuilt.ps1"
set "EXIT_CODE=%ERRORLEVEL%"
echo.
if not "%EXIT_CODE%"=="0" (
    echo [FAILED] Installer exited with code %EXIT_CODE%. Please check the message above.
)
pause
exit /b %EXIT_CODE%
