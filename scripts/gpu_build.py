"""Bundle DirectML and its matching ONNX Runtime separately from the CPU build."""
from pathlib import Path
import shutil
import tempfile
import urllib.request
from zipfile import ZipFile

from models import digest


def package(cache: Path, name: str, version: str, sha256: str):
    stem = f"{name}.{version}"
    target = cache / (stem + ".nupkg")
    if not target.exists():
        url = f"https://api.nuget.org/v3-flatcontainer/{name}/{version}/{target.name}"
        with tempfile.TemporaryDirectory(dir=cache) as tmp:
            path = Path(tmp) / target.name
            with urllib.request.urlopen(url, timeout=180) as response, path.open("wb") as f:
                shutil.copyfileobj(response, f)
            if digest(path) != sha256:
                raise ValueError(f"Unexpected {stem} package")
            path.replace(target)
    if digest(target) != sha256:
        raise ValueError(f"Unexpected {stem} package")
    return ZipFile(target)


def prepare_gpu(cache: Path, dest: Path, zig, run):
    cache.mkdir(parents=True, exist_ok=True)
    include = dest / "include"
    include.mkdir()
    with package(cache, "microsoft.ml.onnxruntime.directml", "1.24.4",
                 "57e9f11b73437bef7a309496135d4c1f96b1a8e9ddba60013fa27bfc1d788681") as ort, \
         package(cache, "microsoft.ai.directml", "1.15.4",
                 "4e7cb7ddce8cf837a7a75dc029209b520ca0101470fcdf275c1f49736a3615b9") as dml:
        for name in ("onnxruntime_c_api.h", "onnxruntime_ep_c_api.h"):
            (include / name).write_bytes(ort.read("build/native/include/" + name))
        for name in ("onnxruntime.dll", "onnxruntime_providers_shared.dll"):
            (dest / name).write_bytes(ort.read("runtimes/win-x64/native/" + name))
        (dest / "DirectML.dll").write_bytes(dml.read("bin/x64-win/DirectML.dll"))
        for archive, label, license_file in [(ort, "ORT-DirectML", "LICENSE"), (dml, "DirectML", "LICENSE.txt")]:
            (dest / f"{label}-LICENSE.txt").write_bytes(archive.read(license_file))
            (dest / f"{label}-NOTICES.txt").write_bytes(archive.read("ThirdPartyNotices.txt"))

    obj = dest / "sumigpu.obj"
    run(*zig, "cc", "-target", "x86_64-windows-gnu", "-O2", "-I", include,
        "-ffreestanding", "-fno-stack-protector", "-c", "native/sumigpu.c", "-o", obj)
    run(*zig, "lld-link", "/dll", "/noentry", "/machine:x64", "/dynamicbase", "/nxcompat",
        "/out:" + str(dest / "sumigpu.dll"), obj)
