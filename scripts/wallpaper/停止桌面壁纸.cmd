@echo off
setlocal
rem Stop existing instances gracefully via per-PID IPC file
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -Command "Get-Process DongtianWallpaper -ErrorAction SilentlyContinue | ForEach-Object { $d = Join-Path $env:LOCALAPPDATA 'FuXuan\DongtianWallpaper'; New-Item -ItemType Directory -Force -Path $d | Out-Null; Set-Content -Path (Join-Path $d ('cmd_' + $_.Id + '.txt')) -Value 'quit' -Encoding ASCII }"
"%SystemRoot%\System32\ping.exe" 127.0.0.1 -n 4 >nul
rem Fallback force kill only leftover processes
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -Command "Get-Process DongtianWallpaper -ErrorAction SilentlyContinue | Stop-Process -Force"
endlocal
exit /b 0
