"""Draws the aloe brand: the plant, the mark and the wordmark.

One set of shapes for everything. Run it after a change, then
AirPlayServer/GenerateIcon.ps1 for the icons:

    py scripts/brand.py

writes AirPlayServer/Brand.xaml (used by the app and the icons), the header of
AirPlayServer/PhonePage.html and the SVG files in docs/images and ios/App.
"""
import math
import pathlib

ROOT = pathlib.Path(__file__).resolve().parent.parent

FIELD = '#123c2d'       # the deep green behind the plant
GEL = '#c3e6a5'
GEL_SHADE = '#93cb82'
PAPER = '#f1f7e6'
BACK = ('#24604a', '#1c5140')
MIDDLE = ('#3f8a5d', '#2f744e')
NEAR = ('#7cbf72', '#58a05f')
FRONT = (GEL, GEL_SHADE)
FLOWER = ('#ff7d52', '#e8603a')
FLOWER_TIP = ('#ffc27a', '#f0a45e')
STEM = '#b2593a'


def points(path):
    return ' L'.join(f'{x:.1f},{y:.1f}' for x, y in path)


def leaf(base, half_width, tip, bend, teeth=0, steps=26):
    """The two halves of a thick leaf, split along its ridge: (right, left)."""
    (bx, by), (tx, ty) = base, tip
    dx, dy = tx - bx, ty - by
    length = math.hypot(dx, dy)
    cx = (bx + tx) / 2 - dy / length * bend
    cy = (by + ty) / 2 + dx / length * bend

    def point(t):
        return ((1 - t) ** 2 * bx + 2 * (1 - t) * t * cx + t * t * tx,
                (1 - t) ** 2 * by + 2 * (1 - t) * t * cy + t * t * ty)

    def direction(t):
        x = 2 * (1 - t) * (cx - bx) + 2 * t * (tx - cx)
        y = 2 * (1 - t) * (cy - by) + 2 * t * (ty - cy)
        size = math.hypot(x, y)
        return x / size, y / size

    def width(t):
        return half_width * (1 - t) ** .72 * (1 + .62 * t)

    def edge(t, side, out=0.0, forward=0.0):
        (x, y), (ux, uy) = point(t), direction(t)
        w = width(t) + out
        return x - side * uy * w + ux * forward, y + side * ux * w + uy * forward

    at = {round((i + 1) * steps * .86 / (teeth + 1)) for i in range(teeth)}

    def half(side):
        path = []
        for i in range(steps + 1):
            t = i / steps
            path.append(edge(t, side))
            if i in at:
                tooth = half_width * .13 * (1 - t * .5)
                path.append(edge(t + .02, side, tooth, tooth * .9))
                path.append(edge(t + .03, side))
        ridge = [point(i / steps) for i in range(steps, -1, -1)]
        return f'M{points(path + ridge)} Z'

    return half(1), half(-1)


def bell(x, y, angle, length, width):
    """One flower of the spike and its pale opening."""
    c, s = math.cos(angle), math.sin(angle)

    def at(u, v):
        return f'{x + u * c - v * s:.1f},{y + u * s + v * c:.1f}'

    body = (f'M{at(0, -width * .35)} Q{at(length * .55, -width * .62)} {at(length, -width * .42)} '
            f'L{at(length, width * .42)} Q{at(length * .55, width * .62)} {at(0, width * .35)} Z')
    opening = (f'M{at(length * .8, -width * .5)} L{at(length, -width * .42)} '
               f'L{at(length, width * .42)} L{at(length * .8, width * .5)} Z')
    return body, opening


def plant():
    """600 x 900, cut off at the bottom. The light comes from the right."""
    shapes = []

    def add(colours, *arguments):
        shapes.extend(zip(leaf(*arguments), colours))

    add(BACK, (230, 930), 52, (60, 330), -60, 7)
    add(BACK, (330, 930), 52, (560, 300), 50, 7)
    add(BACK, (280, 930), 50, (215, 215), -25, 8)

    def stem(t):
        return ((1 - t) ** 2 * 318 + 2 * (1 - t) * t * 330 + t * t * 392,
                (1 - t) ** 2 * 900 + 2 * (1 - t) * t * 430 + t * t * 96)

    line = [stem(i / 30) for i in range(31)]
    left = [(x - 5 + i * .12, y) for i, (x, y) in enumerate(line)]
    right = [(x + 5 - i * .12, y) for i, (x, y) in enumerate(line)]
    shapes.append((f'M{points(left + right[::-1])} Z', STEM))
    for i in range(19):
        x, y = stem(.66 + .34 * i / 18)
        side = -1 if i % 2 else 1
        size = 1 - i / 18
        turn = 90 - side * (38 - 14 * size) if size > .12 else -90 + side * (20 + 90 * size)
        body, opening = bell(x + side * 3, y, math.radians(turn), 22 + 34 * size, 11 + 9 * size)
        shapes.append((body, FLOWER[side < 0]))
        if size > .2:
            shapes.append((opening, FLOWER_TIP[side < 0]))

    add(MIDDLE, (200, 940), 64, (-40, 470), -80, 7)
    add(MIDDLE, (390, 940), 64, (640, 480), 80, 7)
    add(MIDDLE, (250, 940), 60, (120, 300), -50, 8)
    add(MIDDLE, (350, 940), 60, (470, 290), 40, 8)
    add(NEAR, (220, 960), 70, (20, 600), -70, 6)
    add(NEAR, (380, 960), 70, (590, 630), 70, 6)
    add(NEAR, (320, 960), 66, (356, 360), 18, 8)
    add(FRONT, (265, 980), 74, (190, 470), -46, 7)
    add(FRONT, (350, 990), 66, (470, 640), 50, 6)
    add(FRONT, (230, 1000), 70, (70, 740), -50, 5)
    return shapes


def mark():
    """100 x 100, growing out of the lower edge. The middle leaf leans like the
    accent of the e. Each leaf: right half, left half, their colours."""
    side = ('#58a05f', '#3f8a5d')
    middle = ('#1c5a41', FIELD)
    return [(*leaf(base, width, tip, bend, steps=30), colours) for base, width, tip, bend, colours in (
        ((30, 122), 20, (12, 45), -9, side),
        ((74, 122), 20, (90, 38), 9, side),
        ((56, 126), 24, (42, 13), -9, middle))]


# 254 x 128. Every letter is made of the same ring and lines 15 wide.
WORD_LINE_WIDTH = 15
RING = 26.5
MIDDLE_LINE = 84
WORD_E = 218.5


def word_lines():
    def ring(x):
        return (f'M{x + RING},{MIDDLE_LINE} A{RING},{RING} 0 1 1 {x - RING},{MIDDLE_LINE} '
                f'A{RING},{RING} 0 1 1 {x + RING},{MIDDLE_LINE} Z')

    return [ring(35), f'M{35 + RING},50 L{35 + RING},118', 'M91.5,8 L91.5,118', ring(143.5)]


def word_e():
    """The e as one area, so that its bar runs into the curve without a seam."""
    outer, inner = RING + WORD_LINE_WIDTH / 2, RING - WORD_LINE_WIDTH / 2
    half = WORD_LINE_WIDTH / 2
    turn = math.radians(47)

    def at(radius):
        return f'{WORD_E + radius * math.cos(turn):.2f},{MIDDLE_LINE + radius * math.sin(turn):.2f}'

    def beside_bar(radius, side, edge):
        return f'{WORD_E + side * math.sqrt(radius ** 2 - half ** 2):.2f},{MIDDLE_LINE + edge * half}'

    return (f'M{beside_bar(outer, 1, 1)} A{outer},{outer} 0 1 0 {at(outer)} L{at(inner)} '
            f'A{inner},{inner} 0 0 1 {beside_bar(inner, -1, 1)} Z '
            f'M{beside_bar(inner, -1, -1)} A{inner},{inner} 0 0 1 {beside_bar(inner, 1, -1)} Z')


def accent():
    return leaf((224, 41.5), 6.6, (205.5, 16.5), -2.5, steps=20)


def xaml():
    def fill(path, colour):
        return f'<GeometryDrawing Brush="{colour}" Geometry="{path}"/>'

    def line(path, colour, width):
        return (f'<GeometryDrawing Geometry="{path}"><GeometryDrawing.Pen>'
                f'<Pen Brush="{colour}" Thickness="{width}"/></GeometryDrawing.Pen></GeometryDrawing>')

    def image(key, clip, drawings):
        body = '\n'.join(f'            {d}' for d in drawings)
        return (f'    <DrawingImage x:Key="{key}">\n        <DrawingImage.Drawing>\n'
                f'        <DrawingGroup ClipGeometry="{clip}">\n{body}\n        </DrawingGroup>\n'
                f'        </DrawingImage.Drawing>\n    </DrawingImage>\n')

    leaves = []
    for right, left, (light, dark) in mark():
        # A line of the ground's colour keeps the leaves apart in small sizes.
        leaves += [line(right, GEL, 5), line(left, GEL, 5), fill(right, light), fill(left, dark)]
    # The transparent rectangles give the images their full size.
    word = [fill('M0,0 L254,0 L254,128 L0,128 Z', 'Transparent')]
    word += [line(path, PAPER, WORD_LINE_WIDTH) for path in word_lines()]
    word += [fill(word_e(), PAPER)]
    word += [fill(path, colour) for path, colour in zip(accent(), FRONT)]
    return ('<ResourceDictionary xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"\n'
            '                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">\n'
            '    <!-- Made by scripts/brand.py; change it there. -->\n'
            f'    <SolidColorBrush x:Key="BrandField" Color="{FIELD}"/>\n'
            f'    <SolidColorBrush x:Key="BrandPaper" Color="{PAPER}"/>\n'
            + image('BrandPlant', 'M0,0 L600,0 L600,900 L0,900 Z',
                    [fill('M0,0 L600,0 L600,900 L0,900 Z', 'Transparent')] + [fill(p, c) for p, c in plant()])
            + image('BrandMark', 'M0,0 L100,0 L100,100 L0,100 Z',
                    [fill('M0,0 L100,0 L100,100 L0,100 Z', GEL)] + leaves)
            + image('BrandWord', 'M0,0 L254,0 L254,128 L0,128 Z', word)
            + '</ResourceDictionary>\n')


def svg_word(ink, colours, background=''):
    lines = ''.join(f'<path d="{p}"/>' for p in word_lines())
    halves = ''.join(f'<path d="{p}" fill="{c}"/>' for p, c in zip(accent(), colours))
    return (f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 254 128" role="img" aria-label="aloè">{background}'
            f'<g fill="none" stroke="{ink}" stroke-width="{WORD_LINE_WIDTH}">{lines}</g><path d="{word_e()}" fill="{ink}"/>{halves}</svg>\n')


def svg_banner():
    word = svg_word(PAPER, FRONT).split('>', 1)[1].rsplit('</svg>', 1)[0]
    drawing = ''.join(f'<path d="{p}" fill="{c}"/>' for p, c in plant())
    return ('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1200 420" role="img" aria-label="aloè">'
            f'<clipPath id="c"><rect width="1200" height="420"/></clipPath><g clip-path="url(#c)">'
            f'<rect width="1200" height="420" fill="{FIELD}"/>'
            f'<g transform="translate(640 -150) scale(.95)">{drawing}</g>'
            f'<g transform="translate(90 120) scale(1.45)">{word}</g></g></svg>\n')


def write(path, text):
    target = ROOT / path
    target.parent.mkdir(parents=True, exist_ok=True)
    target.write_text(text, encoding='utf-8', newline='\n')


if __name__ == '__main__':
    write('AirPlayServer/Brand.xaml', xaml())
    write('docs/images/aloe.svg', svg_banner())
    page = (ROOT / 'AirPlayServer/PhonePage.html').read_text(encoding='utf-8')
    leaves = ''.join(f'<path d="{p}" fill="{c}"/>' for p, c in plant())
    word = svg_word(PAPER, FRONT).strip().replace(' xmlns="http://www.w3.org/2000/svg"', ' class="word"')
    before, rest = page.split('<!-- brand.py -->')[0], page.split('<!-- /brand.py -->')[1]
    write('AirPlayServer/PhonePage.html', f'{before}<!-- brand.py -->\n  <svg viewBox="0 60 600 840" aria-hidden="true">'
          f'{leaves}</svg>\n  {word}\n  <!-- /brand.py -->{rest}')
    contents = '{{\n  "images" : [ {{ "filename" : "{0}.svg", "idiom" : "universal" }} ],\n' \
        '  "info" : {{ "author" : "xcode", "version" : 1 }},\n' \
        '  "properties" : {{ "preserves-vector-representation" : true }}\n}}\n'
    drawing = ''.join(f'<path d="{p}" fill="{c}"/>' for p, c in plant())
    for name, text in (('Word', svg_word(PAPER, FRONT)),
                       ('Plant', f'<svg xmlns="http://www.w3.org/2000/svg" width="600" height="900" viewBox="0 0 600 900">{drawing}</svg>\n')):
        write(f'ios/App/Assets.xcassets/{name}.imageset/{name}.svg', text.replace('viewBox="0 0 254 128"', 'width="254" height="128" viewBox="0 0 254 128"'))
        write(f'ios/App/Assets.xcassets/{name}.imageset/Contents.json', contents.format(name))
