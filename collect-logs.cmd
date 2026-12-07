@echo off
REM Run only this reviewed local script in a fresh PowerShell process.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0collect-logs.ps1"
exit /b %errorlevel%
