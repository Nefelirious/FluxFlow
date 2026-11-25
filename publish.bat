@echo off
setlocal
cd /d "%~dp0"

echo.
echo === FluxFlow: making a build to share with friends ===
echo.

where dotnet >nul 2>nul
if errorlevel 1 (
  echo The .NET SDK was not found. Install the .NET 8 SDK first, then run this again.
  pause
  exit /b 1
)

set "LABEL="
for /f "delims=" %%v in ('powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0get-version.ps1"') do set "LABEL=%%v"
if not defined LABEL set "LABEL=build"
set "ZIPNAME=FluxFlow-%LABEL%-win-x64.zip"
echo Version: %LABEL%
echo.

if exist publish rmdir /s /q publish
if exist "%ZIPNAME%" del /q "%ZIPNAME%"

echo Building. This needs internet the first time and can take a few minutes...
echo.
dotnet publish FluxFlow.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true ^
  -p:DebugType=None -p:DebugSymbols=false -o publish
if errorlevel 1 (
  echo.
  echo The build FAILED. Copy the red error text above and send it to Claude.
  pause
  exit /b 1
)

copy /y FRIENDS-README.txt publish\README.txt >nul

powershell -NoProfile -Command "Compress-Archive -Path 'publish\*' -DestinationPath '%ZIPNAME%' -Force"
if errorlevel 1 (
  echo.
  echo Could not make the zip file. The finished files are in the "publish" folder instead.
  pause
  exit /b 1
)

echo.
echo Done! Send this file to your friends:
echo   %~dp0%ZIPNAME%
echo.
pause
