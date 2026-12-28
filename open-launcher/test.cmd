@echo off
rem Builds and runs the tests. Add --live to also check the real server lists.
setlocal
cd /d "%~dp0"
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"
if not exist tests\bin mkdir tests\bin

"%FW%\csc.exe" /nologo /codepage:65001 /platform:x86 /target:winexe /out:tests\bin\FakeGame.exe tests\FakeGame.cs || exit /b 1
rem The fake launcher needs only SelfUpdate.cs, but that file uses the rest of the logic.
"%FW%\csc.exe" /nologo /codepage:65001 /platform:x86 /target:winexe /out:tests\bin\FakeLauncher.exe ^
  /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Management.dll /r:Microsoft.VisualBasic.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll src\Texts.cs src\English.cs src\Core.cs src\Palette.cs src\Preload.cs src\Mods.cs src\Libraries.cs src\LibrarySetup.cs src\ModSet.cs src\ScriptSets.cs src\KeepWindow.cs src\Graphics.cs src\ModernCore.cs src\Portable.cs src\Update.cs src\UpdateFiles.cs src\Builds.cs src\Swap.cs src\Share.cs src\ShareLook.cs src\PcCheck.cs src\SelfUpdate.cs src\Reset.cs src\MoonLoader.cs src\Start.cs src\Ping.cs src\SystemDlls.cs src\GameRun.cs src\Particles.cs src\OldCasing.cs src\NoScripts.cs src\Crash.cs src\LauncherLog.cs src\Report.cs tests\FakeLauncher.cs || exit /b 1
"%FW%\csc.exe" /nologo /codepage:65001 /warn:4 /platform:x86 /target:exe /main:Tests /out:tests\bin\Tests.exe ^
  /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Management.dll /r:Microsoft.VisualBasic.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll src\Texts.cs src\English.cs src\Core.cs src\Palette.cs src\Preload.cs src\Mods.cs src\Libraries.cs src\LibrarySetup.cs src\ModSet.cs src\ScriptSets.cs src\KeepWindow.cs src\Graphics.cs src\ModernCore.cs src\Portable.cs src\Update.cs src\UpdateFiles.cs src\Builds.cs src\Swap.cs src\Share.cs src\ShareLook.cs src\PcCheck.cs src\SelfUpdate.cs src\Reset.cs src\MoonLoader.cs src\Start.cs src\Ping.cs src\SystemDlls.cs src\GameRun.cs src\Particles.cs src\OldCasing.cs src\NoScripts.cs src\Crash.cs src\LauncherLog.cs src\Report.cs tools\Sign.cs tests\Tests.cs tests\BuildTests.cs tests\SwapTests.cs || exit /b 1
tests\bin\Tests.exe %*
