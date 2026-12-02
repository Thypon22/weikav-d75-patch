@echo off
rem Double-click to apply the Weikav D75 software patch.
rem Run "Patch-D75.bat -Restore" from a command prompt to undo it.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Patch-D75.ps1" %*
