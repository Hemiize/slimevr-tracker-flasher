@echo off
rem Tests with made-up trackers. Writes to no real tracker.
rem   run-tests.cmd            all tests
rem   run-tests.cmd <folder>   also checks the .uf2 files in that folder
rem   run-tests.cmd --list     lists the real trackers on USB, reads only
"%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /warn:4 /out:"%TEMP%\FlasherTests.exe" "%~dp0src\Core.cs" "%~dp0src\Sim.cs" "%~dp0tests\Tests.cs" || exit /b 1
"%TEMP%\FlasherTests.exe" %*
