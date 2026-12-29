"""Build the portable Windows x64 archive with .NET 10, Python 3.11+ and ziglang 0.14.1."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
from zipfile import ZipFile, ZIP_DEFLATED
from models import MODELS, ROOT, digest, prepare, verify

os.chdir(ROOT)
BUILD, DIST = ROOT / "build", ROOT / "dist"
WINDOWS = ROOT / "src" / "Windows"
OUTPUT = "SumiMic-0.3.0-Windows-x64.zip"
ZIG = [sys.executable, "-m", "ziglang"]


def run(*args):
    subprocess.run(args, check=True)


def notices():
    assets = json.loads((WINDOWS / "obj/project.assets.json").read_text(encoding="utf-8-sig"))
    caches = [Path(p) for p in assets["packageFolders"]]
    for label, package, names in [
        ("ONNX-Runtime", "microsoft.ml.onnxruntime", ["LICENSE", "ThirdPartyNotices.txt"]),
        ("DOTNET", "microsoft.netcore.app.runtime.win-x64", ["LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"]),
        ("Tensors", "system.numerics.tensors", ["LICENSE.TXT", "THIRD-PARTY-NOTICES.TXT"]),
        ("SkiaSharp-HarfBuzzSharp", "skiasharp.nativeassets.win32", ["LICENSE.txt", "THIRD-PARTY-NOTICES.txt"]),
        ("ANGLE", "avalonia.angle.windows.natives", ["LICENSE"]),
    ]:
        # Runtime packs are resolved by the SDK, separate from PackageReferences.
        if label == "DOTNET":
            packs = assets["project"]["frameworks"]["net10.0"].get("downloadDependencies", [])
            versions = [d["version"].strip("[]()").split(",")[0] for d in packs
                        if d["name"].lower() == package]
            folders = [c / package / v for c in caches for v in versions]
            runtimes = subprocess.check_output(["dotnet", "--list-runtimes"], text=True)
            for line in runtimes.splitlines():
                if line.startswith("Microsoft.NETCore.App 10."):
                    runtime = Path(line.split("[", 1)[1].split("]")[0])
                    version = line.split()[1]
                    folders.append(runtime.parents[1] / "packs" / "Microsoft.NETCore.App.Runtime.win-x64" / version)
                    folders.extend(c / package / version for c in caches)
        else:
            rel = next(info["path"] for info in assets["libraries"].values()
                       if info.get("path", "").startswith(package + "/"))
            folders = [c / rel for c in caches]
        folder = next(d for d in folders if (d/names[0]).is_file())
        for n in names:
            suffix = "LICENSE" if n.startswith("LICENSE") else "NOTICES"
            yield folder / n, f"licenses/{label}-{suffix}.txt"


def main():
    BUILD.mkdir(exist_ok=True)
    DIST.mkdir(exist_ok=True)
    prepare()
    run(*ZIG, "cc", "-target", "x86_64-windows-gnu", "-c", "native/sumidsp.S", "-o", "build/sumidsp.obj")
    run(*ZIG, "lld-link", "/dll", "/noentry", "/machine:x64", "/dynamicbase", "/nxcompat",
        "/def:native/sumidsp.def", "/out:build/sumidsp.dll", "build/sumidsp.obj")
    with tempfile.TemporaryDirectory(dir=BUILD) as temp:
        out = Path(temp) / "app"
        run("dotnet", "publish", WINDOWS, "-c", "Release", "-r", "win-x64", "--self-contained", "true",
            "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=false",
            "-p:UsedAvaloniaProducts=", "-p:DebugType=None", "-o", out)
        for filename in MODELS:
            verify(out / "models" / filename)
        for filename in ("SumiMic.exe", "sumidsp.dll", "onnxruntime.dll", "libSkiaSharp.dll",
                         "libHarfBuzzSharp.dll", "av_libglesv2.dll"):
            with (out / filename).open("rb") as f:
                assert f.read(2) == b"MZ", filename
                f.seek(0x3c)
                f.seek(int.from_bytes(f.read(4), "little"))
                assert f.read(6) == b"PE\0\0\x64\x86", filename
        if digest(out / "sumidsp.dll") != digest(BUILD / "sumidsp.dll"):
            raise RuntimeError("Wrong DSP library")
        archive = Path(temp) / OUTPUT
        with ZipFile(archive, "w", compression=ZIP_DEFLATED, compresslevel=6) as z:
            for f in sorted(out.glob("*")):
                if f.suffix.lower() in (".exe", ".dll"):
                    z.write(f, "SumiMic/" + f.name)
            for name in MODELS:
                z.write(out / "models" / name, "SumiMic/models/" + name)
            for f in sorted((ROOT / "licenses").glob("*.txt")):
                z.write(f, "SumiMic/licenses/" + f.name)
            for f, rel in notices():
                z.write(f, "SumiMic/" + rel)
            text = (ROOT / "START.txt").read_text(encoding="utf-8")
            z.writestr("SumiMic/START.txt", text.replace("\n", "\r\n").encode("utf-8-sig"))
        with ZipFile(archive) as z:
            if z.testzip() is not None:
                raise RuntimeError("Corrupt ZIP")
        archive.replace(DIST / OUTPUT)
    print(f"{digest(DIST / OUTPUT)}  {DIST / OUTPUT}")


if __name__ == "__main__":
    main()
