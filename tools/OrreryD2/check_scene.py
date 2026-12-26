# MPL-2.0
"""Run the shared scene checks in an isolated Windows Vulkan dock."""
import argparse
import json
import os
from pathlib import Path
import re
import shutil
import subprocess

HERE = Path(__file__).resolve().parent
REPO = HERE.parent.parent
SCENE = REPO / "src/UnphasedCore/Orrery/Scene"  # authoritative scene sources
PACK = HERE.parent / "orrery"                    # tools/orrery pack: models, states, textures


def instrument(source):
    """Expose the real scene functions to tests without shipping diagnostics."""
    probes = HERE / "probes"
    reference = json.loads((probes / "positions.json").read_text(encoding="utf-8"))
    script = (probes / "scene_checks.js").read_text(encoding="utf-8")
    script = script.replace("__POSITIONS__", json.dumps(reference))
    # Drag rotates the maintained scene. Exercise lateral projection independently
    # by translating the camera target in its own right/up plane before projection.
    edits = {
        "    bridge.postMessage({revision, state: {": "    bridge.postMessage({revision, state: {regressionStep,",
        "  const profiles = byId('profiles');": script + "\n  const profiles = byId('profiles');",
        "  function paintScene() {": "  function paintScene() {\n    jupiterCasters = [];",
        "    const axes = surfaceAxes(body, point, positions.get(earth));":
            "    if (body.name === 'Jupiter') jupiterCasters = casters.map(c => c.name).sort();\n"
            "    const axes = surfaceAxes(body, point, positions.get(earth));",
        "    const center = focusedPosition": "    let center = focusedPosition",
        "    function project(point) {":
            "    if (panOrigin) center = center.map((v, i) =>\n"
            "      v - (80 * right[i] - 40 * up[i]) * cameraDistance / focalLength);\n"
            "    function project(point) {",
    }
    for anchor, replacement in edits.items():
        if source.count(anchor) != 1:
            raise ValueError(f"Review scene probe anchor: {anchor}")
        source = source.replace(anchor, replacement)
    return source


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True, help="New directory for builds and logs")
    parser.add_argument("--plugin-root", type=Path, required=True, help="Plugin checkout providing DockCheck")
    parser.add_argument("--bridge-root", type=Path, required=True, help="Build-NativeOrrery output directory")
    args = parser.parse_args()
    output = args.output.resolve()
    dock = args.plugin_root.resolve() / "tools/OrreryD2/DockCheck.csproj"
    bridge = args.bridge_root.resolve()
    if not dock.is_file() or not (bridge / "atlas_d2.dll").is_file():
        parser.error("Build the native renderer and supply the matching plugin checkout")
    output.mkdir(parents=True)
    host = output / "host"
    options = ["-c", "Release", "--artifacts-path", output / "build", "-v:q"]
    subprocess.run(["dotnet", "build", dock, *options, "-o", host], check=True)
    subprocess.run(["dotnet", "publish", REPO / "src/UnphasedCore/Orrery/Renderer/OrreryNative.csproj",
                    *options, "--no-self-contained", "-p:D2=true", f"-p:BridgeRoot={bridge}/", "-o", host / "renderer"], check=True)
    assets = host / "orrery"
    assets.mkdir()
    for name in ("states.bin", "models.bin", "glyphs.png", "earth-blue-marble.jpg"):
        shutil.copyfile(PACK / name, assets / name)
    for name in ("catalogue.json", "saturn-ring-profile.js"):
        shutil.copyfile(SCENE / name, assets / name)
    source = (SCENE / "scene.js").read_text(encoding="utf-8")
    (assets / "scene.js").write_text(instrument(source), encoding="utf-8")
    result = subprocess.run([host / "DockCheck.exe", "--scene-regression"], cwd=host,
                            env=dict(os.environ, ORRERY_D2="vulkan"), timeout=90,
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    (output / "dock.log").write_text(result.stdout, encoding="utf-8")
    print(result.stdout)
    result.check_returncode()
    if (len(re.findall(r"^D2 .+backend=6 pipelines", result.stdout, re.M)) < 2
            or "GPU unavailable" in result.stdout or result.stdout.count("Scene pass ") != 2):
        raise RuntimeError("Expected two successful Vulkan dock passes")


if __name__ == "__main__":
    main()
