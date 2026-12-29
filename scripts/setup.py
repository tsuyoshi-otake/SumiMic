"""Create a per-user x64 setup EXE from the Windows ZIP with NSIS 3.11."""
from pathlib import Path
import os
import re
import shutil
import subprocess
import tempfile
from zipfile import ZipFile

from build import BUILD, DIST, INSTALLER, INSTALLER_HASH, OUTPUT, ROOT, VERSION, WINDOWS, digest

SETUP = f"SumiMic-{VERSION}-Setup-x64.exe"


def stage(archive, dest):
    """Use a single explicit file list for installation and removal."""
    folders = {}
    size = 0
    with ZipFile(archive) as z:
        for entry in z.infolist():
            # Only admit the package layout and plain names used by build.py.
            if not re.fullmatch(r"SumiMic/(?:(?:driver|gpu|models|licenses)/)?[A-Za-z0-9_-][A-Za-z0-9_.-]*", entry.filename):
                raise ValueError(f"Unexpected archive member {entry.filename}")
            rel = entry.filename.removeprefix("SumiMic/")
            path = dest / "payload" / rel
            path.parent.mkdir(parents=True, exist_ok=True)
            with path.open("xb") as f, z.open(entry) as src:
                shutil.copyfileobj(src, f)
            folder, _, name = rel.rpartition("/")
            folders.setdefault(folder, []).append(name)
            size += entry.file_size

    root = dest / "payload"
    if digest(root / "driver" / INSTALLER) != INSTALLER_HASH:
        raise ValueError("Unexpected USBip setup hash")
    if not (root / "SumiMic.exe").is_file() or not (root / "licenses" / "USBip-win2.txt").is_file():
        raise ValueError("Incomplete SumiMic payload")
    for part in ("gpu/sumigpu.dll", "gpu/onnxruntime.dll", "gpu/DirectML.dll", "models/voice_gpu.onnx",
                 "models/multi_voice_gpu.onnx", "licenses/DirectML-LICENSE.txt", "licenses/ORT-DirectML-LICENSE.txt"):
        if not (root / part).is_file():
            raise ValueError(f"Missing GPU component {part}")
    if not re.fullmatch(r"\d+\.\d+\.\d+", VERSION):
        raise ValueError("Expected numeric major.minor.patch")
    install, remove = [], []
    for folder, names in sorted(folders.items()):
        suffix = "\\" + folder if folder else ""
        install.append(f'  SetOutPath "$INSTDIR{suffix}"')
        for name in sorted(names):
            install.append(f'  File "payload{suffix}\\{name}"')
            remove.append(f'  Delete "$INSTDIR{suffix}\\{name}"')
        if folder:
            remove.append(f'  RMDir "$INSTDIR{suffix}"')
    lines = [f'!define VERSION "{VERSION}"', f'!define SIZE_KIB {(size + 1023) // 1024}',
             "!macro InstallPayload", *install, "!macroend",
             "!macro UninstallPayload", *remove, "!macroend", ""]
    (dest / "payload.nsh").write_text("\n".join(lines), encoding="utf-8-sig")
    shutil.copyfile(WINDOWS / "App.ico", dest / "App.ico")
    script = (ROOT / "installer" / "SumiMic.nsi").read_text(encoding="utf-8")
    (dest / "SumiMic.nsi").write_text(script, encoding="utf-8-sig")


def main():
    BUILD.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(dir=BUILD) as temp:
        dest = Path(temp)
        stage(DIST / OUTPUT, dest)
        option = "/" if os.name == "nt" else "-"
        subprocess.run(["makensis", option + "WX", option + "V3", "SumiMic.nsi"], cwd=dest, check=True)
        package = dest / "SumiMic-Setup.exe"
        with package.open("rb") as f:
            f.seek(0x3C)
            f.seek(int.from_bytes(f.read(4), "little"))
            if f.read(6) != b"PE\x00\x00\x64\x86":
                raise ValueError("Expected Windows x64 setup")
        package.replace(DIST / SETUP)
    print(f"{digest(DIST / SETUP)}  {DIST / SETUP}")


if __name__ == "__main__":
    main()
