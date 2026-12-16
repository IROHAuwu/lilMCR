# Menu Studio system icons drawn in VRChat's own style: flat white ring + glyph (no accent, no fill).
# Used only by the wheel preview (More = next page, Back = return slot); not part of the icon library.
import sys, math
import cairocffi as cairo
from PIL import Image, ImageFilter
from draw import S, K, SW, circ, poly, seg, white, P

def more(p):
    p.line(circ(12, 12, 9.2), 1.15)
    for x in (8.3, 12, 15.7): p.whitef(circ(x, 12, 1.25))

def back(p):
    p.line(circ(12, 12, 9.2), 1.15)
    p.line(poly((11.2, 8.2), (7.4, 12), (11.2, 15.8), close=False))
    p.line(seg(7.8, 12, 16.6, 12))

def render(name, fn, out):
    surf = cairo.ImageSurface(cairo.FORMAT_ARGB32, S, S)
    c = cairo.Context(surf); c.scale(K, K)
    c.set_line_cap(cairo.LINE_CAP_ROUND); c.set_line_join(cairo.LINE_JOIN_ROUND)
    fn(P(c)); surf.flush()
    im = Image.frombuffer('RGBA', (S, S), bytes(surf.get_data()), 'raw', 'BGRa', 0, 1).copy()
    a = im.getchannel('A')
    sh = Image.new('L', (S, S), 0); sh.paste(a, (0, 3))
    sh = sh.filter(ImageFilter.GaussianBlur(4)).point(lambda v: int(v * 0.32))
    base = Image.new('RGBA', (S, S), (8, 8, 16, 0)); base.putalpha(sh)
    base.alpha_composite(im)
    base.save(f"{out}/MS_UI_{name}.png")

if __name__ == '__main__':
    for n, f in {"More": more, "Back": back}.items(): render(n, f, sys.argv[1])
