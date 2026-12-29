# MPL-2.0
"""Exercise the shipped Windows Vulkan dock and a disposable instrumented build."""
import argparse
from pathlib import Path
import re
import shutil
import subprocess
import sys

HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
SCENE = REPO / "src/UnphasedCore/Orrery/Scene"
RENDERER = SCENE.parent / "Renderer"
PACK = HERE.parent / "orrery"


def hook(path, pattern, code):
    """Fail if a production anchor changes. Never patch the checkout."""
    source = path.read_text(encoding="utf-8")
    updated, count = re.subn(pattern, lambda m: m[0] + code, source)
    if count != 1:
        raise ValueError(f"Review {path.name} probe anchor: {pattern}")
    path.write_text(updated, encoding="utf-8")


def instrument(output):
    """Extend the real renderer in a disposable copy. No probes ship in the dock."""
    renderer = output / "Orrery" / "Renderer"
    renderer.mkdir(parents=True)
    shutil.copyfile(RENDERER.parent.parent / "WindowsGpuRuntime.cs", output / "WindowsGpuRuntime.cs")
    for pattern in ("*.cs", "*.csproj", "*.rgba"):
        for path in RENDERER.glob(pattern):
            shutil.copyfile(path, renderer / path.name)
    (renderer.parent / "Scene").mkdir()
    for name in ("globe.wgsl", "ship.wgsl"):
        shutil.copyfile(SCENE / name, renderer.parent / "Scene" / name)
    project = renderer / "OrreryNative.csproj"
    shutil.copyfile(HERE / "probes/SceneChecks.cs", renderer / "SceneChecks.cs")
    commands = renderer / "Commands.cs"
    hook(commands, r'switch\s*\(command\.GetString\(\)\)\s*\{',
         '\ncase "regression": Regression(text!); break;')
    hook(commands, r'state\s*=\s*new\s*\{(?=\s*utc\s*,)', 'regressionStep,')
    scene = renderer / "Scene.cs"
    # Drag is rotation. Translate in the camera plane to probe lateral movement separately.
    hook(scene, r'focal\s*=\s*Min\([^;]+;', '''
        if (panOrigin != null)
            center -= (right * 80 - up * 40) * (depth / focal);''')
    hook(scene, r'points\.Clear\(\);', ' jupiterCasters.Clear();')
    hook(scene, r'shadows\.AddRange\([^;]+;', ' if (name == "Jupiter") jupiterCasters.Add(other);')
    return project


def run(host, option, log):
    for folder in ("orrery", "renderer"):
        for path in (host / folder).rglob("*"):
            if path.suffix.lower() == ".js" or path.name.lower().startswith(("clearscript", "newtonsoft.json")):
                raise RuntimeError(f"Unexpected native dock dependency: {path.name}")
    result = subprocess.run([host / "DockCheck.exe", option], cwd=host, timeout=90,
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    log.write_text(result.stdout, encoding="utf-8")
    print(result.stdout)
    result.check_returncode()
    if (len(re.findall(r"^WebGPU .+backend=6 pipelines", result.stdout, re.M)) < 2
            or "GPU unavailable" in result.stdout or result.stdout.count("Dock pass ") != 2):
        raise RuntimeError("Expected two successful Vulkan dock passes")
    if option == "--scene-regression" and (
            result.stdout.count("Scene pass ") != 2 or
            len(re.findall(r"^Scene GPU .+backend=6 globes [1-9]\d* readback [1-9]\d*", result.stdout, re.M)) != 2):
        raise RuntimeError("Expected regression results with Vulkan globe readback in both passes")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True, help="New directory for builds and logs")
    parser.add_argument("--plugin-root", type=Path, required=True, help="Plugin checkout providing DockCheck")
    parser.add_argument("--bridge-root", type=Path, required=True, help="Build-NativeOrrery output directory")
    args = parser.parse_args()
    output = args.output.resolve()
    dock = args.plugin_root.resolve() / "tools/OrreryVerification/DockCheck.csproj"
    bridge = args.bridge_root.resolve()
    if not dock.is_file() or not (bridge / "files.txt").is_file():
        parser.error("Build the native renderer and supply the matching plugin checkout")
    subprocess.run([sys.executable, PACK / "generate_native_catalogue.py", "--check"], check=True)
    output.mkdir(parents=True)
    host = output / "host"
    options = ["-c", "Release", "--artifacts-path", output / "build", "-v:q"]
    subprocess.run(["dotnet", "build", dock, *options, "-o", host], check=True)
    assets = host / "orrery"
    assets.mkdir()
    for name in ("states.bin", "models.bin", "glyphs.png", "earth-blue-marble.jpg"):
        shutil.copyfile(PACK / name, assets / name)
    shutil.copyfile(SCENE / "catalogue.json", assets / "catalogue.json")
    # Use the exact manifest from the release build for the first two dock lifetimes.
    (host / "renderer").mkdir()
    for line in (bridge / "files.txt").read_text(encoding="utf-8-sig").splitlines():
        source, relative = line.split("|")
        if relative != "renderer/" + Path(source).name:
            raise ValueError(f"Unexpected renderer manifest entry: {relative}")
        shutil.copyfile(source, host / relative)
    run(host, "--require-bridge", output / "release.log")

    probe = output / "probe"
    shutil.copytree(host, probe, ignore=shutil.ignore_patterns("renderer"))
    shutil.copyfile(HERE / "probes/positions.json", probe / "positions.json")
    project = instrument(output / "instrumented")
    subprocess.run(["dotnet", "publish", project, *options, "--no-self-contained",
                    "-p:WEBGPU=true", f"-p:BridgeRoot={bridge}/", "-o", probe / "renderer"], check=True)
    run(probe, "--scene-regression", output / "dock.log")


if __name__ == "__main__":
    main()
