#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
mkdir -p build
gcc -nostdlib -shared -Wl,-z,noexecstack -o build/libsumidsp.so native/sumidsp.S
python -m ziglang cc -target x86_64-windows-gnu -c native/sumidsp.S -o build/sumidsp.obj
python -m ziglang lld-link /dll /noentry /machine:x64 /dynamicbase /nxcompat /def:native/sumidsp.def /out:build/sumidsp.dll build/sumidsp.obj
