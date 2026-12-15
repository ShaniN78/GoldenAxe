"""Prepare the desktop game's data for the browser without native runtime codecs."""
from pathlib import Path
import shutil
import struct
import subprocess
import zipfile

from PIL import Image

HERE = Path(__file__).resolve().parent
ASSETS = HERE.parent / "GoldenAxe" / "Assets" / "GoldenAxe"
WEB = HERE / "wwwroot"
DECODE = """process.stdout.write(require('zlib').brotliDecompressSync(
    require('fs').readFileSync(0)))"""

for name in ("NOTICE.txt", "title.png"):
    shutil.copy(ASSETS / name, WEB)
shutil.copytree(ASSETS / "audio", WEB / "audio", dirs_exist_ok=True)

with zipfile.ZipFile(HERE / "data.zip", "w", zipfile.ZIP_DEFLATED) as bundle:
    for asset in sorted(ASSETS.iterdir()):
        if asset.suffix == ".png":
            with Image.open(asset) as image:
                header = struct.pack("<II", *image.size)
                bundle.writestr(asset.name, header + image.convert("RGBA").tobytes())
        elif asset.suffix == ".br":
            data = subprocess.check_output(["node", "-e", DECODE], input=asset.read_bytes())
            bundle.writestr(asset.stem, data)
