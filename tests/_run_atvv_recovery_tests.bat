@echo off
setlocal
cd /d "%~dp0\.."
set APP=%~1
if not defined APP set APP=RemoteMic.exe
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /nologo /target:exe /platform:x64 /codepage:65001 /out:tests\AtvvRecoveryTests.exe tests\AtvvRecoveryTests.cs src\AtvvConnectionState.cs
if errorlevel 1 exit /b %errorlevel%
tests\AtvvRecoveryTests.exe "%APP%"
