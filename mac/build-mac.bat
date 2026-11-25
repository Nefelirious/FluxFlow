@echo off
setlocal
cd /d "%~dp0"

echo.
echo === FluxFlow for Mac: building the Mac program (Apple Silicon) ===
echo.

where go >nul 2>nul
if errorlevel 1 (
  echo Go was not found. Install Go 1.25 or newer from https://go.dev/dl/ and run this again.
  pause
  exit /b 1
)

set "VERSION=V1"
echo Running the tests...
go test ./...
if errorlevel 1 (
  echo The tests failed, so nothing was built.
  pause
  exit /b 1
)

echo Building...
set GOOS=darwin
set GOARCH=arm64
set CGO_ENABLED=0
if not exist build mkdir build
go build -trimpath -ldflags "-s -w" -o build\fluxflow .
if errorlevel 1 (
  echo Build failed.
  pause
  exit /b 1
)
set GOOS=
set GOARCH=
go run ./tools/pack %VERSION%
echo.
echo Done: send FluxFlow-Mac-%VERSION%.zip to your friends.
pause
