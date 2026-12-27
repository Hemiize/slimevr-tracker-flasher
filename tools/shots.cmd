@echo off
rem Takes the raw pictures for the readme from the real window with made-up trackers. Then: python tools\readme_images.py
setlocal
set N=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
set S=%~dp0..\src
"%N%\csc.exe" /nologo /warn:4 /target:exe /main:TrackerFlasher.Shots /out:"%TEMP%\FlasherShots.exe" /lib:"%N%\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /resource:"%S%\Window.xaml",Window.xaml "%S%\Core.cs" "%S%\Sim.cs" "%S%\App.cs" "%~dp0Shots.cs" || exit /b 1
"%TEMP%\FlasherShots.exe" "%~dp0..\build\shots"
