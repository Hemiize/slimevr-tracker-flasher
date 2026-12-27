"""Puts the readme pictures together from the shots of the real window (tools/shots.cmd)."""
from pathlib import Path
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).parent.parent
SHOTS, OUT = ROOT / "build" / "shots", ROOT / "docs" / "images"
OUT.mkdir(parents=True, exist_ok=True)
INK, SOFT, RED, CARD, PAGE, LINE = "#F1EFEC", "#A3A0A0", "#C9313D", "#1D1D21", "#131316", "#3A3A41"


def font(size, face="segoeui.ttf", style=None):
    f = ImageFont.truetype("C:/Windows/Fonts/" + face, size)
    if style:
        f.set_variation_by_name(style)
    return f


def mask(size, radius):
    m = Image.new("L", (size[0] * 4, size[1] * 4))
    ImageDraw.Draw(m).rounded_rectangle((0, 0, m.width - 1, m.height - 1), radius * 4, fill=255)
    return m.resize(size, Image.LANCZOS)


def window(path, width):
    im = Image.open(path).convert("RGB")
    return im.resize((width, round(im.height * width / im.width)), Image.LANCZOS)


def put(card, win, x, y, radius=22):
    edge = Image.new("RGB", (win.width + 4, win.height + 4), LINE)
    card.paste(edge, (x - 2, y - 2), mask(edge.size, radius + 2))
    card.paste(win, (x, y), mask(win.size, radius))


def text(d, x, y, lines, f, fill, step):
    for line in lines:
        d.text((x, y), line, font=f, fill=fill)
        y += step
    return y


def hero(size, phone):
    card = Image.new("RGB", size, CARD)
    d = ImageDraw.Draw(card)
    x = 56 if phone else 84
    y = 60 if phone else 112
    d.rectangle((x, y, x + 92, y + 9), fill=RED)
    y = text(d, x, y + 34, ["Tracker Flasher"], font(88 if phone else 92, "bahnschrift.ttf", "SemiBold"), INK, 126 if phone else 132)
    y = text(d, x, y, ["New firmware for all your NekoNya", "SlimeVR trackers in one go."], font(38), INK, 54)
    y += 34
    for head, note in (("All at the same time", "tick them, press one button"),
                       ("Checks the file first", "wrong or broken firmware is refused"),
                       ("Asks the tracker", "“Done” means it reported the new version"),
                       ("One small file", "nothing to install, no admin rights")):
        d.rounded_rectangle((x, y + 8, x + 6, y + 72), 3, fill=RED)
        d.text((x + 28, y), head, font=font(32, "bahnschrift.ttf", "SemiBold"), fill=INK)
        d.text((x + 28, y + 42), note, font=font(27), fill=SOFT)
        y += 100
    return card, y


def animate(card, place, width, radius, name):
    stamps = [int(t) for t in (SHOTS / "film.txt").read_text().split()]
    frames, times = [], []
    rounded = mask(card.size, radius)
    for i, t in enumerate(stamps):
        if times and i < len(stamps) - 1 and t - shown < 95:
            continue
        f = card.copy()
        put(f, window(SHOTS / f"film-{i:03}.png", width), *place)
        f.putalpha(rounded)
        if times:
            times[-1] = t - shown
        frames.append(f)
        times.append(0)
        shown = t
    times[0], times[-1] = 1500, 3500
    frames[0].save(OUT / f"{name}.webp", save_all=True, append_images=frames[1:], duration=times, loop=0, quality=82, method=6)
    frames[-1].save(OUT / f"{name}.png", optimize=True)  # for people who switched animations off
    print(name, frames[0].size, len(frames), "frames", sum(times) / 1000, "s", (OUT / f"{name}.webp").stat().st_size // 1024, "KB")


W, H = 1600, 900
win = window(SHOTS / "film-000.png", 616)
card, _ = hero((W, H), False)
animate(card, (W - 616 - 72, (H - win.height) // 2), 616, 36, "hero")

W = 900
win = window(SHOTS / "film-000.png", W - 112)
_, y = hero((W, 1000), True)
H = y + 30 + win.height + 56
card, _ = hero((W, H), True)
animate(card, (56, y + 30), W - 112, 36, "hero-phone")



def button(name, label, icon, main):
    """The buttons under the big picture. Main ones look the same in light and dark mode."""
    f = font(37, "seguisb.ttf")
    w = round(f.getlength(label) / 2) + 69
    for mode, fill, ink in (("dark", "#2A2A30", "#F1EFEC"), ("light", "#ECEAE6", "#1D1D21")):
        if main:
            fill, ink = "#B3242F", "#FFFFFF"
        (OUT / f"button-{name}-{mode}.svg").write_text(
            f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} 52" width="{w}" height="52" '
            f'font-family="Segoe UI,-apple-system,BlinkMacSystemFont,Helvetica,Arial,sans-serif">'
            f'<rect width="{w}" height="52" rx="14" fill="{fill}"/>'
            f'<g transform="translate(16 14)" fill="none" stroke="{ink}" stroke-width="2.2" stroke-linecap="round" stroke-linejoin="round"><path d="{icon}"/></g>'
            f'<text x="51" y="32.5" font-size="18.5" font-weight="600" fill="{ink}">{label}</text></svg>\n', encoding="utf-8", newline="\n")


button("download", "Download", "M12 3v11m0 0-4.5-4.5M12 14l4.5-4.5M4 20h16", True)
button("use", "How to use it", "M5 4l14 8-14 8z", False)
button("fits", "Does it fit mine?", "M4 12.5l5 5L20 6.5", False)

p = window(SHOTS / "problems.png", 1240)
pic = Image.new("RGBA", (1244, p.height + 4))
put(pic, p, 2, 2, 28)
pic.save(OUT / "messages.png", optimize=True)
print("messages", pic.size, (OUT / "messages.png").stat().st_size // 1024, "KB")
