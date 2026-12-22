@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0OpenCourtyard.ps1" -Study -Threshold -Wings -Layout closed
if errorlevel 1 pause
