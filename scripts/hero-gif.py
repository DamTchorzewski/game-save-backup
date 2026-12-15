"""docs/images/hero.gif: a ~14 s tour of the app made from the headless screenshots (fictional games only).

Rerun after `SAVEVAULT_SCREENSHOTS=1 dotnet test --project tests/SaveVault.Desktop.Tests -c Release`:
    python scripts/hero-gif.py            (needs Pillow)
"""

from pathlib import Path

from PIL import Image

SHOTS = Path("docs/images/screenshots")
SCENES = ["library-dark", "library-deck-dark", "guard-dark", "storage-dark", "settings-dark", "library-light"]
WIDTH = 880
HOLD_MS, FADE_STEPS, FADE_MS = 2000, 5, 60


def load(name: str) -> Image.Image:
    image = Image.open(SHOTS / f"{name}.png").convert("RGB")
    return image.resize((WIDTH, round(image.height * WIDTH / image.width)), Image.LANCZOS)


scenes = [load(name) for name in SCENES]
frames, durations = [], []
for i, scene in enumerate(scenes):
    frames.append(scene)
    durations.append(HOLD_MS)
    following = scenes[(i + 1) % len(scenes)]
    for step in range(1, FADE_STEPS + 1):
        frames.append(Image.blend(scene, following, step / (FADE_STEPS + 1)))
        durations.append(FADE_MS)

# A palette per frame: the dark and the light theme share too few colours for one palette.
quantized = [frame.quantize(colors=256, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE) for frame in frames]
out = Path("docs/images/hero.gif")
quantized[0].save(out, save_all=True, append_images=quantized[1:], duration=durations, loop=0, optimize=True)
print(f"{out}: {len(frames)} frames, {sum(durations) / 1000:.1f} s, {out.stat().st_size / 1e6:.1f} MB")
