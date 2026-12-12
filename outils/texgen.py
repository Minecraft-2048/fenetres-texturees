# -*- coding: utf-8 -*-
"""Boite a outils : image brute (ChatGPT/Copilot) -> texture Minecraft + maps PBR LabPBR 1.3."""
import sys, math, os
import numpy as np
from PIL import Image, ImageFilter

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8", errors="replace")


# --------------------------------------------------------------------------
# 1. Nettoyage / recadrage
# --------------------------------------------------------------------------
def load(path):
    return Image.open(path).convert("RGB")


def trim_border(im, tol=26):
    """Retire un cadre uni (noir ou blanc) autour de l'image."""
    a = np.asarray(im).astype(np.int16)
    h, w, _ = a.shape

    def uniform(line):
        return line.std(axis=0).max() < tol

    top = 0
    while top < h // 3 and uniform(a[top]):
        top += 1
    bot = h
    while bot > 2 * h // 3 and uniform(a[bot - 1]):
        bot -= 1
    left = 0
    while left < w // 3 and uniform(a[:, left]):
        left += 1
    right = w
    while right > 2 * w // 3 and uniform(a[:, right - 1]):
        right -= 1
    if right - left < 32 or bot - top < 32:
        return im
    return im.crop((left, top, right, bot))


def erase_badge(im, box=(0.79, 0.005, 0.995, 0.062), feather=0.25):
    """Efface le bandeau "Made with AI" incruste par Copilot en haut a droite.

    La zone est repeinte avec la bande de texture situee juste en dessous, ce
    qui reste coherent sur une matiere homogene (pierre, sable, terre).
    """
    a = np.asarray(im.convert("RGB")).astype(np.float64)
    h, w = a.shape[:2]
    x0, y0, x1, y1 = (int(box[0] * w), int(box[1] * h), int(box[2] * w), int(box[3] * h))
    bh = y1 - y0
    if bh < 2 or x1 - x0 < 2:
        return im
    src_y = min(h - bh, y1 + 4)                       # bande source, juste dessous
    patch = a[src_y:src_y + bh, x0:x1].copy()
    if patch.shape[0] != bh:
        return im
    # fondu sur les bords du raccord pour eviter une couture nette
    fy = np.ones(bh)
    fx = np.ones(x1 - x0)
    n = max(1, int(bh * feather))
    fy[:n] = np.linspace(0, 1, n)
    fy[-n:] = np.linspace(1, 0, n)
    m = max(1, int((x1 - x0) * feather * 0.4))
    fx[:m] = np.linspace(0, 1, m)
    blend = np.clip(fy[:, None] * fx[None, :] * 1.6, 0, 1)[..., None]
    a[y0:y1, x0:x1] = a[y0:y1, x0:x1] * (1 - blend) + patch * blend
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8))


def center_square(im, frac=1.0, ox=0.5, oy=0.5):
    """Sous-carre de cote frac*min(w,h), centre en (ox,oy) relatif."""
    w, h = im.size
    s = int(min(w, h) * frac)
    cx = int(ox * w)
    cy = int(oy * h)
    x0 = max(0, min(w - s, cx - s // 2))
    y0 = max(0, min(h - s, cy - s // 2))
    return im.crop((x0, y0, x0 + s, y0 + s))


# --------------------------------------------------------------------------
# 2. Tuilage (seamless)
# --------------------------------------------------------------------------
def _fade(n):
    """Rampe cosinus 0 -> 1 sur n echantillons."""
    x = np.arange(n, dtype=np.float64) / max(1, n)
    return 0.5 - 0.5 * np.cos(math.pi * x)


def seamless_crossfade(arr, band=0.14, axes=(1, 0)):
    """Rend un tableau HxWxC tuilable par fondu enchaine circulaire.

    La tuile fait T = N - b. Sur la bande [0,b) on fond src[x] (poids alpha)
    avec src[x+T] (poids 1-alpha) : la sortie recolle exactement sur elle-meme
    aux bords traites. axes=(1,) ne rend tuilable qu'horizontalement.
    """
    a = arr.astype(np.float64)
    for axis in axes:
        a = np.moveaxis(a, axis, 0)
        n = a.shape[0]
        b = max(2, int(n * band))
        t = n - b
        alpha = _fade(b).reshape(-1, *([1] * (a.ndim - 1)))
        head = alpha * a[:b] + (1.0 - alpha) * a[t:t + b]
        out = np.concatenate([head, a[b:t]], axis=0)
        a = np.moveaxis(out, 0, axis)
    return a


def seamless_mirror(arr):
    """Tuilage parfait par miroir : zero flou, mais symetrie visible."""
    h, w = arr.shape[:2]
    half = arr[: h // 2, : w // 2]
    top = np.concatenate([half, half[:, ::-1]], axis=1)
    return np.concatenate([top, top[::-1]], axis=0)


AXES = {"xy": (1, 0), "x": (1,), "y": (0,)}


def make_seamless(im, mode="crossfade", band=0.14, axes="xy"):
    a = np.asarray(im).astype(np.float64)
    if mode == "mirror":
        out = seamless_mirror(a)
    elif mode == "none":
        out = a
    else:
        out = seamless_crossfade(a, band, AXES.get(axes, (1, 0)))
    return Image.fromarray(np.clip(out, 0, 255).astype(np.uint8))


def tiling_error(im):
    """Visibilite de la couture, relative au contraste interne de la texture.

    On compare le saut entre les deux bords opposes (qui deviennent voisins
    une fois la texture repetee) au saut moyen entre colonnes/lignes voisines.
    ~1.0 = couture invisible ; > 2 = raccord qui se voit en jeu.
    """
    a = np.asarray(im).astype(np.float64)
    seam_x = np.abs(a[:, 0] - a[:, -1]).mean()
    seam_y = np.abs(a[0, :] - a[-1, :]).mean()
    inner_x = np.abs(np.diff(a, axis=1)).mean()
    inner_y = np.abs(np.diff(a, axis=0)).mean()
    rx = seam_x / max(inner_x, 1e-6)
    ry = seam_y / max(inner_y, 1e-6)
    return max(rx, ry)


# --------------------------------------------------------------------------
# 2b. Teinte de biome
# --------------------------------------------------------------------------
# Minecraft multiplie l'herbe / le feuillage par la couleur du biome. Une
# texture deja verte deviendrait vert-olive tres sombre : on la "dé-teinte"
# pour que  texture x teinte  redonne la couleur d'origine.
TINT_GRASS = (0x91 / 255, 0xBD / 255, 0x59 / 255)   # plaines
TINT_FOLIAGE = (0x77 / 255, 0xAB / 255, 0x2F / 255)


def detint(im, tint=TINT_GRASS, sat_keep=0.55):
    """Prepare une texture qui sera multipliee par la teinte du biome.

    Diviser betement par la teinte fait exploser le bleu (herbe fluo). On
    desature vers le gris - c'est la teinte qui remettra la couleur - puis on
    ajuste le gain pour que  resultat x teinte  garde la luminosite d'origine.
    """
    a = np.asarray(im).astype(np.float64)
    gray = (0.299 * a[..., 0] + 0.587 * a[..., 1] + 0.114 * a[..., 2])[..., None]
    base = gray + (a - gray) * sat_keep

    t = np.array(tint, dtype=np.float64)
    target = a.mean(axis=(0, 1))
    got = (base.mean(axis=(0, 1)) * t)
    # gain volontairement modere : une texture poussee au blanc devient
    # delavee des que la teinte de biome est faible ou absente (serveurs)
    gain = float(np.clip((target / np.maximum(got, 1e-6)).mean(), 1.0, 1.35))

    out = np.clip(base * gain, 0, 255)
    return Image.fromarray(out.astype(np.uint8))


def tame_highlights(im, pct=92, keep=0.45):
    """Comprime les hautes lumieres (fleurs blanches, reflets brulés).

    Sur une photo d'herbe, les paquerettes deviennent des taches blanches
    saturees des que la texture est desaturee pour la teinte de biome.
    """
    a = np.asarray(im.convert("RGB")).astype(np.float64)
    lum = 0.299 * a[..., 0] + 0.587 * a[..., 1] + 0.114 * a[..., 2]
    thr = np.percentile(lum, pct)
    over = np.clip(lum - thr, 0, None)
    factor = np.where(lum > thr, (thr + over * keep) / np.maximum(lum, 1e-6), 1.0)
    return Image.fromarray(np.clip(a * factor[..., None], 0, 255).astype(np.uint8))


def calibrate(im, ref, strength=0.75, desaturate=0.0):
    """Rapproche la couleur moyenne de `im` de celle de la texture vanilla `ref`.

    Sans cela, les blocs du pack detonnent a cote des blocs restes vanilla :
    des planches trop claires, une terre trop sombre. Le contraste et le grain
    de la texture sont conserves, seule la moyenne bouge.
    """
    a = np.asarray(im.convert("RGB")).astype(np.float64)
    if desaturate > 0:
        gray = (0.299 * a[..., 0] + 0.587 * a[..., 1] + 0.114 * a[..., 2])[..., None]
        a = gray + (a - gray) * (1.0 - desaturate)
    src = a.mean(axis=(0, 1))
    tgt = np.asarray(ref.convert("RGB")).astype(np.float64).mean(axis=(0, 1))
    gain = np.clip(tgt / np.maximum(src, 1e-6), 0.5, 2.0)
    gain = 1.0 + (gain - 1.0) * strength
    return Image.fromarray(np.clip(a * gain, 0, 255).astype(np.uint8))


def apply_tint(im, tint=TINT_GRASS):
    """Simule le rendu en jeu : texture x couleur de biome."""
    a = np.asarray(im.convert("RGB")).astype(np.float64)
    return Image.fromarray(np.clip(a * np.array(tint), 0, 255).astype(np.uint8))


# --------------------------------------------------------------------------
# 3. Mise a l'echelle finale
# --------------------------------------------------------------------------
def to_texture(im, size=128, sharpen=True):
    out = im.resize((size, size), Image.LANCZOS)
    if sharpen:
        out = out.filter(ImageFilter.UnsharpMask(radius=1.2, percent=45, threshold=3))
    return out


# --------------------------------------------------------------------------
# 4. Height -> normal / AO  (LabPBR 1.3)
# --------------------------------------------------------------------------
def _wrap_blur(a, r):
    """Flou gaussien circulaire (respecte le tuilage)."""
    if r <= 0:
        return a
    p = int(math.ceil(r * 3))
    pad = np.pad(a, p, mode="wrap")
    img = Image.fromarray(np.clip(pad, 0, 255).astype(np.uint8))
    img = img.filter(ImageFilter.GaussianBlur(r))
    return np.asarray(img).astype(np.float64)[p:-p, p:-p]


def height_from(im, height_img=None, invert=False, detail=0.55):
    """Heightmap 0..1. Utilise la carte N et B fournie si dispo, sinon la luminance."""
    if height_img is not None:
        src = np.asarray(height_img.convert("L").resize(im.size, Image.LANCZOS)).astype(np.float64)
    else:
        a = np.asarray(im).astype(np.float64)
        src = 0.299 * a[..., 0] + 0.587 * a[..., 1] + 0.114 * a[..., 2]
    if invert:
        src = 255.0 - src
    # separe le relief general (basse frequence) du grain (haute frequence)
    low = _wrap_blur(src, max(1.0, im.size[0] / 24.0))
    high = src - low
    h = low + high * detail
    lo, hi = np.percentile(h, 1), np.percentile(h, 99)
    if hi - lo < 1e-6:
        return np.zeros_like(h)
    return np.clip((h - lo) / (hi - lo), 0.0, 1.0)


def normal_from_height(h, strength=2.4):
    """Gradient circulaire -> normale tangente."""
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * 0.5
    dy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * 0.5
    dx = (dx + 0.5 * (np.roll(dx, 1, 0) + np.roll(dx, -1, 0))) / 2.0
    dy = (dy + 0.5 * (np.roll(dy, 1, 1) + np.roll(dy, -1, 1))) / 2.0
    nx = -dx * strength * h.shape[0] / 32.0
    ny = -dy * strength * h.shape[0] / 32.0
    nz = np.ones_like(h)
    ln = np.sqrt(nx * nx + ny * ny + nz * nz)
    return nx / ln, ny / ln, nz / ln


def ao_from_height(h, radius_frac=0.09, floor=0.62):
    """Occlusion ambiante : seuls les creux s'assombrissent.

    Une AO centree sur 0.5 assombrit toute la texture de moitie en jeu. On
    reste donc proche de 1 (pas d'occlusion) et on ne creuse que les cavites.
    """
    r = max(1.0, h.shape[0] * radius_frac)
    local = _wrap_blur(h * 255.0, r) / 255.0
    ao = 1.0 - np.clip((local - h) * 2.0, 0.0, 1.0) * (1.0 - floor)
    return np.clip(ao, 0.0, 1.0)


# Profondeur de relief ecrite dans le canal height (POM des shaders).
# Une plage 0..255 fait creuser le POM au maximum : les faces se deforment en
# lamelles et deux blocs voisins ne se raccordent plus. On garde une couche
# mince, la surface restant proche de 255.
POM_DEPTH = 0.30


def build_normal_png(im, height_img=None, strength=2.4, invert=False, detail=0.55,
                     depth=POM_DEPTH):
    """LabPBR 1.3 : R=normal.x G=normal.y B=AO A=height (255 = surface)."""
    h = height_from(im, height_img, invert=invert, detail=detail)
    nx, ny, _ = normal_from_height(h, strength)
    ao = ao_from_height(h)
    h_out = 1.0 - (1.0 - h) * depth          # comprime vers le haut
    out = np.zeros((*h.shape, 4), dtype=np.uint8)
    out[..., 0] = np.clip(nx * 0.5 + 0.5, 0, 1) * 255
    out[..., 1] = np.clip(ny * 0.5 + 0.5, 0, 1) * 255
    out[..., 2] = ao * 255
    out[..., 3] = np.clip(h_out, 0, 1) * 255
    return Image.fromarray(out, "RGBA"), h


# --------------------------------------------------------------------------
# 5. Specular LabPBR 1.3 : R=smoothness G=F0 B=porosite/SSS A=emissif(255=aucun)
# --------------------------------------------------------------------------
MATERIALS = {
    "stone":        dict(smooth=38,  f0=12,  poro=30, sss=0,   emis=255, vary=0.35),
    "cobblestone":  dict(smooth=28,  f0=11,  poro=42, sss=0,   emis=255, vary=0.40),
    "brick":        dict(smooth=34,  f0=11,  poro=38, sss=0,   emis=255, vary=0.35),
    "deepslate":    dict(smooth=48,  f0=13,  poro=22, sss=0,   emis=255, vary=0.30),
    "polished":     dict(smooth=118, f0=14,  poro=8,  sss=0,   emis=255, vary=0.20),
    "wood":         dict(smooth=52,  f0=10,  poro=46, sss=0,   emis=255, vary=0.30),
    "bark":         dict(smooth=18,  f0=9,   poro=58, sss=0,   emis=255, vary=0.30),
    "dirt":         dict(smooth=14,  f0=8,   poro=62, sss=0,   emis=255, vary=0.25),
    "sand":         dict(smooth=22,  f0=10,  poro=52, sss=0,   emis=255, vary=0.25),
    "grass":        dict(smooth=48,  f0=14,  poro=0,  sss=120, emis=255, vary=0.25),
    "leaves":       dict(smooth=48,  f0=14,  poro=0,  sss=140, emis=255, vary=0.25),
    "metal_iron":   dict(smooth=190, f0=230, poro=0,  sss=0,   emis=255, vary=0.20),
    "metal_gold":   dict(smooth=205, f0=231, poro=0,  sss=0,   emis=255, vary=0.20),
    "metal_copper": dict(smooth=175, f0=234, poro=0,  sss=0,   emis=255, vary=0.20),
    "gem":          dict(smooth=225, f0=40,  poro=0,  sss=0,   emis=255, vary=0.15),
    "glass":        dict(smooth=245, f0=25,  poro=0,  sss=0,   emis=255, vary=0.10),
    "default":      dict(smooth=40,  f0=10,  poro=40, sss=0,   emis=255, vary=0.30),
}


def build_specular_png(im, material="default", height=None, emissive_mask=None):
    p = dict(MATERIALS.get(material, MATERIALS["default"]))
    a = np.asarray(im).astype(np.float64)
    lum = (0.299 * a[..., 0] + 0.587 * a[..., 1] + 0.114 * a[..., 2]) / 255.0
    lum = (lum - lum.mean()) * p["vary"]

    smooth = np.clip(p["smooth"] / 255.0 + lum * 0.5, 0.02, 0.98)
    if height is not None:            # les creux restent plus rugueux
        smooth = np.clip(smooth * (0.75 + 0.35 * height), 0.02, 0.98)

    out = np.zeros((*lum.shape, 4), dtype=np.uint8)
    out[..., 0] = smooth * 255
    out[..., 1] = p["f0"]
    out[..., 2] = p["sss"] if p["sss"] else p["poro"]
    if emissive_mask is not None:
        e = np.clip(emissive_mask, 0, 1)
        out[..., 3] = np.where(e > 0.02, np.clip(e * 254, 0, 254), 255).astype(np.uint8)
    else:
        out[..., 3] = p["emis"]
    return Image.fromarray(out, "RGBA")
