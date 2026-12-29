#!/usr/bin/env bash
# Rasterize the brand master for the desktop app and Windows shell.
# The generated app resources are committed. Only run after changing the SVG.
set -euo pipefail
cd "$(dirname "$0")/.."
version=$(sed -n 's:.*<Version>\([^<]*\)</Version>.*:\1:p' src/Windows/SumiMic.csproj)
mkdir -p dist
master="dist/SumiMic-$version-logo.png"
inkscape art/SumiMic.svg --export-width=1024 --export-filename="$master"
magick "$master" -strip -resize 144x144 PNG32:src/Windows/Logo.png
magick "$master" -strip -define icon:auto-resize=256,128,64,48,32,24,16 src/Windows/App.ico
