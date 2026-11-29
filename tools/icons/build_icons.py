#!/usr/bin/env python3
"""Builds the app's own icon set: src/EdVektor.App/Assets/Icons.axaml.

Every icon is drawn here as line work on a 24x24 grid. The app strokes the outlines (it never fills
them), so line weight, caps and joins come from the theme and stay the same at every size.
Run:  python3 tools/icons/build_icons.py
"""
import math
from pathlib import Path

OUT = Path(__file__).resolve().parents[2] / "src/EdVektor.App/Assets/Icons.axaml"


def f(v):
    s = f"{v:.2f}".rstrip("0").rstrip(".")
    return "0" if s in ("-0", "") else s


def pt(x, y):
    return f"{f(x)},{f(y)}"


def circle(cx, cy, r):
    return f"M{pt(cx - r, cy)} A{f(r)},{f(r)} 0 1 0 {pt(cx + r, cy)} A{f(r)},{f(r)} 0 1 0 {pt(cx - r, cy)} Z"


def rect(x, y, w, h):
    return f"M{pt(x, y)} H{f(x + w)} V{f(y + h)} H{f(x)} Z"


def poly(points, closed=True):
    s = "M" + " L".join(pt(x, y) for x, y in points)
    return s + (" Z" if closed else "")


def line(x1, y1, x2, y2):
    return f"M{pt(x1, y1)} L{pt(x2, y2)}"


def polar(cx, cy, r, deg):
    a = math.radians(deg)
    return cx + r * math.cos(a), cy + r * math.sin(a)


def arc(cx, cy, r, a1, a2):
    """Clockwise arc (screen coordinates) from angle a1 to a2, degrees."""
    x1, y1 = polar(cx, cy, r, a1)
    x2, y2 = polar(cx, cy, r, a2)
    large = 1 if (a2 - a1) % 360 > 180 else 0
    return f"M{pt(x1, y1)} A{f(r)},{f(r)} 0 {large} 1 {pt(x2, y2)}"


def link(p1, p2, gap):
    """A line between two points, pulled back by `gap` at both ends (to leave room for nodes)."""
    (x1, y1), (x2, y2) = p1, p2
    d = math.hypot(x2 - x1, y2 - y1)
    ux, uy = (x2 - x1) / d, (y2 - y1) / d
    return line(x1 + ux * gap, y1 + uy * gap, x2 - ux * gap, y2 - uy * gap)


def curve(fn, t0, t1, steps=48):
    pts = [fn(t0 + (t1 - t0) * i / steps) for i in range(steps + 1)]
    return poly(pts, closed=False)


def ringed_planet():
    cx, cy, r = 12, 12, 6
    parts = [circle(cx, cy, r)]
    rx, ry, rot = 10.5, 3.4, math.radians(-22)

    def ring(t):
        x, y = rx * math.cos(t), ry * math.sin(t)
        return cx + x * math.cos(rot) - y * math.sin(rot), cy + x * math.sin(rot) + y * math.cos(rot)

    # Keep the parts of the ring that pass in front of the planet or lie outside it.
    run = []
    for i in range(241):
        t = 2 * math.pi * i / 240
        x, y = ring(t)
        visible = math.sin(t) > 0 or math.hypot(x - cx, y - cy) > r + 1.2
        if visible:
            run.append((x, y))
        elif run:
            if len(run) > 1:
                parts.append(poly(run, closed=False))
            run = []
    if len(run) > 1:
        parts.append(poly(run, closed=False))
    return " ".join(parts)


def galaxy():
    parts = [circle(12, 12, 1.4)]
    for k in range(2):
        def arm(t, k=k):
            r = 2.6 * math.exp(0.24 * t)
            a = t + k * math.pi
            return 12 + r * math.cos(a), 12 + r * math.sin(a) * 0.62
        parts.append(curve(arm, 0.2, 5.2, 60))
    return " ".join(parts)


def sync():
    c, r = 12, 7.5
    a = arc(c, c, r, 190, 320)
    b = arc(c, c, r, 10, 140)

    def head(deg, inward):
        x, y = polar(c, c, r, deg)
        # tangent direction (clockwise) and a short chevron behind the tip
        tx, ty = -math.sin(math.radians(deg)), math.cos(math.radians(deg))
        nx, ny = math.cos(math.radians(deg)), math.sin(math.radians(deg))
        s = 3.2
        p1 = (x - tx * s + nx * s * 0.75, y - ty * s + ny * s * 0.75)
        p2 = (x - tx * s - nx * s * 0.75, y - ty * s - ny * s * 0.75)
        return poly([p1, (x, y), p2], closed=False)

    return " ".join([a, head(320, True), b, head(140, True)])


def sliders():
    parts = []
    for y, kx in ((6.5, 9), (12, 15.5), (17.5, 7)):
        r = 2.1
        parts.append(line(3.5, y, kx - r, y))
        parts.append(line(kx + r, y, 20.5, y))
        parts.append(circle(kx, y, r))
    return " ".join(parts)


def route():
    a, b, c = (5, 18.5), (11, 7.5), (19, 15)
    parts = [circle(*a, 2.2), circle(*b, 1.5), circle(*c, 2.6), circle(*c, 0.4)]
    parts += [link(a, b, 2.9), link(b, c, 2.7)]
    return " ".join(parts)


def gauge():
    ticks = []
    for deg in (180, 225, 270, 315, 360):
        x1, y1 = polar(12, 16, 8.5, deg)
        x2, y2 = polar(12, 16, 6.8, deg)
        ticks.append(line(x1, y1, x2, y2))
    nx, ny = polar(12, 16, 6, 305)
    return " ".join([arc(12, 16, 8.5, 180, 360)] + ticks +
                    [line(12, 16, nx, ny), circle(12, 16, 1.4), line(3, 20.5, 21, 20.5)])


def target_frame():
    L = 4.5
    a, b = 3, 21
    corners = [
        poly([(a, a + L), (a, a), (a + L, a)], False),
        poly([(b - L, a), (b, a), (b, a + L)], False),
        poly([(b, b - L), (b, b), (b - L, b)], False),
        poly([(a + L, b), (a, b), (a, b - L)], False),
    ]
    return " ".join(corners + [circle(12, 12, 5), line(12, 12, 12, 12.01)])


def pie():
    x, y = polar(12, 12, 8.5, 30)
    return " ".join([circle(12, 12, 8.5), line(12, 12, 12, 3.5), line(12, 12, x, y)])


def hexnut():
    pts = [polar(12, 12, 8.8, 30 + 60 * i) for i in range(6)]
    return poly(pts) + " " + circle(12, 12, 3.2)


ICONS = {
    # --- Sections ---
    "Dashboard": gauge(),
    "Navigation": route(),
    "Exploration": ringed_planet(),
    "Body": target_frame(),
    "Exobiology": "M12,21 V12.5 M12,15 C8,15 5,12.5 5,8 C9.5,8 12,10.5 12,15 Z "
                  "M12,12.5 C12,8 15,4.5 19.5,4.5 C19.5,9 16.5,12.5 12,12.5 Z",
    "GalaxyMap": galaxy(),
    "Market": " ".join([line(6, 4.5, 6, 8), rect(4.5, 8, 3, 7), line(6, 15, 6, 19),
                        line(12, 3, 12, 6), rect(10.5, 6, 3, 6), line(12, 12, 12, 15.5),
                        line(18, 8.5, 18, 12), rect(16.5, 12, 3, 6), line(18, 18, 18, 21)]),
    "Mining": poly([(6.5, 4.5), (14, 3), (20.5, 8), (20, 15.5), (13.5, 21), (5.5, 18.5), (3.5, 11)]) +
              " " + poly([(8.5, 9), (13, 12), (11, 16.5)], False) + " " + line(13, 12, 17.5, 10),
    "Colonisation": " ".join([line(2.5, 19.5, 21.5, 19.5), arc(12, 19.5, 7.5, 180, 360),
                              poly([(10.5, 19.5), (10.5, 16), (13.5, 16), (13.5, 19.5)], False),
                              line(12, 12, 12, 7.5), circle(12, 6, 1.4)]),
    "Carrier": " ".join([poly([(2, 14), (22, 14), (19.5, 18.5), (5, 18.5)]),
                         poly([(13.5, 14), (13.5, 9), (18, 9), (18, 14)], False), line(15.75, 9, 15.75, 5.5),
                         line(5, 11, 10, 11)]),
    "Engineering": hexnut(),
    "Fleet": poly([(12, 2.5), (19.5, 20), (12, 16.5), (4.5, 20)]),
    "Missions": " ".join([line(5, 21, 5, 3.5), poly([(5, 4), (18, 4), (15, 8), (18, 12), (5, 12)], False)]),
    "Bgs": pie(),
    "Logbook": " ".join([rect(5, 3, 14, 18), line(8.5, 3, 8.5, 21), line(11.5, 8, 16, 8), line(11.5, 11.5, 16, 11.5)]),
    "Statistics": " ".join([rect(4, 13, 3, 7), rect(10.5, 8.5, 3, 11.5), rect(17, 4, 3, 16), line(2.5, 20, 21.5, 20)]),
    "Overlays": poly([(3, 15), (3, 4), (17, 4), (17, 9)], False) + " " + rect(8, 9, 13, 11),
    "Accounts": sync(),
    "Settings": sliders(),
    # --- App and chrome ---
    # The ED Vektor mark: a V in target-frame corners (same drawing as tools/icons/build_logo.py)
    "Logo": " ".join([poly([(3, 8), (3, 3), (8, 3)], False), poly([(16, 3), (21, 3), (21, 8)], False),
                      poly([(21, 16), (21, 21), (16, 21)], False), poly([(8, 21), (3, 21), (3, 16)], False),
                      poly([(7.5, 7.5), (12, 17), (16.5, 7.5)], False)]),
    "Sidebar": rect(3, 4.5, 18, 15) + " " + line(9, 4.5, 9, 19.5),
    "Bug": (circle(12, 7.4, 2) + " M8,14.2 A4,5 0 1 0 16,14.2 A4,5 0 1 0 8,14.2 Z "
            + line(12, 9.4, 12, 19.2) + " " + line(10.9, 5.7, 9, 3.4) + " " + line(13.1, 5.7, 15, 3.4) + " "
            + line(8.3, 12.2, 4.5, 10.5) + " " + line(8, 14.5, 4, 14.5) + " " + line(8.4, 17, 5, 19.5) + " "
            + line(15.7, 12.2, 19.5, 10.5) + " " + line(16, 14.5, 20, 14.5) + " " + line(15.6, 17, 19, 19.5)),
    "Search": circle(10.5, 10.5, 6.5) + " " + line(15.3, 15.3, 20.5, 20.5),
    "Minimize": line(6, 12, 18, 12),
    "Maximize": rect(6, 6, 12, 12),
    "Restore": rect(6, 9, 9, 9) + " " + poly([(9, 9), (9, 6), (18, 6), (18, 15), (15, 15)], False),
    "Close": line(6, 6, 18, 18) + " " + line(18, 6, 6, 18),
    "Warning": poly([(12, 3.5), (21.5, 20), (2.5, 20)]) + " " + line(12, 9.5, 12, 14) + " " + line(12, 16.9, 12, 17.1),
    "Filter": poly([(3.5, 5), (20.5, 5), (14, 12.5), (14, 19), (10, 21), (10, 12.5)]),
    "Copy": rect(8.5, 8.5, 11.5, 11.5) + " " + poly([(15.5, 8.5), (15.5, 4), (4, 4), (4, 15.5), (8.5, 15.5)], False),
    # --- Status bar ---
    # Credits: a cut gem (the game's credit mark is a stylised C; this stays our own)
    "Credits": poly([(7, 4.5), (17, 4.5), (21, 9.5), (12, 20.5), (3, 9.5)]) + " " + line(3, 9.5, 21, 9.5)
               + " " + poly([(9, 4.5), (12, 9.5), (15, 4.5)], False) + " " + line(12, 9.5, 12, 20.5),
    # Cartographic data: a scan sweep over a grid
    "Cartographic": " ".join([arc(12, 13, 8.5, 200, 340), arc(12, 13, 5, 200, 340), line(12, 13, 19, 8.5),
                              line(3, 19.5, 21, 19.5), line(12, 13, 12, 13.1)]),
    "Pause": rect(7, 5, 3, 14) + " " + rect(14, 5, 3, 14),
    "Play": poly([(7, 4.5), (19, 12), (7, 19.5)]),
    # Uplink: a mast sending in both directions
    "Uplink": " ".join([line(12, 11, 12, 21), poly([(8.5, 21), (12, 15.5), (15.5, 21)], False),
                        arc(12, 9, 3.2, 200, 340), arc(12, 9, 6.6, 205, 335), circle(12, 9, 1.1)]),
    # Up / Down: what went out and what came in (status bar counts, activity log)
    "Up": line(12, 20, 12, 5) + " " + poly([(6.5, 10.5), (12, 5), (17.5, 10.5)], False),
    "Down": line(12, 4, 12, 19) + " " + poly([(6.5, 13.5), (12, 19), (17.5, 13.5)], False),
    # Refused: a struck-through circle
    "Refused": circle(12, 12, 8) + " " + line(6.4, 17.6, 17.6, 6.4),
    "Folder": poly([(3, 19), (3, 5), (9.5, 5), (11.5, 7.5), (21, 7.5), (21, 19)]) + " " + line(3, 11, 21, 11),
    # Boxel: a cube of space seen corner on, with one small cube of it marked
    "Boxel": " ".join([poly([(12, 2.5), (20.5, 7.25), (20.5, 16.75), (12, 21.5), (3.5, 16.75), (3.5, 7.25)]),
                       poly([(3.5, 7.25), (12, 12), (20.5, 7.25)], False), line(12, 12, 12, 21.5),
                       poly([(12, 7.25), (16.25, 9.6), (12, 12), (7.75, 9.6)])]),
    # Scoop: a drop of fuel (stars you can fuel scoop)
    "Scoop": "M12,3 L6.6,12 A6.2,6.2 0 1 0 17.4,12 Z " + arc(12, 14.6, 3.4, 200, 250),
    # Pin: a push pin, head up, needle down (orders pinned for the run planner)
    "Pin": " ".join([poly([(8.5, 3), (15.5, 3), (14.5, 4.5), (14.5, 9.5), (17.5, 13), (6.5, 13), (9.5, 9.5), (9.5, 4.5)]),
                     line(12, 13, 12, 21)]),
    # Voice: a speaker with two sound waves (Settings › Voice)
    "Voice": " ".join([poly([(3.5, 9.5), (7.5, 9.5), (12.5, 5), (12.5, 19), (7.5, 14.5), (3.5, 14.5)]),
                       arc(13, 12, 3.5, -50, 50), arc(13, 12, 7, -50, 50)]),
    # Storage: a drive with a light (System › Storage)
    "Storage": " ".join([rect(3.5, 7, 17, 10), line(3.5, 12, 20.5, 12), line(14, 14.5, 17.5, 14.5), line(6.5, 14.5, 6.6, 14.5)]),
    # Contextuals: the game's view (a reticle) pointing at a page (System › App Contextuals)
    "Contextuals": " ".join([circle(7, 12, 3.5), line(7, 6.5, 7, 7.5), line(7, 16.5, 7, 17.5), line(1.5, 12, 2.5, 12),
                             line(11.5, 12, 15, 12), poly([(13.2, 10.2), (15, 12), (13.2, 13.8)], closed=False),
                             rect(16, 4.5, 5, 15), line(17.5, 8, 19.5, 8), line(17.5, 11, 19.5, 11)]),
    # Lock: a padlock (Lock view: the game's view opens no page by itself)
    "Lock": " ".join([rect(5.5, 10.5, 13, 10), "M8.5,10.5 L8.5,7.5 A3.5,3.5 0 0 1 15.5,7.5 L15.5,10.5", line(12, 14.5, 12, 16.5)]),
    # Unlock: the padlock open
    "Unlock": " ".join([rect(5.5, 10.5, 13, 10), "M8.5,10.5 L8.5,7.5 A3.5,3.5 0 0 1 15.5,7.5 L15.5,8", line(12, 14.5, 12, 16.5)]),
    # Stop: a square (stop speaking)
    "Stop": rect(6.5, 6.5, 11, 11),
    # Alerts: a bell (System › Alerts)
    "Alerts": "M6,16.5 L6,11 A6,6 0 0 1 18,11 L18,16.5 L19.5,18.5 L4.5,18.5 Z M10,21 L14,21 M12,3 L12,5",
    # MarketData: a stack of stored prices (a database drum)
    "MarketData": "M5,6 A7,2.6 0 1 0 19,6 A7,2.6 0 1 0 5,6 M5,6 L5,18 A7,2.6 0 0 0 19,18 L19,6 M5,12 A7,2.6 0 0 0 19,12",
    # Accolades: a five-pointed star (the Accolades menu group, the accolade toasts)
    "Accolades": poly([polar(12, 12.8, 9.5 if i % 2 == 0 else 4, -90 + 36 * i) for i in range(10)]),
    # Records: a trophy cup with handles on a stand (Accolades › Personal Records)
    "Records": " ".join(["M7,4 H17 V9 A5,5 0 0 1 7,9 Z", arc(7, 7.5, 2.6, 90, 270), arc(17, 7.5, 2.6, -90, 90),
                         line(12, 14, 12, 17.5), rect(8, 17.5, 8, 2.5)]),
}


def main():
    lines = [
        '<ResourceDictionary xmlns="https://github.com/avaloniaui"',
        '                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">',
        "  <!-- The app's own icon set, drawn on a 24x24 grid as outlines that the Glyph control strokes.",
        "       Generated by tools/icons/build_icons.py: change the drawings there, not here. -->",
    ]
    for name, data in ICONS.items():
        lines.append(f'  <StreamGeometry x:Key="Icon.{name}">{data}</StreamGeometry>')
    lines.append("</ResourceDictionary>")
    OUT.write_text("\n".join(lines) + "\n", encoding="utf-8")
    print(f"{len(ICONS)} icons -> {OUT}")


if __name__ == "__main__":
    main()
