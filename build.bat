@echo off
setlocal
cd /d "%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%SystemRoot%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
echo %CSC%
"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /warnaserror+ /out:FrpcTray.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll Tray.cs Child.cs
exit /b %errorlevel%