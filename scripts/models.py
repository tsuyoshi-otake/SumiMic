"""Acquire the exact upstream ONNX models used by the Windows build."""
import hashlib
from pathlib import Path
import shutil
import tempfile
import urllib.request

ROOT = Path(__file__).resolve().parents[1]
DP = "https://huggingface.co/Ceva-IP/DPDFNet/resolve/dd6818d00f50c836fed43a6243ebe49116de5964/onnx/"
VOX = "https://huggingface.co/arbazsiddiqui/voxlock/resolve/2413b292bc2c337bfc19a9802aaf3e011e68e9c4/onnx/v2/"
MODELS = {
    "dpdfnet2_48khz_hr.onnx": (DP, "7f0575a5cec0ba4ffd8f8bd657e06d007e4ccdd955d76faab922b9d3291dc14b"),
    "enroll.onnx": (VOX, "81f305c9b7a32f13d1401f53bb4c6301826a607c9e807e60912f36ef1b9fae29"),
    "chunk_int8.onnx": (VOX, "c50ffdc8d723fd4f91cb08889f3d0143491f95967b705f35c444a0b4afe88172"),
}

def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()

def verify(path):
    if digest(path) != MODELS[path.name][1]:
        raise ValueError(f"Unexpected SHA-256 for {path}. Check its source and move the file before retrying.")

def prepare(folder=ROOT / "models"):
    folder.mkdir(parents=True, exist_ok=True)
    for name, (base, _) in MODELS.items():
        dst = folder / name
        if not dst.is_file():
            print(f"Downloading {name}", flush=True)
            with tempfile.TemporaryDirectory(dir=folder) as tmp:
                path = Path(tmp) / name
                with urllib.request.urlopen(base + name, timeout=120) as response, path.open("wb") as f:
                    shutil.copyfileobj(response, f)
                verify(path)
                path.replace(dst)
        verify(dst)
        print(f"Verified {name}", flush=True)

if __name__ == "__main__":
    prepare()
