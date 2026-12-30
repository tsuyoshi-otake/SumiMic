"""Create a per-user x64 setup EXE from the Windows ZIP with NSIS 3.11."""
from pathlib import Path
import json
import os
import re
import shutil
import subprocess
import tempfile
from zipfile import ZipFile

from models import MODELS
from build import BUILD, DIST, INSTALLER, INSTALLER_HASH, OUTPUT, ROOT, VERSION, WINDOWS, digest

SETUP = f"SumiMic-{VERSION}-Setup-x64.exe"


# English is the fallback for Windows display languages without a catalog.
LANGUAGES = dict(en="English", ja="Japanese", zh="SimpChinese", ko="Korean", es="Spanish",
                 vi="Vietnamese", th="Thai", fr="French", de="German", ru="Russian")


def setup_languages(dest):
    lines = [f'!insertmacro MUI_LANGUAGE "{name}"' for name in LANGUAGES.values()]
    select = ['!macro UsePreferredLanguage', '  ReadRegStr $0 HKCU "${SETTINGS}" "Language"']
    # NSIS substitutes these values at compile time or at run time. A
    # translation must not drop e.g. the selected ID or the reboot status.
    placeholders = re.compile(r"\$(?:\{\w+\}|\w+|\\[rn])")
    reference = None
    for code, name in LANGUAGES.items():
        path = ROOT / "installer" / "Locales" / f"{code}.json"
        strings = json.loads(path.read_text(encoding="utf-8"))
        if reference is None:
            reference = strings
        if reference.keys() != strings.keys():
            raise ValueError(f"Incomplete setup language {code}")
        lang = "${LANG_" + name.upper() + "}"
        select.extend([f'  StrCmp $0 "{code}" 0 +2', f'  StrCpy $LANGUAGE {lang}'])
        for key, text in strings.items():
            if not text or any(c in text for c in '"\r\n') or not key.isalnum():
                raise ValueError(f"Invalid setup string {code}/{key}")
            if sorted(placeholders.findall(text)) != sorted(placeholders.findall(reference[key])):
                raise ValueError(f"Changed setup placeholders {code}/{key}")
            lines.append(f'LangString Ui{key} {lang} "{text}"')
    lines.extend([*select, "!macroend", ""])
    (dest / "languages.nsh").write_text("\n".join(lines), encoding="utf-8-sig")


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
    if digest(root / "models/noise_gpu.onnx") != MODELS["dpdfnet2_48khz_hr.onnx"][1]:
        raise ValueError("Unexpected DPDFNet2 GPU model")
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
    setup_languages(dest)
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
