@echo off
cd /d "%~dp0"
".\VCK-METROLOGY CENTER.DevServer.exe"
set "CCKMC_EXIT=%ERRORLEVEL%"
echo.
echo DEV server ended. Exit code: %CCKMC_EXIT%
pause
exit /b %CCKMC_EXIT%
