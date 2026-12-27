@echo off
rem Pane
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer.ps1" -Uninstall %* & pause & exit /b
