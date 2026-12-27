#!/bin/sh
# MPL-2.0
# Linux x86-64 diagnostic bridge. Use the same wheel for headers and library.
set -eu
src=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
dir="$src/../../../../../artifacts/native/gpu"
lib="$dir/deps/wgpu/resources"
export ZIG_GLOBAL_CACHE_DIR="$dir/cache"
export ZIG_LOCAL_CACHE_DIR="$dir/local"
# The wheel has no SONAME. Pass only its basename so the linker records a relocatable dependency.
cd "$lib"
"$dir/deps/ziglang/zig" cc -O2 -shared -fPIC -I"$lib" "$src/bridge.c" \
    libwgpu_native-release.so -Wl,-rpath,'$ORIGIN' -Wl,-rpath,'$ORIGIN/deps/wgpu/resources' \
    -o "$dir/libatlas_gpu.so"
