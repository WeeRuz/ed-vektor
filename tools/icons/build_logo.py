#!/usr/bin/env python3
"""Builds the ED Vektor logo: a sharp V inside target-frame corners, on a dark plate with cut corners.

Writes src/EdHelper.App/Assets/Logo.svg (the master) and Assets/EdVektor.ico (16-256 px), which is
the exe's icon and the window's icon. The title-bar mark is the same drawing without the plate
(Icon.Logo in tools/icons/build_icons.py).
Run:  pip install cairosvg pillow && python3 tools/icons/build_logo.py
"""
import io
from pathlib import Path

ASSETS = Path(__file__).resolve().parents[2] / "src/EdHelper.App/Assets"
ACCENT, PLATE, EDGE = "#3DD9EB", "#0A0E13", "#1D3A44"


def logo_svg(size=256, plate=True):
    k, a, b = 12, 2, 62  # plate corners cut by k on a 64-unit grid
    pts = [(a + k, a), (b - k, a), (b, a + k), (b, b - k), (b - k, b), (a + k, b), (a, b - k), (a, a + k)]
    back = (f'<polygon points="{" ".join(f"{x},{y}" for x, y in pts)}" fill="{PLATE}" '
            f'stroke="{EDGE}" stroke-width="1.5"/>') if plate else ""
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{size}" height="{size}" viewBox="0 0 64 64">{back}'
            f'<g fill="none" stroke="{ACCENT}" stroke-width="4" stroke-linecap="square" stroke-linejoin="miter">'
            '<path d="M12,22 V12 H22 M42,12 H52 V22 M52,42 V52 H42 M22,52 H12 V42"/>'
            '<path d="M21,21 L32,44 L43,21" stroke-width="5"/></g></svg>')


def main():
    import cairosvg
    from PIL import Image

    (ASSETS / "Logo.svg").write_text(logo_svg() + "\n", encoding="utf-8")
    sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]
    images = [Image.open(io.BytesIO(cairosvg.svg2png(bytestring=logo_svg(s).encode()))).convert("RGBA") for s in sizes]
    images[-1].save(ASSETS / "EdVektor.ico", format="ICO", sizes=[(s, s) for s in sizes], append_images=images[:-1])
    print(f"Logo.svg and EdVektor.ico ({len(sizes)} sizes) -> {ASSETS}")


if __name__ == "__main__":
    main()
