# Contrast ranges and recommendation checks for FileTint colour guidance.
# WCAG 2.2 relative luminance and contrast ratio (G18: threshold 0.04045, 0.2126/0.7152/0.0722), no rounding.
import math
import numpy as np

def lin(c8):
    c = c8 / 255.0
    return c / 12.92 if c <= 0.04045 else ((c + 0.055) / 1.055) ** 2.4

def lum(rgb):
    r, g, b = rgb
    return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b)

def cr(a, b):
    la, lb = lum(a), lum(b)
    hi, lo = max(la, lb), min(la, lb)
    return (hi + 0.05) / (lo + 0.05)

def hexrgb(h):
    h = h.lstrip('#'); return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))

def rgbhex(c):
    return '#%02X%02X%02X' % c

# ---- partner luminance limits for a fixed luminance F and threshold T
def limits(F, T):
    dark = (F + 0.05) / T - 0.05          # partner L <= dark
    light = T * (F + 0.05) - 0.05         # partner L >= light
    return (dark if dark >= 0 else None), (light if light <= 1 else None)

# ---- CIELAB (D65) for hue / chroma / lightness, as used by the harmony studies (Ou & Luo 2006 built pairs in CIELAB)
M = np.array([[0.4124564, 0.3575761, 0.1804375], [0.2126729, 0.7151522, 0.0721750], [0.0193339, 0.1191920, 0.9503041]])
Minv = np.linalg.inv(M)
WHITE = (0.95047, 1.0, 1.08883)

def f(t):
    return t ** (1 / 3) if t > (6 / 29) ** 3 else t / (3 * (6 / 29) ** 2) + 4 / 29

def finv(t):
    return t ** 3 if t > 6 / 29 else 3 * (6 / 29) ** 2 * (t - 4 / 29)

def rgb2lch(c):
    v = np.array([lin(x) for x in c]); X, Y, Z = M @ v
    fx, fy, fz = f(X / WHITE[0]), f(Y / WHITE[1]), f(Z / WHITE[2])
    L = 116 * fy - 16; a = 500 * (fx - fy); b = 200 * (fy - fz)
    return L, math.hypot(a, b), math.degrees(math.atan2(b, a)) % 360

def lch2rgb(L, C, h):
    a = C * math.cos(math.radians(h)); b = C * math.sin(math.radians(h))
    fy = (L + 16) / 116; fx = fy + a / 500; fz = fy - b / 200
    X, Y, Z = WHITE[0] * finv(fx), WHITE[1] * finv(fy), WHITE[2] * finv(fz)
    v = Minv @ np.array([X, Y, Z])
    if (v < -1e-4).any() or (v > 1 + 1e-4).any():
        return None
    out = []
    for x in np.clip(v, 0, 1):
        s = 12.92 * x if x <= 0.0031308 else 1.055 * x ** (1 / 2.4) - 0.055
        out.append(int(round(s * 255)))
    return tuple(out)

def hue_diff(h1, h2):
    d = abs(h1 - h2) % 360; return min(d, 360 - d)

# ---- representative recommendation: keep the seed's hue, then its chroma as far as possible, then aim 7:1, else 4.5:1;
# nearest CIELAB lightness to the seed; prefer dark text on a lighter background when both sides exist (positive polarity)
FACTORS = [1.0, 0.85, 0.7, 0.55, 0.4, 0.25, 0.1, 0.0]

def recommend(fixed, fixed_is_bg, seed):
    Ls, Cs, hs = rgb2lch(seed)
    Fl = lum(fixed)
    for k in FACTORS:
        for target in (7.0, 4.5):
            cands = []
            for i in range(0, 1001):
                L = i / 10
                c = lch2rgb(L, Cs * k, hs)
                if c is None:
                    continue
                r = cr(c, fixed)
                if r >= target:
                    darker = lum(c) < Fl
                    cands.append((c, L, r, darker))
            if not cands:
                continue
            want_dark = fixed_is_bg          # partner darker than a background; background lighter than text
            pref = [x for x in cands if x[3] == want_dark] or cands
            best = min(pref, key=lambda x: abs(x[1] - Ls))
            return dict(color=best[0], ratio=best[2], factor=k, target=target, L=best[1], side='dark' if best[3] else 'light')
    return None

# ---- the Windows colour dialog (Forms.ColorDialog) works in HLS 0..239 / 0..240 / 0..240
def hls240(h, l, s):
    H = (h % 240) / 240.0; L = l / 240.0; S = s / 240.0
    def hue(p, q, t):
        t %= 1
        if t < 1 / 6: return p + (q - p) * 6 * t
        if t < 1 / 2: return q
        if t < 2 / 3: return p + (q - p) * (2 / 3 - t) * 6
        return p
    if S == 0:
        v = L; r = g = b = v
    else:
        q = L * (1 + S) if L < 0.5 else L + S - L * S; p = 2 * L - q
        r, g, b = hue(p, q, H + 1 / 3), hue(p, q, H), hue(p, q, H - 1 / 3)
    return tuple(int(round(x * 255)) for x in (r, g, b))

def rgb2hls240(c):
    r, g, b = (x / 255 for x in c); mx, mn = max(r, g, b), min(r, g, b); L = (mx + mn) / 2
    if mx == mn: return 0, round(L * 240), 0
    d = mx - mn; S = d / (2 - mx - mn) if L > 0.5 else d / (mx + mn)
    if mx == r: H = ((g - b) / d) % 6
    elif mx == g: H = (b - r) / d + 2
    else: H = (r - g) / d + 4
    return round(H * 40) % 240, round(L * 240), round(S * 240)

def lum_slider_ranges(fixed, h, s, T=4.5):
    ok = [l for l in range(241) if cr(hls240(h, l, s), fixed) >= T]
    runs = []
    for l in ok:
        if runs and l == runs[-1][1] + 1: runs[-1][1] = l
        else: runs.append([l, l])
    return runs

# ---- how many of the 16,777,216 hex colours pass against a fixed colour
LUT = np.array([lin(i) for i in range(256)], dtype=np.float64)
def count_pass(fixed, T=4.5):
    F = lum(fixed)
    Lr = 0.2126 * LUT[:, None, None]; Lg = 0.7152 * LUT[None, :, None]; Lb = 0.0722 * LUT[None, None, :]
    L = Lr + Lg + Lb
    hi = np.maximum(L, F); lo = np.minimum(L, F)
    ok = (hi + 0.05) / (lo + 0.05) >= T
    dark = ok & (L < F); light = ok & (L >= F)
    return int(ok.sum()), int(dark.sum()), int(light.sum())

if __name__ == '__main__':
    print('== limits on the fixed colour luminance for both sides (T=4.5, 3, 7)')
    for T in (4.5, 3.0, 7.0):
        lo_dark = 0.05 * T - 0.05           # dark side exists when F >= this
        hi_light = 1.05 / T - 0.05          # light side exists when F <= this
        print(f'T={T}: dark side needs F >= {lo_dark:.5f}, light side needs F <= {hi_light:.5f}')
    print('== greys that allow both sides at 4.5:1')
    both = [g for g in range(256) if (lambda F: 0.175 <= F <= 1.05 / 4.5 - 0.05)(lum((g, g, g)))]
    print([('#%02X%02X%02X' % (g, g, g), round(lum((g, g, g)), 5)) for g in both])
    cases = [
        ('default background #FFDB6E (Settings.cs DefaultColor), suggest text', '#FFDB6E', True, '#FFDB6E'),
        ('test fill #B6EADA, suggest text', '#B6EADA', True, '#B6EADA'),
        ('dark background #1F5F4F, suggest text', '#1F5F4F', True, '#1F5F4F'),
        ('mid grey #767676, suggest text', '#767676', True, '#767676'),
        ('saturated #FF0000, suggest text', '#FF0000', True, '#FF0000'),
        ('saturated #0078D4, suggest text', '#0078D4', True, '#0078D4'),
        ('text first #FFFFFF (dark theme text), keep the hue of the chosen background #FFDB6E', '#FFFFFF', False, '#FFDB6E'),
        ('text first #C62828, suggest background (follows the text hue)', '#C62828', False, '#C62828'),
    ]
    for name, fx, isbg, seed in cases:
        F = hexrgb(fx); s = hexrgb(seed); FL = lum(F)
        d, l = limits(FL, 4.5)
        rec = recommend(F, isbg, s)
        Ls, Cs, hs = rgb2lch(s)
        print('\n##', name)
        print(f'  fixed L={FL:.5f}  partner must have L <= {d if d is None else round(d,5)} (dark side) or L >= {l if l is None else round(l,5)} (light side)')
        print('  pass count of 16,777,216 (all, darker, lighter):', count_pass(F))
        print('  black %.4f white %.4f' % (cr(F, (0, 0, 0)), cr(F, (255, 255, 255))))
        if rec:
            c = rec['color']; Lr, Cr, hr = rgb2lch(c)
            print(f"  seed {seed}: L*={Ls:.1f} C*={Cs:.1f} h={hs:.1f}")
            print(f"  recommend {rgbhex(c)} ratio={rec['ratio']:.4f} target={rec['target']} chroma_kept={rec['factor']} side={rec['side']} L*={Lr:.1f} C*={Cr:.1f} h={hr:.1f} dh={hue_diff(hs,hr):.1f}")
        h, lv, sv = rgb2hls240(s)
        print(f'  colour dialog seed H={h} S={sv} Lum={lv}: passing Lum ranges at that H,S = {lum_slider_ranges(F, h, sv)}')
    print('\n== boundary checks (unrounded)')
    for a, b in [('#767676', '#FFFFFF'), ('#767676', '#000000'), ('#777777', '#FFFFFF'), ('#B6EADA', '#FFFFFF'), ('#FFDB6E', '#FFFFFF')]:
        print(a, b, '%.6f' % cr(hexrgb(a), hexrgb(b)))
