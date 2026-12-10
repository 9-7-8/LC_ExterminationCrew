"""python -I tools/make_icon.py: draws release/icon.png (256x256): an orange hunting reticle over three claw marks on a dark
background, in the game's terminal colours. Our own art, no game assets; no people (gender neutral)."""
import os
from PIL import Image, ImageDraw, ImageFilter

R = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
S = 4 * 256
ORANGE = (255, 107, 0)
img = Image.new("RGB", (S, S), (8, 9, 11))

# three claw marks, dark red-brown, slanted
marks = Image.new("RGBA", (S, S), (0, 0, 0, 0))
dm = ImageDraw.Draw(marks)
for i, dx in enumerate((-0.16, 0.0, 0.16)):
    x0, y0 = S * (0.30 + dx), S * 0.18
    x1, y1 = S * (0.62 + dx), S * 0.84
    dm.line([(x0, y0), (x1, y1)], fill=(120, 26, 14, 255), width=int(S * 0.045))
    dm.line([(x0 + S * 0.01, y0 + S * 0.02), (x1 - S * 0.01, y1 - S * 0.02)], fill=(170, 44, 22, 255), width=int(S * 0.016))
img.paste(marks, (0, 0), marks)

# glow behind the reticle
glow = Image.new("RGB", (S, S), (0, 0, 0))
gd = ImageDraw.Draw(glow)
c, r = S / 2, S * 0.33
gd.ellipse([c - r, c - r, c + r, c + r], outline=ORANGE, width=int(S * 0.05))
glow = glow.filter(ImageFilter.GaussianBlur(S // 30))
img = Image.blend(img, glow, 0.5)
d = ImageDraw.Draw(img)
w = int(S * 0.028)
d.ellipse([c - r, c - r, c + r, c + r], outline=ORANGE, width=w)
r2 = S * 0.12
d.ellipse([c - r2, c - r2, c + r2, c + r2], outline=ORANGE, width=int(w * 0.7))
for (ax, ay, bx, by) in ((c, c - r - S * 0.08, c, c - r2 - S * 0.03), (c, c + r2 + S * 0.03, c, c + r + S * 0.08),
                         (c - r - S * 0.08, c, c - r2 - S * 0.03, c), (c + r2 + S * 0.03, c, c + r + S * 0.08, c)):
    d.line([(ax, ay), (bx, by)], fill=ORANGE, width=w)
d.ellipse([c - S * 0.018, c - S * 0.018, c + S * 0.018, c + S * 0.018], fill=ORANGE)

img = img.resize((256, 256), Image.LANCZOS)
out = os.path.join(R, "release", "icon.png")
img.save(out)
print("wrote", out)
