#!/bin/bash
# Builds FluxFlow for Mac (Apple Silicon) and packs FluxFlow-Mac-V1.zip. Needs Go 1.25+.
set -e
cd "$(dirname "$0")"
VERSION=V1
go test ./...
mkdir -p build
GOOS=darwin GOARCH=arm64 CGO_ENABLED=0 go build -trimpath -ldflags "-s -w" -o build/fluxflow .
go run ./tools/pack "$VERSION"
