@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0OpenCourtyard.ps1" -Study -Threshold -Wings -Reverie -East -Layout open
if errorlevel 1 pause
