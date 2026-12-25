@echo off
setlocal
set "EXE=%~dp0DongtianWallpaper.exe"
if not exist "%EXE%" set "EXE=%~dp0..\..\BuildWallpaper\DongtianWallpaper.exe"
if not exist "%EXE%" (
  echo [DongtianWallpaper] Player not found: %EXE%
  echo Please run scripts\wallpaper\build_wallpaper.ps1 first.
  pause
  exit /b 1
)
rem Stop existing instances gracefully via per-PID IPC file
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -Command "Get-Process DongtianWallpaper -ErrorAction SilentlyContinue | ForEach-Object { $d = Join-Path $env:LOCALAPPDATA 'FuXuan\DongtianWallpaper'; New-Item -ItemType Directory -Force -Path $d | Out-Null; Set-Content -Path (Join-Path $d ('cmd_' + $_.Id + '.txt')) -Value 'quit' -Encoding ASCII }"
"%SystemRoot%\System32\ping.exe" 127.0.0.1 -n 4 >nul
rem Fallback force kill only leftover processes
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -Command "Get-Process DongtianWallpaper -ErrorAction SilentlyContinue | Stop-Process -Force"
start "" "%EXE%" --mode window --panel 1
endlocal
