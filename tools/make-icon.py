"""Generate Thunderstore icon (256x256 PNG)."""
from PIL import Image, ImageDraw, ImageFilter
import os

S = 256
img = Image.new("RGBA", (S, S), (0, 0, 0, 0))
d = ImageDraw.Draw(img)
for y in range(S):
    t = y / (S - 1)
    d.line([(0, y), (S, y)], fill=(int(10 + 18 * t), int(24 + 40 * t), int(46 + 62 * t), 255))

mask = Image.new("L", (S, S), 0)
md = ImageDraw.Draw(mask)
md.rounded_rectangle([0, 0, S - 1, S - 1], radius=46, fill=255)
img.putalpha(mask)

glow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
gd = ImageDraw.Draw(glow)
gd.ellipse([36, 40, 220, 200], fill=(90, 210, 255, 46))
glow = glow.filter(ImageFilter.GaussianBlur(26))
img.alpha_composite(glow)

d = ImageDraw.Draw(img)
bases = [(46, 190, 84), (96, 190, 84), (146, 190, 84), (196, 178, 84)]
for i, (x, y, w) in enumerate(bases):
    h = 30 + (4 if i in (1, 2) else 0)
    d.rounded_rectangle([x, y, x + w, y + h], radius=6, fill=(214, 226, 238, 255), outline=(120, 168, 210, 255), width=2)

d.rounded_rectangle([86, 96, 170, 158], radius=14, fill=(236, 244, 252, 255), outline=(110, 170, 220, 255), width=3)
d.rounded_rectangle([98, 108, 158, 124], radius=5, fill=(80, 196, 250, 255))
d.rectangle([104, 132, 152, 138], fill=(120, 150, 180, 255))
d.rounded_rectangle([92, 82, 164, 102], radius=8, fill=(180, 205, 228, 255), outline=(110, 170, 220, 255), width=2)
d.line([(128, 82), (128, 66)], fill=(236, 244, 252, 255), width=5)
d.ellipse([121, 55, 135, 69], fill=(90, 220, 255, 255))
d.line([(86, 118), (60, 104)], fill=(190, 210, 230, 255), width=6)
d.line([(170, 118), (196, 104)], fill=(190, 210, 230, 255), width=6)
d.ellipse([54, 96, 70, 112], fill=(90, 220, 255, 255))
d.ellipse([186, 96, 202, 112], fill=(90, 220, 255, 255))
d.polygon([(128, 28), (140, 44), (116, 44)], fill=(255, 206, 84, 255))

img.save(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "icon.png"))
print("icon.png written")
