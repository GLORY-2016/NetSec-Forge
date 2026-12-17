@echo off
setlocal
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "SOURCE=%~dp0..\src\NetSecSetupClassic"
set "TEST=%TEMP%\ForgeTests-%RANDOM%-%RANDOM%.exe"
"%CSC%" /nologo /codepage:65001 /target:exe /platform:x64 /main:NetSecSetup.Regression /out:"%TEST%" /resource:"%SOURCE%\packages.json",NetSecSetup.packages.json /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll "%SOURCE%\*.cs" "%~dp0Regression.cs"
if errorlevel 1 exit /b 1
"%TEST%" "%~dp0..\publish"
set "RESULT=%ERRORLEVEL%"
del "%TEST%"
exit /b %RESULT%
