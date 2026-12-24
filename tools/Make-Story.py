"""Turn a private Brewday run into the product tour. See brand/README.md."""
import argparse
import io
import math
import subprocess
from pathlib import Path

from fontTools.pens.svgPathPen import SVGPathPen
from fontTools.pens.transformPen import TransformPen
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[1]
BRAND = ROOT / 'brand'
STILLS = ROOT / 'docs/images/brewday'
WEB = ROOT / 'site/public'
FONT = ROOT / 'site/node_modules/@fontsource-variable'
INK, PAPER, BLUE, MINT = '#141629', '#fcfbf5', '#8297ff', '#61e6bd'
mark = Image.open(BRAND / 'overshell.png').convert('RGBA')


def font(name, weight):
    path = FONT / name / 'files' / f'{name}-latin-wght-normal.woff2'
    f = instantiateVariableFont(TTFont(path), {'wght': weight})
    f.flavor = None
    buf = io.BytesIO()
    f.save(buf)
    return f, lambda size: ImageFont.truetype(io.BytesIO(buf.getvalue()), size)


face, bold = font('manrope', 800)
_, text = font('manrope', 600)
_, mono = font('jetbrains-mono', 500)


def lockups():
    # Paths keep the wordmark independent of the fonts on a visitor's machine.
    glyphs = face.getGlyphSet()
    scale = 43 / face['head'].unitsPerEm
    x = 76
    pen = SVGPathPen(glyphs, ntos=lambda n: f'{n:.2f}')
    for letter in 'OverShell':
        glyph = glyphs[face.getBestCmap()[ord(letter)]]
        glyph.draw(TransformPen(pen, (scale, 0, 0, -scale, x, 48)))
        x += scale * glyph.width - 1.85
    icon = (BRAND / 'orbit.svg').read_text(encoding='utf-8').split('\n', 1)[1].split('</svg>')[0]
    for name, surface in [('wordmark', INK), ('wordmark-on-dark', PAPER)]:
        svg = (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {math.ceil(x+3)} 64" role="img" aria-label="OverShell">\n'
               f'{icon}  <path fill="{surface}" d="{pen.getCommands()}"/>\n</svg>\n')
        (BRAND / f'{name}.svg').write_bytes(svg.encode())


def board(size):
    page = Image.new('RGB', size, INK)
    draw = ImageDraw.Draw(page)
    for x in range(24, size[0], 32):
        for y in range(24, size[1], 32):
            draw.point((x, y), '#393d5f')
    for r in [260, 330, 400, 470]:
        x, y = size[0] - 54, size[1] // 2
        draw.ellipse((x-r, y-r, x+r, y+r), outline='#343959', width=1)
    return page


def paste(page, image, x, y, w, radius=12):
    h = round(image.height * w / image.width)
    mask = Image.new('L', (w, h), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, w-1, h-1), radius, 255)
    page.paste(image.resize((w, h), Image.Resampling.LANCZOS), (x, y), mask)


def social(review):
    page = board((1280, 640))
    draw = ImageDraw.Draw(page)
    page.paste(mark, (56, 53), mark)
    draw.text((195, 84), 'OverShell', PAPER, bold(47))
    draw.text((68, 237), 'Start with a shell.', PAPER, bold(57))
    draw.text((68, 317), 'Build a workspace.', BLUE, bold(57))
    draw.text((72, 470), 'AI-native terminal for Windows', PAPER, text(30))
    draw.text((73, 533), 'MULTIPLEXER   /   LUA   /   MCP', MINT, mono(19))
    draw.rounded_rectangle((637, 138, 1255, 502), radius=14, fill=BLUE)
    paste(page, review, 639, 140, 615)
    page.save(BRAND / 'social.png', optimize=True)


scenes = [
    ('01-checkout', 6, 'What if this $42 basket qualified for free delivery?', 'Checkout', 1.22, .99, .96),
    ('02-policy', 5, 'The brief calls for a lower threshold. Check the rule.', 'Shipping brief  /  JSONC', 1.47, 1, .23),
    ('03-choice', 7, 'Two options. Let’s try free delivery from $40.', 'Decision  /  MCP', 1.30, 0, .12),
    ('04-review', 7, 'Same basket. The $4 fee is gone.', 'Review  /  Lua', 1.40, 1, 1),
    ('05-tests', 6, 'Below, at and above the threshold. All three pass.', 'Tests  /  JUnit', 1.65, 1, 0),
    ('06-receipt', 6, 'The project’s own Lua tab sums up the change.', 'Delivery summary  /  Lua', 1.52, 0, .05),
]


def make_media(source):
    STILLS.mkdir(parents=True, exist_ok=True)
    WEB.mkdir(parents=True, exist_ok=True)
    video = subprocess.Popen(['ffmpeg', '-loglevel', 'error', '-y', '-f', 'rawvideo', '-vcodec', 'rawvideo',
                              '-pix_fmt', 'rgb24', '-s', '1600x900', '-r', '24', '-i', '-', '-an', '-vcodec',
                              'libx264', '-threads', '4', '-crf', '17', '-pix_fmt', 'yuv420p', '-movflags',
                              '+faststart', str(WEB / 'brewday.mp4')], stdin=subprocess.PIPE)
    stills, vtt, start = [], ['WEBVTT\n'], 0
    for i, (name, length, caption, title, zoom, focus_x, focus_y) in enumerate(scenes):
        frame = Image.open(source / (name + '.png')).convert('RGB')
        # Omit the local status path, preserving the actual app chrome and contents.
        frame = frame.crop((0, 0, frame.width, int(frame.height * .961)))
        frame.save(STILLS / (name + '.png'), optimize=True)
        if name == '04-review':
            social(frame)
        page = board((1600, 900))
        draw = ImageDraw.Draw(page)
        icon = mark.resize((60, 60), Image.Resampling.LANCZOS)
        page.paste(icon, (38, 20), icon)
        draw.text((109, 28), 'OverShell', PAPER, bold(32))
        draw.text((334, 36), 'BREWDAY    /    SCRIPTED MCP WORKFLOW', MINT, mono(19))
        draw.text((1540, 34), f'{i+1:02}    {title}', BLUE, mono(22), anchor='rt')
        draw.text((800, 829), caption, PAPER, text(35), anchor='mm')
        for n in range(6):
            draw.rounded_rectangle((110 + n*232, 878, 325 + n*232, 882), 2, fill=BLUE if n <= i else '#343959')
        vtt.append(f'00:00:{start:02}.000 --> 00:00:{start+length:02}.000\n{title}. {caption}\n')
        start += length
        still = page.copy()
        paste(still, frame, 223, 103, 1154)
        stills.append(still.resize((920, 518), Image.Resampling.LANCZOS))
        for tick in range(length * 24):
            t = tick / (length * 24)
            # Ease into the area of interest, hold it, then return to the entire tab.
            ramp = max(0, min(1, (t-.12)/.25, (.96-t)/.20))
            z = 1 + (zoom-1) * ramp*ramp*(3-2*ramp)
            w, h = frame.width / z, frame.height / z
            x, y = (frame.width-w) * focus_x, (frame.height-h) * focus_y
            crop = frame.transform((1154, 676), Image.Transform.EXTENT, (x, y, x+w, y+h), Image.Resampling.BICUBIC)
            shot = page.copy()
            shot.paste(crop, (223, 103))
            deco = ImageDraw.Draw(shot)
            deco.rounded_rectangle((222, 102, 1377, 779), 2, outline='#555971', width=2)
            if i == 2 and .55 < t < .74:
                r = 14 + int(36 * (t-.55) / .19)
                cx, cy = int(223+(.5*frame.width-x)*1154/w), int(103+(.482*frame.height-y)*676/h)
                deco.ellipse((cx-r,cy-r,cx+r,cy+r), outline=PAPER, width=3)
            video.stdin.write(shot.tobytes())
    video.stdin.close()
    if video.wait(): raise RuntimeError('Video export failed')
    (WEB / 'brewday.vtt').write_bytes('\n'.join(vtt).encode())
    stills[0].save(STILLS / 'tour.gif', save_all=True, append_images=stills[1:], duration=2300, loop=0, optimize=True)


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('captures', type=Path)
    lockups()
    make_media(parser.parse_args().captures)
