# WCAG relative luminance is (almost exactly) CIE Y of sRGB, and CIELAB L* depends on Y alone, so the 4.5:1 band is a pair
# of L* thresholds whatever the hue or chroma. Check that against every 8-bit colour.
import numpy as np, sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from contrast_design import lum, hexrgb, LUT
def Lstar(Y):
    f = np.where(Y > (6/29)**3, np.cbrt(Y), Y/(3*(6/29)**2) + 4/29); return 116*f - 16
L = 0.2126*LUT[:,None,None] + 0.7152*LUT[None,:,None] + 0.0722*LUT[None,None,:]
Ls = Lstar(L)
for fx in ['#FFDB6E','#B6EADA','#1F5F4F','#767676','#FF0000','#0078D4','#FFFFFF','#C62828']:
    F = lum(hexrgb(fx)); d = (F+0.05)/4.5-0.05; l = 4.5*(F+0.05)-0.05
    Ld = float(Lstar(np.array(d))) if d >= 0 else None; Ll = float(Lstar(np.array(l))) if l <= 1 else None
    ok = ((np.maximum(L,F)+0.05)/(np.minimum(L,F)+0.05)) >= 4.5
    byL = np.zeros_like(ok)
    if Ld is not None: byL |= Ls <= Ld
    if Ll is not None: byL |= Ls >= Ll
    print(fx, 'L*(fixed)=%.2f' % float(Lstar(np.array(F))), 'partner L* <= %s or >= %s' % (None if Ld is None else round(Ld,3), None if Ll is None else round(Ll,3)), 'mismatch vs exact check:', int((ok != byL).sum()))
