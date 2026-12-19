@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo [X] csc.exe not found. .NET Framework 4.x is required ^(it ships with Windows 10/11^).
  pause
  exit /b 1
)
echo Building OnyxBeam.exe ...
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /out:OnyxBeam.exe /win32icon:onyx.ico /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll /r:System.Web.Extensions.dll src\*.cs
if errorlevel 1 (
  echo.
  echo [X] Build failed. Copy the error lines above and send them to Claude.
  pause
  exit /b 1
)
echo.
echo [OK] OnyxBeam.exe is ready in this folder.
echo      1^) run_selftest.bat : checks crypto + QR against the reference vectors
echo      2^) run_demo.bat     : try everything without the phone app
echo      3^) OnyxBeam.exe     : real mode ^(pair with the Onyx phone app^)
pause
