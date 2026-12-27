@echo off
rem Signs a new launcher version. Drop OpenLauncher.exe on this file, or run it to sign the one built here.
rem The key is outside the repository, see tools\Sign.cs.
setlocal
set "HERE=%~dp0"
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
if not exist "%HERE%tools\bin" mkdir "%HERE%tools\bin"
"%FW%\csc.exe" /nologo /codepage:65001 /warn:4 /target:exe /out:"%HERE%tools\bin\Sign.exe" "%HERE%tools\Sign.cs"
if errorlevel 1 (
  pause
  exit /b 1
)
if "%~1"=="" cd /d "%HERE%"
"%HERE%tools\bin\Sign.exe" %*
set "RESULT=%ERRORLEVEL%"
pause
exit /b %RESULT%
