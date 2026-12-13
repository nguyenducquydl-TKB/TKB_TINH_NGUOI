@echo off
powershell -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0Configure.ps1"
pause
