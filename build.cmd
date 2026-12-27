@echo off
rem Builds TrackerFlasher.exe with the compiler that is part of Windows.
setlocal
set N=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
"%N%\csc.exe" /nologo /warn:4 /optimize /target:winexe /out:"%~dp0TrackerFlasher.exe" /win32icon:"%~dp0src\icon.ico" /lib:"%N%\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /resource:"%~dp0src\Window.xaml",Window.xaml "%~dp0src\Core.cs" "%~dp0src\Sim.cs" "%~dp0src\App.cs"
