# This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
"""Read one surface from the same indexed JPEG pack as the native plugin."""
from functools import lru_cache
import json
from pathlib import Path

PACK = Path(__file__).resolve().parent / "orrery"
SCENE = Path(__file__).resolve().parent.parent / "src" / "UnphasedCore" / "Orrery" / "Scene"


@lru_cache(maxsize=1)
def catalogue():
    # The authoritative catalogue lives in src/UnphasedCore/Orrery/Scene (UPN-304.12).
    # Packaged bundles stage a copy into orrery/; repository checkouts read the
    # authoritative source directly. The generated tools/orrery/catalogue.json duplicate
    # is eliminated (UPN-304.6 AC12 Phase 1).
    path = PACK / "catalogue.json"
    if not path.is_file():
        path = SCENE / "catalogue.json"
    return json.loads(path.read_bytes())


def map_width(body):
    return catalogue()["jpegWidths"][body.capitalize()]


def map_bytes(body):
    start, size = catalogue()["assets"][body.capitalize()]
    with (PACK / "models.bin").open("rb") as stream:
        stream.seek(start)
        data = stream.read(size)
    if len(data) != size or not data.startswith(b"\xff\xd8"):
        raise ValueError(f"Invalid bundled map for {body}")
    return data


def verify_pack(repo):
    """Fail packaging if a plugin input changed without regenerating the shared pack.

    Covers the full catalogue asset set (UPN-304.6 AC12 Phase 1), including the GLB
    spacecraft models, using the same source resolution as build/Build-SharedMaps.ps1.
    """
    index = catalogue()
    with (PACK / "models.bin").open("rb") as stream:
        for name, (start, size) in index["assets"].items():
            key = name.lower()
            if name in {"Uranus", "Neptune"}:
                source = repo / "tools" / ("2k_" + key + ".jpg")
            elif name in {"Io", "Europa", "Ganymede", "Callisto", "Enceladus", "Titan"}:
                source = repo / "assets/atlas" / (key + ".jpg")
            elif name in {"New Horizons", "Pioneer", "Voyager"}:
                source = repo / "assets/plugin-orrery" / (key + ".glb")
            else:
                source = repo / "assets/plugin-orrery" / (key + ".jpg")
            stream.seek(start)
            if stream.read(size) != source.read_bytes():
                raise ValueError(
                    f"Shared pack is stale for {name}; rebuild with build/Build-SharedMaps.ps1 "
                    "and sync the authoritative Scene catalogue (UPN-304.12)")
