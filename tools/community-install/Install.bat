@echo off
rem Runs install.ps1 (read it first if you like: it is plain text). Bypass applies to this one run only.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
