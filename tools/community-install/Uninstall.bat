@echo off
rem Runs uninstall.ps1: removes the co-op mod from the game folder. Your saves are not touched.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0uninstall.ps1" %*
