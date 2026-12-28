@echo off
rem Builds OpenLauncher.exe with the C# compiler that ships with Windows. Nothing to install.
rem 32-bit on purpose: the game is 32-bit and src\Preload.cs depends on it.
setlocal
cd /d "%~dp0"
set "FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319"
if not exist "%FW%\csc.exe" set "FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319"

rem A running launcher cannot be overwritten, but it can be renamed. The old copy is deleted by the next build.
del OpenLauncher.old.exe 2>nul
if exist OpenLauncher.exe ren OpenLauncher.exe OpenLauncher.old.exe 2>nul

"%FW%\csc.exe" /nologo /codepage:65001 /optimize+ /warn:4 /platform:x86 /target:winexe /out:OpenLauncher.exe ^
  /win32manifest:src\app.manifest /resource:src\MainWindow.xaml,MainWindow.xaml /resource:src\Theme.xaml,Theme.xaml /resource:src\AskWindow.xaml,AskWindow.xaml /resource:src\ModsPanel.xaml,ModsPanel.xaml /resource:src\SetWindow.xaml,SetWindow.xaml /resource:src\ResetWindow.xaml,ResetWindow.xaml /resource:src\CrashWindow.xaml,CrashWindow.xaml /resource:src\BuildsPanel.xaml,BuildsPanel.xaml /resource:src\BuildWindow.xaml,BuildWindow.xaml /resource:src\ShareWindow.xaml,ShareWindow.xaml /resource:src\PcWindow.xaml,PcWindow.xaml /resource:src\ReportWindow.xaml,ReportWindow.xaml /resource:src\UpdateFilesWindow.xaml,UpdateFilesWindow.xaml ^
  /lib:"%FW%","%FW%\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll ^
  /r:System.Net.Http.dll /r:System.Web.Extensions.dll /r:System.Management.dll /r:Microsoft.VisualBasic.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ^
  src\Texts.cs src\English.cs src\Core.cs src\Palette.cs src\Preload.cs src\Mods.cs src\Libraries.cs src\LibrarySetup.cs src\ModSet.cs src\ScriptSets.cs src\SetView.cs src\Scenery.cs src\LookView.cs src\AskView.cs src\ModsView.cs src\KeepWindow.cs src\Graphics.cs src\ModernCore.cs src\Portable.cs src\Update.cs src\UpdateFiles.cs src\Builds.cs src\Swap.cs src\Share.cs src\ShareLook.cs src\PcCheck.cs src\SelfUpdate.cs src\Reset.cs src\ResetView.cs src\UpdateFilesView.cs src\ReportView.cs src\MoonLoader.cs src\Start.cs src\Ping.cs src\SystemDlls.cs src\GameRun.cs src\Particles.cs src\OldCasing.cs src\NoScripts.cs src\Crash.cs src\CrashView.cs src\LauncherLog.cs src\Report.cs src\XamlFile.cs src\BuildsView.cs src\BuildWork.cs src\PcWork.cs src\BandView.cs src\App.cs
if errorlevel 1 (
  if not exist OpenLauncher.exe if exist OpenLauncher.old.exe ren OpenLauncher.old.exe OpenLauncher.exe
  echo BUILD FAILED
  exit /b 1
)
del OpenLauncher.old.exe 2>nul
echo OK: %~dp0OpenLauncher.exe
