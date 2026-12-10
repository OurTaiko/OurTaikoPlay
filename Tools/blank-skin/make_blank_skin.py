"""Makes a blank stand-in for the game's skin: the same files and .meta files, every picture
fully transparent at its own size.

The game is built from the skin mounted at Assets/OurTaiko/DefaultSkin. Its scenes, prefabs,
clips and sprite atlases find each picture by the GUID in its .meta and read its slicing from
there, so a game built from this stand-in has every sprite it expects, drawn as nothing: a
client with no skin of its own, for a player to install a skin pack into
(Documentation/SkinPacks.md).

    python3 Tools/blank-skin/make_blank_skin.py Assets/OurTaiko/DefaultSkin <output> [--silence silent.ogg]

Sounds are replaced by the file --silence names (an Ogg Vorbis file of silence; this script
cannot encode one). Without it they are copied as they are, and the script says so.
"""
import argparse
import shutil
import struct
import sys
import zlib
from pathlib import Path

PNG_SIGNATURE = b"\x89PNG\r\n\x1a\n"


def chunk(kind: bytes, data: bytes) -> bytes:
    return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))


def blank_png(width: int, height: int) -> bytes:
    """An 8-bit RGBA picture of that size, every pixel transparent."""
    header = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)
    # Each row: filter type 0, then four zero bytes a pixel.
    rows = zlib.compress(bytes((1 + width * 4) * height), 9)
    return PNG_SIGNATURE + chunk(b"IHDR", header) + chunk(b"IDAT", rows) + chunk(b"IEND", b"")


def png_size(path: Path) -> tuple[int, int]:
    with path.open("rb") as file:
        head = file.read(24)
    if head[:8] != PNG_SIGNATURE or head[12:16] != b"IHDR":
        raise ValueError(f"{path} is not a PNG")
    return struct.unpack(">II", head[16:24])


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("skin", type=Path, help="the skin to stand in for")
    parser.add_argument("output", type=Path, help="where to write the blank skin (must not exist)")
    parser.add_argument("--silence", type=Path, help="an Ogg Vorbis file of silence, used for every sound")
    arguments = parser.parse_args()
    if arguments.output.exists():
        parser.error(f"{arguments.output} exists")
    silence = arguments.silence.read_bytes() if arguments.silence else None

    pictures = sounds = others = 0
    for source in sorted(arguments.skin.rglob("*")):
        relative = source.relative_to(arguments.skin)
        if source.is_dir() or relative.parts[0] == ".git" or source.name == ".DS_Store":
            continue
        target = arguments.output / relative
        target.parent.mkdir(parents=True, exist_ok=True)
        suffix = source.suffix.lower()
        if suffix == ".png":
            target.write_bytes(blank_png(*png_size(source)))
            pictures += 1
        elif suffix == ".ogg" and silence is not None:
            target.write_bytes(silence)
            sounds += 1
        else:
            shutil.copyfile(source, target)
            sounds += suffix == ".ogg"
            others += suffix != ".ogg"
    print(f"{pictures} pictures blanked, {others} other files copied.")
    print(f"{sounds} sounds " + ("replaced by silence." if silence is not None else "COPIED AS THEY ARE: pass --silence to replace them."))
    return 0


if __name__ == "__main__":
    sys.exit(main())
