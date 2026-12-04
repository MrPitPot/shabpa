"""Build offline paint details for the five scenes. Run with Pillow from the repository root."""
from math import cos, exp, hypot, pi, sin, sqrt
from pathlib import Path
from random import Random
import re
import sys

from PIL import Image, ImageChops, ImageDraw, ImageFilter, ImageFont, ImageOps

ASSETS = Path("src/Shabpa/Assets/themes")
DIGITS = "0123456789"


def glass():
    plate = Image.open(ASSETS / "rainglass.jpg").convert("RGB")
    if len(sys.argv) > 2 and sys.argv[2] == "glass-finish":
        # Keep the window frame sharp. Focus falls off across the distant city.
        field = Image.new("L", plate.size)
        brush = ImageDraw.Draw(field)
        brush.polygon([(318, 0), (1440, 0), (1440, 714), (435, 632)], fill=105)
        field = field.filter(ImageFilter.GaussianBlur(24))
        plate = Image.composite(plate.filter(ImageFilter.GaussianBlur(3.2)), plate, field)
        film = Image.new("RGBA", plate.size)
        draw = ImageDraw.Draw(film)
        rng = Random(2604)
        for _ in range(430):
            x, y = rng.randrange(300, 1440), rng.randrange(15, 700)
            radius = .6 + rng.random() ** 3 * 3.2
            draw.ellipse((x-radius, y-radius, x+radius, y+radius), fill=(14, 25, 34, 123))
            draw.arc((x-radius, y-radius, x+radius, y+radius), 190, 295, fill=(163, 195, 211, 76))
        for _ in range(10):
            x, y = rng.randrange(315, 1410), rng.randrange(30, 580)
            points = [(x + sin(i / 11) * 2.4, y + i * 2) for i in range(rng.randrange(18, 60))]
            draw.line(points, fill=(159, 189, 202, rng.randrange(12, 31)), width=2)
        vapor = Image.new("RGBA", plate.size)
        vg = ImageDraw.Draw(vapor)
        for _ in range(42):
            x, y = rng.randrange(300, 1440), rng.choice([rng.randrange(130), rng.randrange(533, 720)])
            vg.ellipse((x-74, y-18, x+74, y+18), fill=(173, 190, 205, rng.randrange(10, 30)))
        plate = Image.alpha_composite(plate.convert("RGBA"), vapor.filter(ImageFilter.GaussianBlur(18)))
        plate = Image.alpha_composite(plate, film).convert("RGB")
        plate.save(ASSETS / "rainglass.jpg", quality=91, optimize=True)
        ImageOps.fit(plate,(480,240),Image.Resampling.LANCZOS).save(ASSETS / "rainglass.thumb.jpg", quality=88, optimize=True)

    for name, anchor, light in (
        ("lensBlue", (1075, 328), (160, 205, 230)),
        ("lensWarm", (1114, 588), (232, 173, 129)),
        ("lensSlate", (1191, 347), (166, 189, 223)),
    ):
        lens = Image.new("RGBA", (64, 170))
        for y in range(14, 167):
            for x in range(64):
                u, v = (x - 31.5) / 25, (y - 131) / 30
                radius = hypot(u * (1 + max(-v, 0) * .28), v)
                if radius > 1:
                    width = 2.9 + (y/131) ** 3 * 4.3
                    center = 31 + 1.8 * sin(y/20)
                    if y < 131 and abs(x-center) < width:
                        wet = (1-abs(x-center)/width) * (y/131) ** 1.8
                        lens.putpixel((x, y), (*light, round(90 * wet)))
                    continue
                # Precomputed refraction inverts and magnifies a small local patch of the city.
                near_x = round(anchor[0] - u*(20+30*radius))
                near_y = round(anchor[1] - v*(17+24*radius))
                source = plate.getpixel((near_x, near_y))
                normal = (-u*.53 - v*.84) / max(radius, .1)
                rim = exp(-((radius - .82)/.12)**2)
                glint = .67 * rim * max(normal, 0)**7
                shadow = .66 * rim * max(-normal, 0)
                color = tuple(round(max(0, min(255, source[i]*(1.05-shadow) + light[i]*(glint+.06)))) for i in range(3))
                alpha = round(min(1,(1-radius)*9) * (161 + 85*rim))
                lens.putpixel((x, y), (*color, alpha))
        lens.save(ASSETS / f"rainglass.{name}.png", optimize=True)

    trail = Image.new("RGBA", (64, 200))
    pen = ImageDraw.Draw(trail)
    for y in range(200):
        curve = 32 + 11 * sin(y/60) + 1.7 * sin(y/11)
        strength = sin(pi*y/199) ** .8
        pen.line((curve-4, y, curve+2, y), fill=(9, 22, 38, round(108*strength)))
        pen.line((curve+2, y, curve+5, y), fill=(154, 193, 214, round(68*strength)))
    trail.filter(ImageFilter.GaussianBlur(.7)).save(ASSETS / "rainglass.trail.png", optimize=True)


def lantern():
    authored = Path(sys.argv[1]) if len(sys.argv) > 1 else None
    if authored and authored.is_file():
        source = Image.open(authored).convert("RGBA")
        bbox = source.getchannel("A").point(lambda x: 255 if x > 40 else 0).getbbox()
        paper = Image.new("RGBA", (192, 230))
        cropped = ImageOps.contain(source.crop(bbox), (169, 207), Image.Resampling.LANCZOS)
        paper.alpha_composite(cropped, ((192-cropped.width)//2,(230-cropped.height)//2))
    else:
        source = Image.open(ASSETS / "lanternfest.sky.png").convert("RGBA")
        paper = source.resize((192,230),Image.Resampling.LANCZOS)
    paper.save(ASSETS / "lanternfest.paper.png", optimize=True)

    # A separate, tightly confined light layer shares exactly the paper's motion.
    flame = Image.new("RGBA", paper.size)
    alpha = paper.getchannel("A")
    for y in range(109, 211):
        for x in range(29, 163):
            intensity = exp(-(((x-96)/23)**2+((y-162)/30)**2))
            strength = round(min(intensity * 141, alpha.getpixel((x,y)) * .54))
            if strength > 0:
                flame.putpixel((x,y),(255,194,88,strength))
    flame.save(ASSETS / "lanternfest.flame.png", optimize=True)


def relief():
    plate = Image.open(ASSETS / "persepolis.jpg").convert("RGB").resize((600,300),Image.Resampling.LANCZOS)
    rock = Image.new("L", plate.size)
    carve = ImageDraw.Draw(rock)
    carve.polygon([(0,228),(152,204),(289,158),(384,111),(600,85),(600,300),(0,300)],fill=218)
    carve.polygon([(160,94),(180,93),(184,197),(164,205)],fill=160)
    carve.polygon([(200,62),(225,61),(230,190),(205,197)],fill=201)
    carve.polygon([(258,74),(285,66),(299,159),(274,171)],fill=184)
    rock = rock.filter(ImageFilter.GaussianBlur(8))
    grayscale = plate.convert("L")
    for label, center in zip("ABC", (185, 322, 490)):
        light = Image.new("RGBA", plate.size)
        for y in range(60,300):
            for x in range(600):
                r,g,b = plate.getpixel((x,y))
                if r <= b + 12:
                    continue
                here = grayscale.getpixel((x,y))
                left = grayscale.getpixel((max(0,x-3),y))
                # Prefer illuminated faces over engraved grooves and deep shadow.
                facing = max(0, min(1, (here-54)/155 + (here-left)/115))
                beam = exp(-(((x-center+.28*(y-188))/108)**2 + ((y-193)/114)**2))
                a = round(rock.getpixel((x,y)) * (.34+.64*facing) * beam * .49)
                if a:
                    light.putpixel((x,y),(min(255,r+94),min(255,g+65),min(255,b+40),a))
        light.save(ASSETS / f"persepolis.glowStone{label}.png",optimize=True)


def numbers():
    font = ImageFont.truetype("C:/Windows/Fonts/consolab.ttf",27)
    for i, count in enumerate([15,19,23,12,15,18]):
        rng = Random(7258+i)
        original = [rng.choice(DIGITS) for _ in range(count)]
        previous = original
        for variant in ["","a","b"]:
            run = original.copy()
            if variant:
                for k in rng.sample(range(3,len(run)-2), k=3):
                    run[k] = rng.choice(DIGITS.replace(run[k], ""))
            assert re.fullmatch(r"[0-9]+", "".join(run))
            if variant:
                assert 0 < sum(a != b for a,b in zip(previous,run)) <= 6
            previous = run
            glow = Image.new("RGBA",(40,count*30+8))
            ink = Image.new("RGBA",glow.size)
            soft, sharp = ImageDraw.Draw(glow), ImageDraw.Draw(ink)
            for k, ch in enumerate(run):
                distance = k/(len(run)-1)
                opacity = round(20+221*distance**1.85)
                y = 16+30*k
                head = k == len(run)-1
                soft.text((20,y),ch,font=font,anchor="mm",fill=(25,255,90,opacity//2),stroke_width=1)
                sharp.text((20,y),ch,font=font,anchor="mm",fill=(211,255,229,255) if head else (45,249,121,opacity))
            Image.alpha_composite(glow.filter(ImageFilter.GaussianBlur(2.2)),ink).save(ASSETS / f"matrix.digit{i}{variant}.png", optimize=True)
    print("Matrix validated: 18 sprite frames, Latin digits 0–9 only, three cells per variant.")


if __name__ == "__main__":
    glass()
    lantern()
    relief()
    numbers()
