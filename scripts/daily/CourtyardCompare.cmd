@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0OpenCourtyard.ps1" -Compare
if errorlevel 1 pause
