"""Copy Loot Ledger's item icons out of your own PoE2 install.

Reads default-art.json and the art paths the plugin noted while you played
(config/art.json), and writes small PNGs to the plugin's icons folder.
Nothing is downloaded. Needs: pip install pyooz==0.0.8 Pillow==13.0.0
"""

import argparse
import json
import struct
import sys
from io import BytesIO
from pathlib import Path

from PIL import Image

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent


def find_gamehelper():
    # cloned into GameHelper2/Plugins/LootLedger, or next to a GameHelper2 folder
    for gh in (ROOT.parents[1], ROOT.parent / "GameHelper2"):
        if (gh / "tools" / "export_game_data.py").exists():
            return gh
    return ROOT.parent / "GameHelper2"



def load_index(root, unpack_bundle):
    index = unpack_bundle(root / "_.index.bin")
    bundles, pos = [], 4
    for _ in range(struct.unpack_from("<I", index)[0]):
        length = struct.unpack_from("<I", index, pos)[0]
        bundles.append(index[pos + 4:pos + 4 + length].decode())
        pos += length + 8
    count = struct.unpack_from("<I", index, pos)[0]
    files = {key: (b, off, size) for key, b, off, size in struct.iter_unpack("<QIII", index[pos + 4:pos + 4 + 20 * count])}
    return bundles, files


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("game_dir", type=Path, help="PoE2 install folder, the one with Bundles2 in it")
    parser.add_argument("--gamehelper", type=Path, default=find_gamehelper(), help="GameHelper2 clone (for its bundle reader)")
    parser.add_argument("--plugin", type=Path, help="installed plugin folder (default: the Release build in the clone)")
    parser.add_argument("--size", type=int, default=32, help="icon size in pixels")
    args = parser.parse_args()

    sys.path.insert(0, str(args.gamehelper / "tools"))
    from export_game_data import path_hash, unpack_bundle

    plugin = args.plugin or args.gamehelper / "GameHelper/bin/Release/net10.0-windows/win-x64/Plugins/LootLedger"
    art = json.loads((ROOT / "default-art.json").read_text(encoding="utf-8"))
    learned = plugin / "config" / "art.json"
    if learned.exists():
        art.update(json.loads(learned.read_text(encoding="utf-8")))

    root = (args.game_dir / "Bundles2").resolve()
    bundles, files = load_index(root, unpack_bundle)
    out = plugin / "icons"
    out.mkdir(parents=True, exist_ok=True)
    done, missing = 0, []
    for name, path in sorted(art.items()):
        entry = files.get(path_hash(path.lower()))
        if entry is None:
            missing.append(name)
            continue
        bundle, offset, size = entry
        bundle_path = (root / (bundles[bundle] + ".bundle.bin")).resolve()
        if not bundle_path.is_relative_to(root):
            raise ValueError(f"Bad bundle path {bundle_path}")
        with Image.open(BytesIO(unpack_bundle(bundle_path, offset, size)), formats=["DDS"]) as img:
            icon = img.convert("RGBA")
            icon.thumbnail((args.size, args.size), Image.LANCZOS)
            icon.save(out / (Path(path).stem.lower() + ".png"))
        done += 1

    print(f"Wrote {done} icons to {out}")
    if missing:
        print("Not found in the game files: " + ", ".join(missing))


if __name__ == "__main__":
    main()
