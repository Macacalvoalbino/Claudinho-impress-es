@echo off
powershell -NoProfile -ExecutionPolicy Bypass -Mta -File "%~dp0iniciar.ps1" -Verificar
if errorlevel 1 (start "" notepad "%LOCALAPPDATA%\ImpressoraSPX\erro.txt" & exit /b 1)
start "" powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Mta -File "%~dp0iniciar.ps1"
