@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0capture-audio-dropout.ps1" -Action Capture
if errorlevel 1 pause
endlocal
