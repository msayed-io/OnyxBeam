@echo off
cd /d "%~dp0"
if not exist OnyxBeam.exe (echo Run build.bat first & pause & exit /b 1)
start "" OnyxBeam.exe --selftest
