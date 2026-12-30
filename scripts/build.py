"""Build the portable Windows x64 archive with .NET 10, Python 3.11+ ziglang and onnx."""
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import shutil
import urllib.request
from zipfile import ZipFile, ZIP_DEFLATED
from xml.etree import ElementTree
from gpu_build import prepare_gpu
from gpu_models import export_voice
from optimize_voice import time_major
from models import MODELS, ROOT, digest, prepare, verify

os.chdir(ROOT)
BUILD, DIST = ROOT / "build", ROOT / "dist"
WINDOWS = ROOT / "src" / "Windows"
VERSION = ElementTree.parse(WINDOWS / "SumiMic.csproj").findtext("PropertyGroup/Version")
OUTPUT = f"SumiMic-{VERSION}-Windows-x64.zip"
INSTALLER = "USBip-0.9.8.1-x64.exe"
RELEASE = "https://github.com/vadimgrn/usbip-win2/releases/download/v.0.9.8.1/"
INSTALLER_HASH = "38cad6d4432b52d5bb9409d9ad03b72fdffc4ada4cd3a48fbeca1a2752a8518a"
ZIG = [sys.executable, "-m", "ziglang"]


def run(*args):
    subprocess.run(args, check=True)


def driver_package():
    # Bundle the upstream setup unchanged. Never run it here.
    folder = BUILD / "driver"
    folder.mkdir(exist_ok=True)
    installer = folder / INSTALLER
    if not installer.exists():
        with tempfile.TemporaryDirectory(dir=folder) as tmp:
            path = Path(tmp) / INSTALLER
            with urllib.request.urlopen(RELEASE + INSTALLER, timeout=120) as response, path.open("wb") as f:
                shutil.copyfileobj(response, f)
            if digest(path) != INSTALLER_HASH:
                raise ValueError("USBip setup SHA-256 mismatch")
            path.replace(installer)
    if digest(installer) != INSTALLER_HASH:
        raise ValueError("USBip setup SHA-256 mismatch")
    return installer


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
    installer = driver_package()
    run(*ZIG, "cc", "-target", "x86_64-windows-gnu", "-c", "native/sumidsp.S", "-o", "build/sumidsp.obj")
    run(*ZIG, "lld-link", "/dll", "/noentry", "/machine:x64", "/dynamicbase", "/nxcompat",
        "/def:native/sumidsp.def", "/out:build/sumidsp.dll", "build/sumidsp.obj")
    with tempfile.TemporaryDirectory(dir=BUILD) as temp:
        gpu = Path(temp) / "gpu"
        gpu.mkdir()
        prepare_gpu(BUILD / "gpu", gpu, ZIG, run)
        out = Path(temp) / "app"
        run("dotnet", "publish", WINDOWS, "-c", "Release", "-r", "win-x64", "--self-contained", "true",
            "-p:PublishSingleFile=true", "-p:IncludeNativeLibrariesForSelfExtract=false",
            "-p:UsedAvaloniaProducts=", "-p:DebugType=None", "-o", out)
        for filename in MODELS:
            verify(out / "models" / filename)
        originals = out / "models"
        chunks = ("chunk_int8.onnx", "multi_chunk_int8.onnx")
        packed = Path(temp) / "packed"
        packed.mkdir()
        gpu_models = [packed / "voice_gpu.onnx", packed / "multi_voice_gpu.onnx"]
        for name, target in zip(chunks, gpu_models, strict=True):
            time_major(originals / name, Path(temp) / name)
            export_voice(Path(temp) / name, target)
        # DPDFNet2 already uses standard FP32 ONNX operators. The ORT file
        # optimized for the CPU runtime cannot be used by the DirectML build.
        gpu_models.append(packed / "noise_gpu.onnx")
        shutil.copyfile(originals / "dpdfnet2_48khz_hr.onnx", gpu_models[-1])
        run("dotnet", "run", "--project", "scripts/OrtPack", "-c", "Release", "--",
            packed, "--voice-references", originals,
            *((Path(temp) if name in chunks else originals) / name for name in MODELS))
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
            for f in sorted(gpu.glob("*.dll")):
                z.write(f, "SumiMic/gpu/" + f.name)
            for f in sorted(gpu.glob("*.txt")):
                z.write(f, "SumiMic/licenses/" + f.name)
            sums = []
            models = [packed / Path(name).with_suffix(".ort") for name in MODELS]
            for model in models + gpu_models:
                z.write(model, "SumiMic/models/" + model.name)
                sums.append(f"{digest(model)}  {model.name}\n")
            z.writestr("SumiMic/models/SHA256SUMS.txt", "".join(sums))
            z.write(installer, "SumiMic/driver/" + installer.name)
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
