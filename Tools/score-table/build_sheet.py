"""Builds Assets/OurTaiko/DefaultSkin/Graphics/song_select/score_table/score_table.png, the sheet ScoreTableView slices.

    uv run --python 3.11 --with realesrgan-ncnn-py --with pillow --with numpy \
        python Tools/score-table/build_sheet.py <3_SongSelect folder> [<folder for the steps>]

<3_SongSelect folder> is a 1280x720 skin's: its Table/0-5.png are the six score boards (Easy, Normal,
Hard, Oni, Ura, Oni + Ura), each a whole canvas with the board at (17, 211). Each board is

  1. cropped to its ink (212x124);
  2. cleared of what is too small to enlarge well: its seven score rank icons, its three crowns
     and the two sparkles beside the highest rank (the course mark stays);
  3. enlarged four times with Real-ESRGAN's anime model, and resampled to three times the original,
     which is twice the size the game draws it at;
  4. given the game's own rank icons and crowns (Assets/OurTaiko/DefaultSkin/Graphics), scaled down to where the
     small ones were, and two sparkles drawn anew.

The sheet (1924x756, the numbers ScoreTableView.Sheet* repeat): boards 636x372 at
(2 + 640 * column, 2 + 376 * row), three to a row. With a second folder, the boards after steps 2
and 3 are left there to look at.
"""
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter
from realesrgan_ncnn_py import Realesrgan

ART = Path(__file__).resolve().parents[2] / "Assets/OurTaiko/DefaultSkin/Graphics"
BOARD = (17, 211, 17 + 212, 211 + 124)
# The background is a vertical gradient under a triangle pattern that repeats every PERIOD px
# across, so what an icon hides is what lies PERIOD px to its left and right.
PERIOD = 26
# In the skin's pixels, as (left, top, right, bottom), right and bottom excluded.
# The rank icons with a margin of 2 px (1 px for Kiwami).
RANKS = [
    (136, 12, 163, 37),                                              # Kiwami
    (13, 36, 40, 63), (74, 36, 102, 63), (136, 36, 164, 63),         # gold, pink, purple Miyabi
    (12, 61, 39, 87), (74, 61, 101, 87), (136, 61, 163, 87),         # white, bronze, silver Sui
]
# The crowns with a 1 px margin, inside the pale bar they sit on (it is as even across as the
# background, so the same fill serves); the first one stops short of the bar's round end.
CROWNS = [(15, 89, 38, 110), (76, 89, 100, 110), (138, 89, 162, 110)]   # clear, full combo, donderful
# The sparkles with their glow.
SPARKLES = [(124, 7, 139, 22), (160, 27, 175, 42)]
# Not background either, so never copied from: the course mark on its white bar, the faint bars
# right of the last column, the round ends of the crowns' bar and what lies outside them, and
# the board's frame.
FIXTURES = [(0, 0, 110, 38), (158, 52, 181, 71), (0, 86, 23, 114), (189, 86, 212, 114)]
FRAME = 6

# On the finished board, in sheet pixels (three to a skin pixel): where the middle of each icon's
# black outline goes, as measured on the skin's own icons (darker than the limit given), and the
# size its whole cell is scaled to (the game's rank icons are 208 px cells, its crowns 168 px
# ones), which makes the outlines as large as the skin's.
SCALE = 3
RANK_ICONS = [   # file under ART, the outline's middle
    ("game/rank_result_anim/s86.png", 448.5, 72),                                 # Kiwami
    ("game/rank_result_anim/s80.png", 78, 148.5), ("game/rank_result_anim/s82.png", 264, 148.5),
    ("game/rank_result_anim/s84.png", 450, 144),                                  # Miyabi
    ("game/rank_result_anim/s74.png", 78, 222), ("game/rank_result_anim/s76.png", 262.5, 223.5),
    ("game/rank_result_anim/s78.png", 448.5, 223.5),                              # Sui
]
RANK_CELL, RANK_DARK = 84, 70
CROWN_ICONS = [("result/crown/crown_clear.png", 78), ("result/crown/crown_fc.png", 264), ("result/crown/crown_dfc.png", 448.5)]
CROWN_Y, CROWN_CELL, CROWN_DARK = 297, 69, 90
# The sparkles' middles and how far their four points reach.
SPARKLE_AT = [(393, 43), (500, 102)]
SPARKLE_REACH = 14


def clear_icons(board: Image.Image) -> Image.Image:
    pixels = np.asarray(board.convert("RGBA")).astype(np.float64)
    height, width = pixels.shape[:2]
    hidden = np.zeros((height, width), bool)
    for left, top, right, bottom in RANKS + CROWNS + SPARKLES:
        hidden[top:bottom, left:right] = True
    usable = ~hidden
    for left, top, right, bottom in FIXTURES:
        usable[top:bottom, left:right] = False
    usable[:, :FRAME] = usable[:, width - FRAME:] = False
    result = pixels.copy()
    for y, x in zip(*np.nonzero(hidden)):
        # The nearest background a whole number of periods away on each side; between the two,
        # the nearer counts for more, which carries a board's sideways gradient across the gap.
        found = []
        for step in (-PERIOD, PERIOD):
            at = x + step
            while 0 <= at < width and not usable[y, at]:
                at += step
            if 0 <= at < width:
                found.append((abs(at - x), pixels[y, at]))
        if len(found) == 2:
            (near, a), (far, b) = found
            result[y, x] = (a * far + b * near) / (near + far)
        elif found:
            result[y, x] = found[0][1]
    return Image.fromarray(np.clip(result + 0.5, 0, 255).astype(np.uint8), "RGBA")


def enlarge(upscaler: Realesrgan, board: Image.Image) -> Image.Image:
    alpha = board.getchannel("A")
    # The model takes no alpha: the colours go over black (the frame is black, so the edge keeps
    # its colour) and the coverage is enlarged as a picture of its own.
    colours = Image.new("RGB", board.size, (0, 0, 0))
    colours.paste(board, mask=alpha)
    large = upscaler.process_pil(colours).convert("RGB")
    large.putalpha(upscaler.process_pil(alpha.convert("RGB")).convert("L"))
    return large


def place(board: Image.Image, path: str, cell: int, dark: int, x: float, y: float) -> None:
    """Puts an icon on the board, its cell scaled to `cell` px across, its outline's middle at (x, y)."""
    icon = Image.open(ART / path).convert("RGBA")
    scale = cell / icon.width
    icon = icon.resize((round(icon.width * scale), round(icon.height * scale)), Image.LANCZOS)
    pixels = np.asarray(icon)
    # The outline: opaque and darker than `dark` in every channel.
    rows, columns = np.nonzero((pixels[..., 3] > 128) & (pixels[..., :3].max(axis=2) < dark))
    board.alpha_composite(icon, (round(x - (columns.min() + columns.max() + 1) / 2), round(y - (rows.min() + rows.max() + 1) / 2)))


def sparkle(board: Image.Image, x: float, y: float) -> None:
    """A white four-pointed star with sides bowed inwards, over a soft warm glow."""
    over = 4   # drawn larger and scaled down, for smooth edges
    size = SPARKLE_REACH * 4
    glow = Image.new("RGBA", (size, size), (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse([size * 0.22, size * 0.22, size * 0.78, size * 0.78], fill=(255, 236, 170, 150))
    glow = glow.filter(ImageFilter.GaussianBlur(SPARKLE_REACH * 0.4))
    big = Image.new("RGBA", (size * over, size * over), (0, 0, 0, 0))
    centre, reach = size * over / 2, SPARKLE_REACH * over
    points = []
    for step in range(64):
        angle = step * np.pi / 32
        # An astroid: |x|^(2/3) + |y|^(2/3) = reach^(2/3).
        points.append((centre + reach * np.cos(angle) ** 3, centre + reach * np.sin(angle) ** 3))
    ImageDraw.Draw(big).polygon(points, fill=(255, 255, 255, 255))
    glow.alpha_composite(big.resize((size, size), Image.LANCZOS))
    board.alpha_composite(glow, (round(x - size / 2), round(y - size / 2)))


def main() -> None:
    source = Path(sys.argv[1])
    steps = Path(sys.argv[2]) if len(sys.argv) > 2 else None
    out = ART / "song_select/score_table/score_table.png"
    upscaler = Realesrgan(gpuid=0, model=2)
    sheet = Image.new("RGBA", (1924, 756), (0, 0, 0, 0))
    for index in range(6):
        cleared = clear_icons(Image.open(source / "Table" / f"{index}.png").convert("RGBA").crop(BOARD))
        large = enlarge(upscaler, cleared)
        board = large.resize((cleared.width * SCALE, cleared.height * SCALE), Image.LANCZOS)
        for path, x, y in RANK_ICONS:
            place(board, path, RANK_CELL, RANK_DARK, x, y)
        for path, x in CROWN_ICONS:
            place(board, path, CROWN_CELL, CROWN_DARK, x, CROWN_Y)
        for x, y in SPARKLE_AT:
            sparkle(board, x, y)
        if steps:
            steps.mkdir(parents=True, exist_ok=True)
            cleared.save(steps / f"cleared{index}.png")
            large.save(steps / f"enlarged{index}.png")
            board.save(steps / f"board{index}.png")
        sheet.paste(board, (2 + 640 * (index % 3), 2 + 376 * (index // 3)))
    out.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(out)
    print("wrote", out)


main()
