@echo off
REM Abre o monitor de impressao SPX (pede permissao de Administrador)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0monitor-impressao-spx.ps1" %*
