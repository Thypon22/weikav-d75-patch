@echo off
rem Builds into the "dist" folder:
rem   BetterD75.exe        single file, no .NET installation needed to run it (portable)
rem   BetterD75-Setup.exe  installer containing it (Start menu, uninstall entry, no admin rights)
rem Requires the .NET 10 SDK: https://dotnet.microsoft.com/download
cd /d "%~dp0"
if exist dist rmdir /s /q dist
dotnet publish BetterD75.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o dist
if errorlevel 1 (echo. & echo Build failed. & if not "%1"=="nopause" pause & exit /b 1)
dotnet build Setup\BetterD75.Setup.csproj -c Release -o Setup\bin\out
if errorlevel 1 (echo. & echo Setup build failed. & if not "%1"=="nopause" pause & exit /b 1)
copy /y Setup\bin\out\BetterD75-Setup.exe dist\ >nul
echo.
echo Done: %~dp0dist\BetterD75.exe and %~dp0dist\BetterD75-Setup.exe
if not "%1"=="nopause" pause
