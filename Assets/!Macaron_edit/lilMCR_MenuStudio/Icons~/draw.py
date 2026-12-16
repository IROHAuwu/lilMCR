# lilMCR Menu Studio icons — matched to lilMCR light-menu icon style.
# Grid: 24u canvas (Material system-icon grid), 2u padding, 20u live area.
# Keylines: circle d=20u, square 18u, portrait 16x20u, landscape 20x16u.
# Stroke 1.4u (~15px @256, same as lilMCR/Icons), round caps/joins.
# Hierarchy: white outline (primary) / lavender accent (secondary) / translucent interior.
import cairocffi as cairo, math, sys
from PIL import Image, ImageFilter

S = 256
K = S / 24.0
SW = 1.4                      # primary stroke (u)
AW = 1.4                      # accent stroke (u)
ACC = (196/255, 186/255, 252/255)
FILL = (200/255, 195/255, 232/255, 0.26)
TAU = 2 * math.pi

def white(c):
    g = cairo.LinearGradient(0, 2, 0, 22)
    g.add_color_stop_rgb(0, 1, 1, 1)
    g.add_color_stop_rgb(1, 0.945, 0.94, 1)
    c.set_source(g)

class P:
    def __init__(s, c): s.c = c
    def fill(s, path):            # translucent interior
        path(s.c); s.c.set_source_rgba(*FILL); s.c.fill()
    def line(s, path, w=SW):      # white outline
        path(s.c); white(s.c); s.c.set_line_width(w); s.c.stroke()
    def shape(s, path, w=SW):     # interior + outline
        s.fill(path); s.line(path, w)
    def acc(s, path, w=AW):       # lavender stroke
        path(s.c); s.c.set_source_rgb(*ACC); s.c.set_line_width(w); s.c.stroke()
    def accf(s, path):            # lavender fill
        path(s.c); s.c.set_source_rgb(*ACC); s.c.fill()
    def whitef(s, path):
        path(s.c); white(s.c); s.c.fill()

def circ(x, y, r):
    def f(c): c.new_sub_path(); c.arc(x, y, r, 0, TAU)
    return f
def ell(x, y, rx, ry):
    def f(c):
        c.save(); c.translate(x, y); c.scale(rx, ry); c.new_sub_path(); c.arc(0, 0, 1, 0, TAU); c.restore()
    return f
def poly(*pts, close=True):
    def f(c):
        c.move_to(*pts[0])
        for p in pts[1:]: c.line_to(*p)
        if close: c.close_path()
    return f
def seg(x0, y0, x1, y1):
    def f(c): c.move_to(x0, y0); c.line_to(x1, y1)
    return f
def rr(x, y, w, h, r):
    def f(c):
        c.new_sub_path()
        c.arc(x+w-r, y+r, r, -math.pi/2, 0); c.arc(x+w-r, y+h-r, r, 0, math.pi/2)
        c.arc(x+r, y+h-r, r, math.pi/2, math.pi); c.arc(x+r, y+r, r, math.pi, 1.5*math.pi); c.close_path()
    return f
def arc(x, y, r, a0, a1, neg=False):
    def f(c):
        c.new_sub_path()
        (c.arc_negative if neg else c.arc)(x, y, r, a0, a1)
    return f
def path(fn):
    return fn

icons = {}
def icon(f): icons[f.__name__] = f; return f

@icon
def Accessory(p):                       # gem, landscape keyline
    outer = poly((12, 20.5), (3, 9.5), (6.5, 4.5), (17.5, 4.5), (21, 9.5))
    p.shape(outer)
    p.acc(poly((3.8, 9.5), (20.2, 9.5), close=False))
    p.acc(poly((9, 9.5), (12, 19), (15, 9.5), close=False))
    p.acc(poly((9, 9.5), (10.5, 5.2), close=False)); p.acc(poly((15, 9.5), (13.5, 5.2), close=False))
    p.line(outer)

@icon
def Camera(p):
    body = lambda c: (rr(3, 7, 18, 13, 2.6)(c))
    def top(c):
        c.move_to(8.5, 7); c.line_to(9.8, 4.5); c.line_to(14.2, 4.5); c.line_to(15.5, 7)
    p.fill(body); p.line(top); p.line(body)
    p.fill(circ(12, 13.5, 4)); p.line(circ(12, 13.5, 4))
    p.accf(circ(12, 13.5, 1.6))
    p.accf(circ(17.6, 9.8, 0.9))

@icon
def Clothes(p):
    shirt = poly((8.5, 3.8), (3, 6.8), (2.6, 11), (6, 11.8), (6, 20.5), (18, 20.5), (18, 11.8), (21.4, 11), (21, 6.8), (15.5, 3.8))
    p.fill(shirt)
    def collar(c): c.move_to(8.5, 3.8); c.curve_to(9.5, 6.8, 14.5, 6.8, 15.5, 3.8)
    p.acc(collar)
    p.line(shirt)

@icon
def Ear(p):
    L = poly((3, 20), (5, 3.5), (11, 15.5)); R = poly((21, 20), (19, 3.5), (13, 15.5))
    p.shape(L); p.shape(R)
    p.accf(poly((5.2, 16.5), (6, 8.5), (8.6, 14.2))); p.accf(poly((18.8, 16.5), (18, 8.5), (15.4, 14.2)))

def star4(cx, cy, r, k=0.2):
    def f(c):
        q = r * k
        c.move_to(cx, cy - r)
        c.curve_to(cx + q, cy - q, cx + q, cy - q, cx + r, cy)
        c.curve_to(cx + q, cy + q, cx + q, cy + q, cx, cy + r)
        c.curve_to(cx - q, cy + q, cx - q, cy + q, cx - r, cy)
        c.curve_to(cx - q, cy - q, cx - q, cy - q, cx, cy - r)
        c.close_path()
    return f

@icon
def Effect(p):
    p.shape(star4(10, 13, 7.6))
    p.accf(star4(18.4, 5.6, 3.0, 0.25))
    p.accf(star4(19.2, 17.6, 1.9, 0.28))

@icon
def Eye(p):
    def almond(c):
        c.move_to(2.2, 12); c.curve_to(6.5, 5, 17.5, 5, 21.8, 12); c.curve_to(17.5, 19, 6.5, 19, 2.2, 12); c.close_path()
    p.shape(almond)
    p.fill(circ(12, 12, 3.6)); p.acc(circ(12, 12, 3.6))
    p.whitef(circ(12, 12, 1.3))

@icon
def Face(p):
    p.shape(circ(12, 12, 9.3))
    p.accf(circ(8.8, 10, 1.25)); p.accf(circ(15.2, 10, 1.25))
    p.line(arc(12, 12.2, 4.6, 0.22*math.pi, 0.78*math.pi))

@icon
def Folder(p):
    def back(c):
        c.move_to(3, 18.2); c.line_to(3, 6.6); c.curve_to(3, 5.4, 3.6, 4.8, 4.8, 4.8)
        c.line_to(9, 4.8); c.line_to(11, 7); c.line_to(19.2, 7); c.curve_to(20.4, 7, 21, 7.6, 21, 8.8)
        c.line_to(21, 18.2); c.curve_to(21, 19.4, 20.4, 20, 19.2, 20); c.line_to(4.8, 20)
        c.curve_to(3.6, 20, 3, 19.4, 3, 18.2); c.close_path()
    p.fill(back)
    p.acc(seg(3.2, 10.2, 20.8, 10.2))
    p.line(back)

@icon
def Gear(p):
    n = 8
    def g(c):
        for i in range(n):
            a = i * TAU / n
            for (da, r) in ((-0.22, 7.0), (-0.12, 9.4), (0.12, 9.4), (0.22, 7.0)):
                x = 12 + r * math.cos(a + da); y = 12 + r * math.sin(a + da)
                (c.move_to if (i == 0 and da == -0.22) else c.line_to)(x, y)
            a2 = a + TAU / n - 0.22
            c.arc(12, 12, 7.0, a + 0.22, a2)
        c.close_path()
    p.shape(g)
    p.acc(circ(12, 12, 2.9))

@icon
def Glasses(p):
    L = rr(2.4, 7.4, 8.4, 9, 3.6); R = rr(13.2, 7.4, 8.4, 9, 3.6)
    p.shape(L); p.shape(R)
    def bridge(c): c.move_to(10.8, 10.4); c.curve_to(11.4, 9.2, 12.6, 9.2, 13.2, 10.4)
    p.acc(bridge)
    p.acc(arc(6.6, 11.9, 2.8, 1.05*math.pi, 1.4*math.pi), 0.9)
    p.acc(arc(17.4, 11.9, 2.8, 1.05*math.pi, 1.4*math.pi), 0.9)

@icon
def Hair(p):
    def h(c):
        c.move_to(5, 20.5); c.curve_to(2.2, 9, 6, 3.2, 12, 3.2); c.curve_to(18, 3.2, 21.8, 9, 19, 20.5)
        c.line_to(16.6, 20.5); c.curve_to(17.2, 14, 16, 10.6, 14.4, 9.2)
        c.curve_to(12.6, 11.8, 9.6, 12.6, 7.4, 12.2); c.curve_to(7.2, 15.4, 7.4, 18.4, 7.6, 20.5); c.close_path()
    p.shape(h)
    def bang(c): c.move_to(8.2, 8.6); c.curve_to(9.6, 7.2, 11.6, 6.6, 13.6, 6.6)
    p.acc(bang, 1.1)

@icon
def Hat(p):
    p.shape(ell(12, 16.2, 9.6, 2.9))
    def dome(c): c.move_to(6.4, 15.6); c.curve_to(6.4, 6.2, 17.6, 6.2, 17.6, 15.6); c.close_path()
    p.shape(dome)
    def band(c): c.move_to(6.6, 13.4); c.curve_to(9.5, 14.4, 14.5, 14.4, 17.4, 13.4)
    p.acc(band)

@icon
def Heart(p):
    def h(c):
        c.move_to(12, 20.2); c.curve_to(2, 13.6, 2.4, 4.4, 7.8, 4.4)
        c.curve_to(10, 4.4, 11.4, 5.8, 12, 7.4); c.curve_to(12.6, 5.8, 14, 4.4, 16.2, 4.4)
        c.curve_to(21.6, 4.4, 22, 13.6, 12, 20.2); c.close_path()
    p.shape(h)
    p.acc(arc(8, 9.6, 2.4, 1.05*math.pi, 1.5*math.pi), 1.1)

@icon
def Light(p):
    def bulb(c):
        c.move_to(9.2, 16); c.curve_to(9.2, 13.6, 5.2, 12, 5.2, 9); c.curve_to(5.2, 5.2, 8.2, 2.6, 12, 2.6)
        c.curve_to(15.8, 2.6, 18.8, 5.2, 18.8, 9); c.curve_to(18.8, 12, 14.8, 13.6, 14.8, 16); c.close_path()
    p.shape(bulb)
    p.acc(seg(9.6, 18.8, 14.4, 18.8)); p.acc(seg(10.6, 21.4, 13.4, 21.4))
    p.acc(arc(12, 8.8, 3.4, 1.05*math.pi, 1.45*math.pi), 1.1)

@icon
def Music(p):
    p.line(poly((9, 18), (9, 5), (20, 3), (20, 16), close=False))
    p.acc(seg(9, 8.6, 20, 6.6))
    for (x, y) in ((6.6, 18.2), (17.6, 16.2)):
        e = ell(x, y, 2.6, 2.0); p.fill(e); p.line(e)

@icon
def Palette(p):
    def pal(c):
        c.move_to(12, 2.8); c.curve_to(6, 2.8, 2.6, 7.6, 2.8, 12.6); c.curve_to(3, 17.6, 7.4, 21, 12.4, 21)
        c.curve_to(14.4, 21, 15, 19.4, 14, 18); c.curve_to(13, 16.6, 14, 15, 15.6, 15.2)
        c.curve_to(19.2, 15.6, 21.4, 13.6, 21.2, 10.6); c.curve_to(20.8, 6, 17, 2.8, 12, 2.8); c.close_path()
    p.shape(pal)
    for (x, y) in ((7.6, 9.4), (11.6, 6.6), (16, 8.2), (7, 13.8)):
        p.accf(circ(x, y, 1.45))

@icon
def Power(p):
    p.fill(circ(12, 13, 8.2))
    p.line(arc(12, 13, 8.2, -0.32*math.pi, 1.32*math.pi))
    p.acc(seg(12, 2.8, 12, 11.4), SW)

@icon
def Reset(p):
    s = -0.72*math.pi; e = s + 1.62*math.pi
    p.line(arc(12, 12, 8.2, s, e))
    x = 12 + 8.2*math.cos(s); y = 12 + 8.2*math.sin(s)
    bx, by = -math.sin(s), math.cos(s)          # back along the arc
    def arm(t):
        ct, st = math.cos(t), math.sin(t)
        return (x + 3.4*(bx*ct - by*st), y + 3.4*(bx*st + by*ct))
    p.line(poly(arm(0.85), (x, y), arm(-0.85), close=False))
    p.accf(circ(12, 12, 2.2))

@icon
def Shoes(p):
    def boot(c):
        c.move_to(4.4, 4.6); c.line_to(10.4, 4.6); c.line_to(10.8, 11.6)
        c.curve_to(15.6, 12, 20.2, 13.6, 20.6, 17); c.line_to(20.6, 19.6); c.line_to(4.4, 19.6); c.close_path()
    p.fill(boot)
    p.acc(seg(4.8, 16.8, 20.2, 16.8))
    p.acc(seg(10.8, 11.6, 9.4, 13.2), 1.0)
    p.line(boot)

@icon
def Tail(p):
    def t(c): c.move_to(5.6, 21); c.curve_to(5.6, 11, 18.8, 17.4, 19, 8.4); c.curve_to(19.2, 4.2, 14.6, 3.2, 13, 5.8)
    p.line(t, 2.0)
    p.accf(circ(13, 5.8, 1.9))

@icon
def Wing(p):
    def w(c, sx):
        X = lambda x: 12 + sx * (x - 12)
        c.move_to(X(12), 18.6)
        c.curve_to(X(8.6), 9, X(5.6), 5.4, X(2.4), 5.2)
        c.curve_to(X(2.8), 9, X(4), 10.6, X(5.6), 11.4)
        c.curve_to(X(3.6), 11.8, X(3), 13, X(2.8), 14.2)
        c.curve_to(X(5.8), 15.6, X(8.6), 16.2, X(12), 18.6); c.close_path()
    for sx in (1, -1):
        p.shape(lambda c, sx=sx: w(c, sx))
        X = lambda x, sx=sx: 12 + sx * (x - 12)
        p.acc(lambda c, X=X: (c.move_to(X(11), 16.4), c.curve_to(X(9), 13, X(7.6), 11.6, X(5.8), 11.4)), 1.0)

def render(name, fn, out):
    surf = cairo.ImageSurface(cairo.FORMAT_ARGB32, S, S)
    c = cairo.Context(surf); c.scale(K, K)
    c.set_line_cap(cairo.LINE_CAP_ROUND); c.set_line_join(cairo.LINE_JOIN_ROUND)
    fn(P(c))
    surf.flush()
    im = Image.frombuffer('RGBA', (S, S), bytes(surf.get_data()), 'raw', 'BGRa', 0, 1).copy()
    # soft drop shadow (same feel as lilMCR/Icons)
    a = im.getchannel('A')
    sh = Image.new('L', (S, S), 0); sh.paste(a, (0, 3))
    sh = sh.filter(ImageFilter.GaussianBlur(4)).point(lambda v: int(v * 0.32))
    base = Image.new('RGBA', (S, S), (8, 8, 16, 0)); base.putalpha(sh)
    base.alpha_composite(im)
    base.save(f"{out}/MS_Icon_{name}.png")

if __name__ == '__main__':
    out = sys.argv[1]
    for n, f in icons.items(): render(n, f, out)
    print(len(icons))
