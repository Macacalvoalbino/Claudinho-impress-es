@echo off
REM Igual ao INICIAR-MONITOR, mas segura os trabalhos na fila para nao sumirem
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0monitor-impressao-spx.ps1" -ManterJobs %*
