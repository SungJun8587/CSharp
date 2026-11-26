# GDI+ 느낌의 미리보기 도구: DockIcons.cs 의 도우미(Fill/Line/Seg/Oval/Ring/Floor/Gloss/Sparkle)와 같은 이름과 뜻으로 쓴다.
import math
import numpy as np
from PIL import Image, ImageDraw

def bez(p0, p1, p2, p3, n=24):
    out = []
    for i in range(n + 1):
        t = i / n; u = 1 - t
        out.append((u**3*p0[0] + 3*u*u*t*p1[0] + 3*u*t*t*p2[0] + t**3*p3[0],
                    u**3*p0[1] + 3*u*u*t*p1[1] + 3*u*t*t*p2[1] + t**3*p3[1]))
    return out

class G:
    def __init__(self, size=256, ss=4):
        self.N = size; self.S = ss; self.W = size * ss
        self.img = Image.new('RGBA', (self.W, self.W), (0, 0, 0, 0))
        self.s = (0.0, 0.0, float(size), float(size))      # 정사각형(x, y, w, h)
    # 좌표
    def P(self, x, y): return (self.s[0] + self.s[2] * x, self.s[1] + self.s[3] * y)
    def R(self, x, y, w, h): return (self.s[0] + self.s[2] * x, self.s[1] + self.s[3] * y, self.s[2] * w, self.s[3] * h)
    @property
    def Ow(self): return max(1.3, self.s[2] * 0.05)
    def _mask(self, polys, width=None, round_join=True):
        m = Image.new('L', (self.W, self.W), 0); d = ImageDraw.Draw(m)
        for pts in polys:
            sp = [(x * self.S, y * self.S) for x, y in pts]
            if width is None: d.polygon(sp, fill=255)
            else:
                w = max(1, int(round(width * self.S)))
                d.line(sp + [sp[0]], fill=255, width=w, joint='curve')
                r = w / 2.0
                for (x, y) in sp: d.ellipse([x - r, y - r, x + r, y + r], fill=255)
        return m
    def _grad(self, bb, a, b, angle):
        x0, y0, x1, y1 = [v * self.S for v in bb]
        ys, xs = np.mgrid[0:self.W, 0:self.W].astype(np.float32)
        ca, sa = math.cos(math.radians(angle)), math.sin(math.radians(angle))
        proj = lambda x, y: x * ca + y * sa
        pc = [proj(x0, y0), proj(x1, y0), proj(x0, y1), proj(x1, y1)]
        lo, hi = min(pc), max(pc)
        t = np.clip((proj(xs, ys) - lo) / max(1e-6, hi - lo), 0, 1)[..., None]
        A = np.array(a[:3], np.float32); B = np.array(b[:3], np.float32)
        rgb = A * (1 - t) + B * t
        al = np.full((self.W, self.W, 1), 255, np.float32)
        return Image.fromarray(np.concatenate([rgb, al], -1).astype(np.uint8), 'RGBA')
    def _paste(self, src, mask): self.img.paste(src, (0, 0), mask)
    def solid(self, polys, color, width=None):
        m = self._mask(polys, width)
        layer = Image.new('RGBA', (self.W, self.W), color if len(color) == 4 else color + (255,))
        a = np.array(m, np.float32) / 255.0 * (color[3] / 255.0 if len(color) == 4 else 1.0)
        layer.putalpha(Image.fromarray((a * 255).astype(np.uint8), 'L'))
        self.img = Image.alpha_composite(self.img, layer)
    def Fill(self, pts, a, b, angle):
        xs = [p[0] for p in pts]; ys = [p[1] for p in pts]
        bb = (min(xs) - .5, min(ys) - .5, max(xs) + .5, max(ys) + .5)
        g = self._grad(bb, a, b, angle); m = self._mask([pts])
        layer = Image.new('RGBA', (self.W, self.W), (0, 0, 0, 0)); layer.paste(g, (0, 0), m)
        self.img = Image.alpha_composite(self.img, layer)
    def Line(self, pts, c, w): self.solid([pts], c, w)
    def Seg(self, a, b, c, w):
        m = Image.new('L', (self.W, self.W), 0); d = ImageDraw.Draw(m)
        S = self.S; wd = max(1, int(round(w * S)))
        d.line([(a[0]*S, a[1]*S), (b[0]*S, b[1]*S)], fill=255, width=wd)
        r = wd / 2.0
        for (x, y) in (a, b): d.ellipse([x*S - r, y*S - r, x*S + r, y*S + r], fill=255)
        layer = Image.new('RGBA', (self.W, self.W), c if len(c) == 4 else c + (255,))
        al = np.array(m, np.float32) / 255.0 * ((c[3] if len(c) == 4 else 255) / 255.0)
        layer.putalpha(Image.fromarray((al * 255).astype(np.uint8), 'L'))
        self.img = Image.alpha_composite(self.img, layer)
    def ellipse_pts(self, r, n=64):
        x, y, w, h = r
        return [(x + w / 2 + math.cos(2*math.pi*i/n) * w / 2, y + h / 2 + math.sin(2*math.pi*i/n) * h / 2) for i in range(n)]
    def Oval(self, r, c): self.solid([self.ellipse_pts(r)], c)
    def Ring(self, r, c, w): self.solid([self.ellipse_pts(r)], c, w)
    def Floor(self, x, y, w, h):
        for i in range(3): self.Oval(self.R(x + w*.07*i, y + h*.12*i, w*(1 - .14*i), h*(1 - .24*i)), (0, 0, 0, 40))
    def Gloss(self, x, y, w, h, alpha):
        self.Oval(self.R(x, y, w, h), (255, 255, 255, alpha // 2))
        self.Oval(self.R(x + w*.12, y + h*.12, w*.76, h*.7), (255, 255, 255, alpha))
    def Sparkle(self, cx, cy, u, c):
        P = self.P
        star = [P(cx, cy-u), P(cx+u*.22, cy-u*.22), P(cx+u, cy), P(cx+u*.22, cy+u*.22), P(cx, cy+u), P(cx-u*.22, cy+u*.22), P(cx-u, cy), P(cx-u*.22, cy-u*.22)]
        self.solid([star], c)
    def Rr(self, r, rad):
        x, y, w, h = r; d = min(rad*2, min(w, h))
        if d < .5: return [(x, y), (x+w, y), (x+w, y+h), (x, y+h)]
        rr = d / 2; pts = []
        for cx, cy, a0 in ((x+rr, y+rr, 180), (x+w-rr, y+rr, 270), (x+w-rr, y+h-rr, 0), (x+rr, y+h-rr, 90)):
            for i in range(0, 10):
                a = math.radians(a0 + 90 * i / 9); pts.append((cx + math.cos(a) * rr, cy + math.sin(a) * rr))
        return pts
    def done(self, out=None):
        im = self.img.resize((self.N, self.N), Image.LANCZOS)
        return im
