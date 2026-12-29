#!/usr/bin/env bash
# Linux x86-64; native.sh must be run first.
set -euo pipefail
cd "$(dirname "$0")/.."
python -m ziglang cc -target x86_64-linux-gnu -D_WIN32 -c native/sumidsp.S -o build/windows-abi.o
objcopy -j .text -O binary build/windows-abi.o build/abi.bin
objcopy -j .text -O binary build/sumidsp.dll build/dll.bin
cmp build/abi.bin build/dll.bin
echo 'Win64 DSP .text matches published machine code'
objcopy --prefix-symbols=w_ build/windows-abi.o build/prefixed.o
dotnet publish tests -c Release --self-contained false -o build/check-abi
gcc -shared -O2 -fPIC -Wl,-z,noexecstack -o build/check-abi/libsumidsp.so tests/win64.c build/prefixed.o
dotnet build/check-abi/SumiMic.Check.dll "$@"
