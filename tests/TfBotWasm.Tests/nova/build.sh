#!/bin/sh
# nova.wasm from nova.c: build.sh CLANG (with the wasm32 target and wasm-ld beside it; 19.1 made the one kept here)
set -e; cd "$(dirname "$0")"
# No fused multiply-add and no reordering: the same floats as .NET's.
"${1:-clang}" --target=wasm32 -O2 -ffreestanding -nostdlib -fwrapv -ffp-contract=off -fno-fast-math -mbulk-memory \
  -Wall -Werror -Wl,--no-entry -Wl,-z,stack-size=65536 -Wl,--strip-all -o nova.wasm nova.c
