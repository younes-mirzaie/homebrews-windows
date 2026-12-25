"""Renders RetroTel's icon (art/icon.svg, drawn here as polygons) into every app asset.
Tiles keep Metro cyan instead of the phone's accent color. Run: python3 tools/make-icons.py"""
import os
from PIL import Image, ImageDraw

CYAN = (0x1B, 0xA1, 0xE2, 255)
WHITE = (255, 255, 255, 255)
SHAPES = [
    [(394.907, 448), (367.737, 256), (879.737, 512), (367.737, 768), (394.907, 576), (588.737, 512)],
    [(96.263, 256), (200.738, 320), (321.32, 320), (312.263, 256)],
    [(96.263, 768), (200.738, 704), (321.32, 704), (312.263, 768)],
]
GX0, GY0, GX1, GY1 = 96.263, 256, 879.737, 768   # glyph bounds in the 1024 drawing
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

def render(w, h, glyph_w, bg):
    """glyph_w: glyph width in pixels; glyph centered."""
    s = 8
    im = Image.new("RGBA", (w * s, h * s), bg or (255, 255, 255, 0))
    d = ImageDraw.Draw(im)
    k = glyph_w * s / (GX1 - GX0)
    ox = (w * s - (GX1 - GX0) * k) / 2 - GX0 * k
    oy = (h * s - (GY1 - GY0) * k) / 2 - GY0 * k
    for poly in SHAPES:
        d.polygon([(ox + x * k, oy + y * k) for x, y in poly], fill=WHITE)
    return im.resize((w, h), Image.LANCZOS)

def save(rel, w, h, frac, bg=None, by_height=False):
    g = (h if by_height else min(w, h)) * frac
    render(w, h, g, bg).save(os.path.join(ROOT, rel), optimize=True)

# Windows 10 front (tiles are transparent over BackgroundColor #1BA1E2 in the manifest)
U = "app-uwp/RetroTel10/Assets/"
for sc, f in ((100, 1), (200, 2), (400, 4)):
    save(U + "Square150x150Logo.scale-%d.png" % sc, 150 * f, 150 * f, 0.46)
    save(U + "Square310x310Logo.scale-%d.png" % sc, 310 * f, 310 * f, 0.40)
    save(U + "Square71x71Logo.scale-%d.png" % sc, 71 * f, 71 * f, 0.56)
    save(U + "Wide310x150Logo.scale-%d.png" % sc, 310 * f, 150 * f, 0.46)
    save(U + "Square44x44Logo.scale-%d.png" % sc, 44 * f, 44 * f, 0.72)
    save(U + "SplashScreen.scale-%d.png" % sc, 620 * f, 300 * f, 0.50)
    save(U + "BadgeLogo.scale-%d.png" % sc, 24 * f, 24 * f, 0.92)
    save(U + "StoreLogo.scale-%d.png" % sc, 50 * f, 50 * f, 0.66, CYAN)
for t in (16, 24, 32, 48, 256):
    for suffix in ("", "_altform-unplated"):
        save(U + "Square44x44Logo.targetsize-%d%s.png" % (t, suffix), t, t, 0.78 if t < 32 else 0.68, CYAN)

# Windows Phone 8.1 front (Silverlight tiles have no background setting, so the cyan is baked in)
M = "app/MetroTelegram/Assets/"
save(M + "ApplicationIcon.png", 100, 100, 0.66, CYAN)
save(M + "Tiles/FlipCycleTileSmall.png", 159, 159, 0.60, CYAN)
save(M + "Tiles/FlipCycleTileMedium.png", 336, 336, 0.46, CYAN)
save(M + "Tiles/FlipCycleTileLarge.png", 691, 336, 0.46, CYAN, by_height=True)
save(M + "Tiles/IconicTileSmall.png", 71, 110, 0.90)
save(M + "Tiles/IconicTileMediumLarge.png", 134, 202, 0.90)
save(M + "SplashScreen.png", 1152, 1920, 0.36, CYAN)
save(M + "Logo.png", 106, 106, 0.72, CYAN)
save(M + "SquareTile150x150.png", 360, 360, 0.46, CYAN)
save(M + "SquareTile71x71.png", 170, 170, 0.56, CYAN)
save(M + "StoreLogo.png", 120, 120, 0.66, CYAN)
save(M + "WideLogo.png", 744, 360, 0.46, CYAN, by_height=True)
save(M + "BadgeLogo.png", 58, 58, 0.92)

# Windows Phone 8.1 WinRT front (scale-240 = the 820's and 540's 1.5x is drawn from these; tiles
# transparent over the manifest's #1BA1E2 background, like the Windows 10 front)
W = "app-wp81/RetroTel81/Assets/"
for sc, f in ((100, 1), (140, 1.4), (240, 2.4)):
    i = lambda v: int(round(v * f))
    save(W + "Square150x150Logo.scale-%d.png" % sc, i(150), i(150), 0.46)
    save(W + "Square71x71Logo.scale-%d.png" % sc, i(71), i(71), 0.56)
    save(W + "Wide310x150Logo.scale-%d.png" % sc, i(310), i(150), 0.46, by_height=True)
    save(W + "Square44x44Logo.scale-%d.png" % sc, i(44), i(44), 0.72)
    save(W + "SplashScreen.scale-%d.png" % sc, i(480), i(800), 0.36, CYAN)
    # the 8.1 packager wants badges rounded down (33 px at 140%)
    save(W + "BadgeLogo.scale-%d.png" % sc, int(24 * f), int(24 * f), 0.92)
    save(W + "StoreLogo.scale-%d.png" % sc, i(50), i(50), 0.66, CYAN)

# Unesbrews catalog icon
render(300, 300, 300 * 0.66, CYAN).save(os.path.join(ROOT, "art/catalog.png"), optimize=True)
