@echo off
setlocal
title VCK-METROLOGY CENTER - LEN NA VYVOJ (OFFLINE)
pushd "%~dp0app" || goto missing
if not exist "VCK-METROLOGY CENTER.exe" goto missing
start "" /wait ".\VCK-METROLOGY CENTER.exe"
set "result=%errorlevel%"
popd
if "%result%"=="0" exit /b 0
echo VCK-METROLOGY CENTER - chyba pri spusteni: %result%
pause
exit /b %result%
:missing
echo Rozbalte cely ZIP vratane priecinka app a spustite znova.
pause
exit /b 1
