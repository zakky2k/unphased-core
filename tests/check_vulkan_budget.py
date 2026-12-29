# MPL-2.0
"""Exercise the actual Windows x64 bridges with an explicit physical adapter."""

import argparse
from contextlib import ExitStack
import ctypes as c
import os
from pathlib import Path
import subprocess
import sys


SOURCE = Path(__file__).resolve().parents[1] / "src/UnphasedCore"
MIB = 1 << 20


def require(condition, message):
    if not condition:
        raise RuntimeError(message)


def bind(library, name, result, *parameters):
    call = getattr(library, name)
    call.argtypes = parameters
    call.restype = result
    return call


def check(args):
    ptr, text, integer = c.c_void_p, c.c_char_p, c.c_int
    integrated = int(args.adapter == "integrated")
    name = c.create_string_buffer(256)
    terrain = c.CDLL(str(args.terrain.resolve(strict=True)))
    start = bind(terrain, "openTerrain", ptr, integer, integer, c.c_size_t, text, text)
    close = bind(terrain, "closeTerrain", None, ptr)
    memory = bind(terrain, "photoBudget", integer, ptr, ptr, ptr)
    bank = bind(terrain, "photoBank", integer, ptr, integer, integer)
    tile = bind(terrain, "photoTile", integer, ptr, integer, integer, integer, integer, ptr)
    photo = b"\n".join((SOURCE / f"Terrain/{part}.wgsl").read_bytes() for part in ("Angles", "Photo"))

    # Both private bridge contexts start with instance, adapter, device and queue.
    # Destroy only a session created in this process. A failure reported first
    # inside queue submission must reach the callback without aborting the host.
    def lose(ctx, bridge, submit=False):
        runtime = c.CDLL(str(bridge.resolve().with_name("Unphased.Wgpu.2553D71226C96F97.dll")))
        instance, _, device, queue = (ptr * 4).from_address(ctx)
        bind(runtime, "wgpuDeviceDestroy", None, ptr)(device)
        bind(runtime, "wgpuInstanceProcessEvents", None, ptr)(instance)
        if submit:
            bind(runtime, "wgpuQueueSubmit", None, ptr, c.c_size_t, ptr)(queue, 0, None)

    def verify():
        label = name.value.decode()
        print(label)
        require(label.endswith(" backend=6") and args.expect in label, "Unexpected Vulkan adapter")

    def snapshot(ctx):
        budget, usage = c.c_uint64(), c.c_uint64()
        require(memory(ctx, c.byref(budget), c.byref(usage)), "Budget unavailable")
        print(f"Budget {budget.value} bytes, usage floor {usage.value} bytes")
        require(budget.value > 0, "Empty heap budget")
        return usage.value

    with ExitStack() as stack:
        first = start(integrated, 2, 1, photo, name)
        if args.no_driver:
            require(not first, "A session opened with the Vulkan driver disabled")
            return
        require(first, "Cannot start first photo session")
        stack.callback(close, first)
        verify()
        second = start(integrated, 2, 1, photo, name)
        require(second, "Cannot start second photo session")
        stack.callback(close, second)
        verify()
        snapshot(first)
        pixels = c.create_string_buffer(MIB)
        for iteration in range(2):
            allocations = []
            for ctx in (first, second):
                require(not bank(ctx, 0, 513), "Oversized bank accepted")
                index = bank(ctx, 0, 64)
                require(index and tile(ctx, index, 63, 0, 0, pixels), "Tile upload failed")
                allocations.append((ctx, index))
            for ctx, _ in allocations:
                require(snapshot(ctx) >= 128 * MIB, "Concurrent allocations were undercounted")
            for ctx, index in allocations:
                require(bank(ctx, index, 0), "Cannot release bank")
                require(not tile(ctx, index, 0, 0, 0, pixels), "Released bank still writable")
            snapshot(first)
        lose(first, args.terrain, submit=True)
        require(not bank(first, 0, 1), "Lost device accepted an allocation")
        snapshot(second)

    if args.orrery:
        renderer = c.CDLL(str(args.orrery.resolve(strict=True)))
        start_gpu = bind(renderer, "openGpu", ptr, integer, text, text, text)
        finish = bind(renderer, "closeGpu", None, ptr)
        begin = bind(renderer, "beginGpu", integer, ptr, integer, integer)
        read = bind(renderer, "readGpu", integer, ptr, integer, ptr)
        shaders = SOURCE / "Orrery/Scene"
        ctx = start_gpu(integrated, (shaders / "globe.wgsl").read_bytes(),
                        (shaders / "ship.wgsl").read_bytes(), name)
        require(ctx, "Cannot start Orrery")
        try:
            verify()
            pixels = c.create_string_buffer(b"\xff" * 4096)
            require(begin(ctx, 32, 0) and read(ctx, 32, pixels), "Orrery readback failed")
            require(not any(pixels.raw), "Unexpected clear colour")
            require(begin(ctx, 32, 0), "Cannot start recovery probe")
            lose(ctx, args.orrery)
            require(not read(ctx, 32, pixels), "Lost device returned a frame")
        finally:
            finish(ctx)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--terrain", type=Path, required=True, help="Built UnphasedTerrain.dll")
    parser.add_argument("--orrery", type=Path, help="Built atlas_gpu.dll")
    parser.add_argument("--adapter", required=True, choices=["discrete", "integrated"])
    parser.add_argument("--expect", required=True, help="Expected hardware name substring")
    parser.add_argument("--no-driver", action="store_true", help=argparse.SUPPRESS)
    options = parser.parse_args()
    if not options.no_driver:
        # Force failure in a child before loading the Vulkan runtime in the parent.
        subprocess.run([sys.executable, "-B", *sys.argv, "--no-driver"], check=True,
                       env={**os.environ, "VK_DRIVER_FILES": str(SOURCE / "absent-driver.json")})
    check(options)
