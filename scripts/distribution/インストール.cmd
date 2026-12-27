@echo off
rem Pane
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer.ps1" %* & pause & exit /b
