# SPDX-License-Identifier: MPL-2.0
"""Check managed Release inputs and outputs using two isolated Git exports."""
from hashlib import sha256
from pathlib import Path
from subprocess import check_output, run
from tempfile import TemporaryDirectory
import json
import os

ROOT = Path(__file__).resolve().parents[1]
PROJECT = Path("src/UnphasedCore")


def git(*args):
    return check_output(["git", *args], cwd=ROOT)


def export(root, folder, crlf):
    check_output(["git", "-c", f"core.autocrlf={str(crlf).lower()}", "-c", "core.eol=lf",
                  "checkout-index", "--all", f"--prefix={folder.as_posix()}/"], cwd=root)


def build(folder, crlf):
    export(ROOT, folder, crlf)
    run(["dotnet", "build", str(PROJECT), "-c", "Release", "-p:UnphasedRelease=true", "--nologo"],
        cwd=folder, check=True, env={**os.environ, "NUGET_PACKAGES": str(folder / "packages")})
    output = folder / PROJECT / "bin/Release/net8.0"
    return {ext: sha256((output / f"UnphasedCore.{ext}").read_bytes()).hexdigest()
            for ext in ("dll", "pdb")}


def check_conversion():
    # Compare Git clean-filter object IDs in memory. No staging or object writes.
    def object_id(data, *options):
        return check_output(["git", "-c", "core.autocrlf=true", "hash-object",
                             *options, "--stdin"], input=data, cwd=ROOT)

    text = b"\xef\xbb\xbfalpha\r\nbeta\ngamma"
    binary = b"\x00\r\n\xff\n"
    for path, data, expected in (
        ("src/UnphasedCore/Terrain/Sample.cs", text, text.replace(b"\r\n", b"\n")),
        ("tools/sample.json", b"{}\r\n", b"{}\n"),
        ("src/UnphasedCore/Terrain/Sample.wgsl", b"// shader\n", b"// shader\n"),
        ("tools/saturn-sample.bin", binary, binary),
    ):
        if object_id(data, "--path=" + path) != object_id(expected, "--no-filters"):
            raise SystemExit(f"Unexpected conversion for {path}")


def main():
    check_conversion()
    with TemporaryDirectory() as temp:
        lf, crlf = Path(temp) / "lf", Path(temp) / "other-path"
        left, right = build(lf, False), build(crlf, True)
        print("LF", left, "CRLF", right)
        # Exercise the same export with an unpinned control outside the project's rules.
        control = Path(temp) / "control"
        run(["git", "init", "-q", str(control)], check=True)
        (control / "sample.txt").write_bytes(b"one\ntwo\n")
        run(["git", "-c", "core.autocrlf=false", "add", "sample.txt"], cwd=control, check=True)
        for folder, mode in ((lf, False), (crlf, True)):
            export(control, folder / "control", mode)
            expected = b"one\r\ntwo\r\n" if mode else b"one\ntwo\n"
            if (folder / "control/sample.txt").read_bytes() != expected:
                raise SystemExit("Unexpected conversion of unpinned control")
            if (folder / "README.md").read_bytes() != git("show", ":README.md"):
                raise SystemExit("Checkout changed README.md")
        if left != right:
            raise SystemExit("Release DLL or portable PDB differs across checkout styles")
        # Compare actual inputs to Git bytes, including BOM and final newline.
        for name in git("ls-files", "src/UnphasedCore/*.cs", "src/UnphasedCore/Terrain/*.wgsl",
                        "tools/*.json", "tools/saturn-*.bin").decode().splitlines():
            if "/Renderer/" in name or (name.startswith("tools/") and name.count("/") != 1):
                continue
            original = git("show", ":" + name)
            if name.endswith(".json"):
                json.loads(original)
            if any((root / name).read_bytes() != original for root in (lf, crlf)):
                raise SystemExit(f"Checkout changed {name}")


if __name__ == "__main__":
    main()
