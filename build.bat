@echo off
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
  echo csc.exe not found: %CSC%
  exit /b 1
)
cd /d "%~dp0"
if not exist "bin" mkdir bin
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /win32manifest:app.manifest ^
  /out:bin\DuoHdrTray.exe ^
  Program.cs TrayApp.cs Config.cs Logger.cs HdrController.cs CcdNative.cs PowerNative.cs DisplayStateWindow.cs
if errorlevel 1 exit /b 1
echo Built bin\DuoHdrTray.exe
exit /b 0
