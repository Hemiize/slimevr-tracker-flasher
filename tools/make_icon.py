"""Draws src/icon.ico: an arrow going into a tracker."""
from pathlib import Path
from PIL import Image, ImageDraw

S = 1024
im = Image.new("RGBA", (S, S))
d = ImageDraw.Draw(im)
d.rounded_rectangle((32, 32, S - 32, S - 32), 220, fill="#1D1D21")
d.rounded_rectangle((176, 600, 848, 820), 92, fill="#F1EFEC")
d.ellipse((716, 676, 784, 744), fill="#B3242F")
d.rounded_rectangle((456, 176, 568, 420), 40, fill="#C9313D")
d.polygon([(312, 376), (712, 376), (512, 560)], fill="#C9313D")
im.resize((256, 256), Image.LANCZOS).save(
    Path(__file__).parent.parent / "src" / "icon.ico",
    sizes=[(n, n) for n in (16, 20, 24, 32, 48, 64, 128, 256)])
