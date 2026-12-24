@echo off
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
"%CSC%" /nologo /target:winexe /reference:System.Management.dll /out:"%~dp0ScreenLightController.exe" "%~dp0ScreenLightController.cs"
if errorlevel 1 exit /b 1




