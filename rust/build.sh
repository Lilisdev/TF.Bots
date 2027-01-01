#!/bin/sh
# The Rust brains in wasm32: rust/build.sh (cargo with the wasm32-unknown-unknown target). Writes tests/TfBotWasm.Tests/nova/nova-rust.wasm.
# Stack of 1 MiB: a brain is built on it before it is kept (NOVA, 140 KB, is copied there more than once). No fused multiply-add is made by rustc on wasm32, and floats keep their order: the same as nova.c and .NET.
set -e; cd "$(dirname "$0")"
RUSTFLAGS="$CARGO_TARGET_WASM32_UNKNOWN_UNKNOWN_RUSTFLAGS -C target-feature=+bulk-memory -C link-arg=-zstack-size=1048576" cargo build --release --target wasm32-unknown-unknown -p nova "$@"
cp target/wasm32-unknown-unknown/release/nova.wasm ../tests/TfBotWasm.Tests/nova/nova-rust.wasm
ls -l ../tests/TfBotWasm.Tests/nova/nova-rust.wasm
