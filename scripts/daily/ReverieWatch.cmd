@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0OpenCourtyard.ps1" -Study -Threshold -Wings -Reverie -Layout closed -Observe
if errorlevel 1 pause
