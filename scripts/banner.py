"""docs/images/banner-{dark,light}.png: the README banner, the app icon and the name in Space Grotesk.

    python scripts/banner.py            (needs Pillow)
"""

from PIL import Image, ImageDraw, ImageFont

FONTS = "src/SaveVault.Desktop/Assets/Fonts/SpaceGrotesk/"
ICON = Image.open("src/SaveVault.Desktop/Assets/Icon/savevault.png").convert("RGBA")
THEMES = {
    "dark": {"text": (0xF2, 0xF5, 0xEA), "muted": (0x9A, 0xA3, 0x8C)},
    "light": {"text": (0x14, 0x18, 0x0F), "muted": (0x5B, 0x63, 0x52)},
}
W, H = 1600, 360  # shown at half size

for name, colors in THEMES.items():
    image = Image.new("RGBA", (W, H), (0, 0, 0, 0))  # transparent: the page's own background shows
    draw = ImageDraw.Draw(image)
    icon = ICON.resize((200, 200), Image.LANCZOS)
    title = ImageFont.truetype(FONTS + "SpaceGrotesk-Bold.ttf", 150)
    tagline = ImageFont.truetype(FONTS + "SpaceGrotesk-Medium.ttf", 44)
    width = 200 + 56 + draw.textlength("SaveVault", font=title)
    x = (W - width) / 2
    image.alpha_composite(icon, (round(x), 50))
    draw.text((x + 256, 150), "SaveVault", font=title, fill=colors["text"], anchor="lm")
    line = "Every version of every save. Guarded. Encrypted."
    draw.text((W / 2, 310), line, font=tagline, fill=colors["muted"], anchor="mm")
    image.save(f"docs/images/banner-{name}.png", optimize=True)
    print(f"docs/images/banner-{name}.png")
