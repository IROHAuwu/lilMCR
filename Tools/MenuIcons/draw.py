# lilMCR in-game menu icons of the switches outside the light menu (Body Studio, Eye AO Guard, Soft Physics).
# Same grid and strokes as Tools/MenuStudioIcons/draw.py, with the soft top-to-bottom sheen of lilMCR/Icons.
# usage: python3 draw.py <output folder>
import importlib.util, math, os, sys
import cairocffi as cairo
from PIL import Image, ImageFilter

_path = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'MenuStudioIcons', 'draw.py')
_spec = importlib.util.spec_from_file_location('menu_studio_icons', _path)
base = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(base)
S, K, SW, circ, ell, arc, seg, poly, rr = base.S, base.K, base.SW, base.circ, base.ell, base.arc, base.seg, base.poly, base.rr


def sheen(top, bottom):
    g = cairo.LinearGradient(0, 2, 0, 22)
    g.add_color_stop_rgb(0, *(v / 255 for v in top))
    g.add_color_stop_rgb(1, *(v / 255 for v in bottom))
    return g


class P(base.P):
    WHITE = sheen((255, 255, 255), (241, 238, 255))
    ACCENT = sheen((218, 211, 255), (182, 170, 250))

    def fill(s, path, alpha=0.24):
        path(s.c); s.c.set_source_rgba(204/255, 202/255, 226/255, alpha); s.c.fill()
    def line(s, path, w=SW):
        path(s.c); s.c.set_source(s.WHITE); s.c.set_line_width(w); s.c.stroke()
    def acc(s, path, w=SW):
        path(s.c); s.c.set_source(s.ACCENT); s.c.set_line_width(w); s.c.stroke()
    def accf(s, path):
        path(s.c); s.c.set_source(s.ACCENT); s.c.fill()
    def whitef(s, path):
        path(s.c); s.c.set_source(s.WHITE); s.c.fill()


icons = {}
def icon(f): icons[f.__name__] = f; return f


def torso(cx, top, h, sx=1.0):
    """Hourglass body from the shoulders to the thighs."""
    X = lambda x, side: cx + side * x * sx
    Y = lambda y: top + y * h
    left = ((3.4, 0), (5.2, 0), (5.5, 0.14), (4.7, 0.27), (3.9, 0.38), (2.7, 0.42), (2.7, 0.52),
            (2.7, 0.64), (5.2, 0.7), (5.2, 1))
    def f(c):
        c.move_to(X(left[0][0], -1), Y(left[0][1]))
        for i in range(1, 10, 3):
            c.curve_to(*(v for x, y in left[i:i+3] for v in (X(x, -1), Y(y))))
        right = left[::-1]
        c.line_to(X(right[0][0], 1), Y(right[0][1]))
        for i in range(1, 10, 3):
            c.curve_to(*(v for x, y in right[i:i+3] for v in (X(x, 1), Y(y))))
        c.close_path()
    return f


@icon
def Body(p):                            # figure with width arrows at the waist
    p.shape(circ(12, 5, 2.5))
    p.shape(torso(12, 9.6, 11.4))
    for s in (-1, 1):
        x = lambda v: 12 + s * v
        p.acc(seg(x(6.2), 15.2, x(9.8), 15.2))
        p.acc(poly((x(8.2), 13.4), (x(10), 15.2), (x(8.2), 17), close=False))


@icon
def BodyPreset(p):                      # one figure on a card
    p.acc(poly((7.6, 2.7), (18.6, 2.7), (20.6, 4.7), (20.6, 17.6), close=False))
    card = rr(3.4, 5.6, 14, 15.8, 2.6)
    p.shape(card)
    p.accf(circ(10.4, 9.7, 1.75))
    p.accf(torso(10.4, 12.3, 6.4, 0.72))


@icon
def EyeWhite(p):                        # shield around a bright eye
    def shield(c):
        c.move_to(12, 2.5); c.curve_to(14.6, 4.4, 17.4, 5.2, 20.4, 5.3)
        c.curve_to(20.8, 12.6, 18.4, 18.2, 12, 21.6); c.curve_to(5.6, 18.2, 3.2, 12.6, 3.6, 5.3)
        c.curve_to(6.6, 5.2, 9.4, 4.4, 12, 2.5); c.close_path()
    p.shape(shield)
    def almond(c):
        c.move_to(6.2, 11.6); c.curve_to(8.8, 7.6, 15.2, 7.6, 17.8, 11.6); c.curve_to(15.2, 15.6, 8.8, 15.6, 6.2, 11.6); c.close_path()
    p.whitef(almond)
    p.accf(circ(12, 11.6, 2.35))
    p.whitef(circ(12, 11.6, 0.85))


@icon
def Soft(p):                            # wobbling pudding
    def pudding(c):
        c.move_to(7.6, 6.2); c.curve_to(10, 5.4, 14, 5.4, 16.4, 6.2); c.curve_to(18, 6.8, 18.2, 8, 18.5, 10)
        c.line_to(19.5, 16.4); c.curve_to(19.8, 18.4, 18.8, 19, 17, 19); c.line_to(7, 19)
        c.curve_to(5.2, 19, 4.2, 18.4, 4.5, 16.4); c.line_to(5.5, 10); c.curve_to(5.8, 8, 6, 6.8, 7.6, 6.2); c.close_path()
    p.fill(pudding)
    def sauce(c):
        c.move_to(5.9, 9.6); c.curve_to(7, 12.6, 9, 12.4, 10, 10.8); c.curve_to(11, 9.4, 12.6, 9.6, 13.4, 11.2)
        c.curve_to(14.6, 13.4, 17.2, 12.8, 18.1, 9.6)
    p.acc(sauce)
    p.line(pudding)
    p.acc(seg(5.8, 21.9, 18.2, 21.9))
    for s in (-1, 1):
        def wave(c, s=s): c.move_to(12 + s * 8.6, 3.4); c.curve_to(12 + s * 10, 5, 12 + s * 10.4, 6.6, 12 + s * 10.4, 8.4)
        p.acc(wave)


@icon
def SoftMotion(p):                      # ball swinging to both sides
    p.shape(circ(12, 12, 5))
    for s in (0, math.pi):
        p.acc(arc(12, 12, 8.0, s - 0.55, s + 0.55))
        p.acc(arc(12, 12, 10.6, s - 0.36, s + 0.36))


@icon
def SoftShape(p):                       # soft surface pressed in by an arrow
    def skin(c):
        c.move_to(2.8, 11.4); c.curve_to(7.4, 11.0, 7.6, 15.8, 12, 15.8); c.curve_to(16.4, 15.8, 16.6, 11.0, 21.2, 11.4)
    def body(c):
        skin(c); c.line_to(21.2, 20.6); c.line_to(2.8, 20.6); c.close_path()
    p.fill(body)
    p.line(skin)
    p.line(poly((2.8, 11.4), (2.8, 20.6), (21.2, 20.6), (21.2, 11.4), close=False))
    p.acc(seg(12, 2.8, 12, 11.6))
    p.acc(poly((8.8, 8.6), (12, 11.8), (15.2, 8.6), close=False))


def render(name, fn, out):
    surf = cairo.ImageSurface(cairo.FORMAT_ARGB32, S, S)
    c = cairo.Context(surf); c.scale(K, K)
    c.set_line_cap(cairo.LINE_CAP_ROUND); c.set_line_join(cairo.LINE_JOIN_ROUND)
    fn(P(c))
    surf.flush()
    im = Image.frombuffer('RGBa', (S, S), bytes(surf.get_data()), 'raw', 'BGRa', 0, 1).convert('RGBA')
    a = im.getchannel('A')
    sh = Image.new('L', (S, S), 0); sh.paste(a, (0, 3))
    sh = sh.filter(ImageFilter.GaussianBlur(4)).point(lambda v: int(v * 0.32))
    under = Image.new('RGBA', (S, S), (8, 8, 16, 0)); under.putalpha(sh)
    under.alpha_composite(im)
    under.save(f"{out}/MCR_Icon_{name}.png")


if __name__ == '__main__':
    for n, f in icons.items(): render(n, f, sys.argv[1])
    print(len(icons))
