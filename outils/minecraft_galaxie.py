# -*- coding: utf-8 -*-
"""Pack Minecraft « Galaxie » complet, pour Minecraft 26.x.

Blocs (4 planches Gemini + variantes calculées : bois, couleurs, pierres, cuivre...), objets,
HUD (coeurs, faim, armure, bulles, barre d'objets, expérience, viseur), boutons et fonds des
menus, soleil et phases de lune, ciel de l'End, panorama du menu principal, eau et lave animées.
Chaque bloc a ses cartes PBR au format LabPBR 1.3 pour les shaders (Iris) :
_n = relief + occlusion + hauteur, _s = brillance, reflets et lueurs (les étoiles brillent).

Usage : python -I outils/minecraft_galaxie.py   ->  packs/Minecraft/Galaxie.zip
Le jar du jeu sert seulement à connaître les noms et tailles des textures
(variable MINECRAFT_JAR, sinon l'installation CurseForge de la 26.3).
"""
import io
import json
import os
import sys
import zipfile

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ICI = os.path.dirname(os.path.abspath(__file__))
APP = os.path.dirname(ICI)
PL = os.path.join(ICI, "planches")
sys.path.insert(0, ICI)
_argv, sys.argv = sys.argv, [sys.argv[0], PL, APP]   # faire_packs_jeux lit ses dossiers dans sys.argv
import faire_packs_jeux as J   # noqa: E402  découpe des blocs, png, zip
import faire_packs as F        # noqa: E402  détourage sur fond magenta
import texgen as T             # noqa: E402  cartes PBR (reprises du pack Prisma)
sys.argv = _argv

TX = "assets/minecraft/textures/"
JAR = os.environ.get("MINECRAFT_JAR") or os.path.join(
    os.path.expanduser("~"), "curseforge", "minecraft", "Install", "versions", "26.3", "26.3.jar")
JARZ = zipfile.ZipFile(JAR) if os.path.exists(JAR) else None
NOMS = ({n[len(TX):-4] for n in JARZ.namelist() if n.startswith(TX) and n.endswith(".png")}
        if JARZ else None)
C = J.COTE                 # 64 pixels par bloc
f, PBR, absents = {}, {}, []
EMIS = {}                  # masques d'émission calculés en même temps qu'une image

PLANCHE3 = [["iron_block", "gold_block", "diamond_block", "emerald_block"],
            ["redstone_block", "lapis_block", "coal_block", "copper_block"],
            ["emerald_ore", "copper_ore", "furnace_front", "furnace_front_on"],
            ["furnace_side", "furnace_top", "crafting_table_front", "crafting_table_side"]]
PLANCHE4 = [["andesite", "diorite", "granite", "tuff"],
            ["calcite", "mossy_cobblestone", "smooth_stone", "clay"],
            ["terracotta", "end_stone", "purpur_block", "amethyst_block"],
            ["quartz_block_side", "magma", "farmland", "farmland_moist"]]
AUSSI = {"purpur_block": ["purpur_pillar", "purpur_pillar_top"], "amethyst_block": ["budding_amethyst"],
         "smooth_stone": ["smooth_stone_slab_side"], "tnt_side": ["tnt_top", "tnt_bottom"],
         "copper_ore": ["deepslate_copper_ore"], "emerald_ore": ["deepslate_emerald_ore"]}
# essence -> (rotation de teinte, saturation, luminosité) appliquée au bois bleu nuit du chêne
BOIS = {"spruce": (-40, 0.9, 0.75), "birch": (15, 0.35, 1.5), "jungle": (-65, 1.0, 1.0),
        "acacia": (150, 1.1, 1.1), "dark_oak": (15, 0.8, 0.55), "mangrove": (125, 1.0, 0.85),
        "cherry": (95, 0.75, 1.35), "pale_oak": (0, 0.15, 1.55), "bamboo": (185, 1.1, 1.35),
        "crimson": (105, 1.1, 0.8), "warped": (-50, 1.2, 1.1)}
TEINTURES = {"white": (249, 255, 254), "light_gray": (157, 157, 151), "gray": (71, 79, 82), "black": (29, 29, 33),
             "brown": (131, 84, 50), "red": (176, 46, 38), "orange": (249, 128, 29), "yellow": (254, 216, 61),
             "lime": (128, 199, 31), "green": (94, 124, 22), "cyan": (22, 156, 156), "light_blue": (58, 179, 218),
             "blue": (60, 68, 170), "purple": (137, 50, 184), "magenta": (199, 78, 189), "pink": (243, 139, 170)}
T.MATERIALS.setdefault("fabric", dict(smooth=22, f0=10, poro=0, sss=90, emis=255, vary=0.25))
T.MATERIALS.setdefault("snow", dict(smooth=70, f0=12, poro=0, sss=180, emis=255, vary=0.2))


# ------------------------------------------------------------------ outils
def existe(t):
    return NOMS is None or t in NOMS


def vanilla(t):
    """Image du jeu, lue seulement pour connaître une taille ou une transparence."""
    if JARZ is None:
        return None
    try:
        return Image.open(io.BytesIO(JARZ.read(TX + t + ".png"))).convert("RGBA")
    except KeyError:
        return None


def mettre(t, im, mat=None, emis=None):
    if not existe(t):
        absents.append(t)
        return False
    f[TX + t + ".png"] = J.png(im)
    if mat:
        PBR[t] = (im, mat, emis)
    return True


def meta(t, contenu):
    f[TX + t + ".png.mcmeta"] = json.dumps(contenu, indent=1).encode("utf-8")


def arr(im):
    return np.asarray(im.convert("RGBA")).astype(np.float32)


def vers_img(a):
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8), "RGBA")


def lum(a):
    return (a[..., 0] * 0.299 + a[..., 1] * 0.587 + a[..., 2] * 0.114) / 255.0


def sat_val(a):
    mx, mn = a[..., :3].max(2), a[..., :3].min(2)
    return (mx - mn) / (mx + 1), mx / 255.0


def teinter(im, couleur, force=1.0, clair=1.0):
    a = arr(im)
    t = np.array(couleur, np.float32) * (0.25 + 1.05 * lum(a)[..., None]) * clair
    a[..., :3] = a[..., :3] * (1 - force) + t * force
    return vers_img(a)


def hsv(im, dh=0, s=1.0, v=1.0):
    a = np.asarray(im.convert("RGBA"))
    h = np.asarray(Image.fromarray(np.ascontiguousarray(a[..., :3])).convert("HSV")).astype(np.float32)
    h[..., 0] = (h[..., 0] + dh * 256 / 360) % 256
    h[..., 1] = np.clip(h[..., 1] * s, 0, 255)
    h[..., 2] = np.clip(h[..., 2] * v, 0, 255)
    rgb = np.asarray(Image.fromarray(h.astype(np.uint8), "HSV").convert("RGB"))
    return Image.fromarray(np.dstack([rgb, a[..., 3]]), "RGBA")


def teinte_moyenne(im):
    h = np.asarray(im.convert("RGB").convert("HSV")).astype(np.float32)
    ang = h[..., 0] / 256 * 2 * np.pi
    w = h[..., 1] * h[..., 2]
    return float(np.degrees(np.arctan2((np.sin(ang) * w).sum(), (np.cos(ang) * w).sum())) % 360)


def melange(im, couleur, k):
    a = arr(im)
    c = np.array(couleur, np.float32) * (0.4 + 0.9 * lum(a)[..., None])
    a[..., :3] = a[..., :3] * (1 - k) + c * k
    return vers_img(a)


def bruit(n, graine, taille=8.0):
    """Bruit doux qui se raccorde sur les bords (entre 0 et 1)."""
    rng = np.random.default_rng(graine)
    k2 = np.fft.fftfreq(n)[:, None] ** 2 + np.fft.fftfreq(n)[None, :] ** 2
    r = np.real(np.fft.ifft2(np.fft.fft2(rng.standard_normal((n, n))) * np.exp(-2.0 * k2 * taille ** 2)))
    return (r - r.min()) / (np.ptp(r) + 1e-9)


def carre(ic, cote, marge=2):
    """Icône détourée centrée dans un carré (réduction en alpha prémultiplié : pas de liseré)."""
    w, h = ic.size
    k = (cote - 2 * marge) / max(w, h)
    ic = ic.convert("RGBa").resize((max(1, round(w * k)), max(1, round(h * k))), Image.LANCZOS).convert("RGBA")
    c = Image.new("RGBA", (cote, cote))
    c.alpha_composite(ic, ((cote - ic.size[0]) // 2, (cote - ic.size[1]) // 2))
    return c


# ------------------------------------------------------------------ retouches de blocs
def biseau(a, e=2, k=0.18):
    a[:e, :, :3] *= 1 + k
    a[:, :e, :3] *= 1 + k
    a[-e:, :, :3] *= 1 - k
    a[:, -e:, :3] *= 1 - k


def polir(im, cadre=True):
    a = arr(im.filter(ImageFilter.GaussianBlur(1.2)))
    moy = a[..., :3].mean()
    a[..., :3] = (a[..., :3] - moy) * 1.1 + moy * 1.05
    if cadre:
        biseau(a)
    return vers_img(a)


def briques(im, rangs=4, cols=2, decale=True, joint=0.5, e=2):
    a = arr(im)
    n = a.shape[0]
    h, w = n // rangs, n // cols
    m = np.ones((n, n), np.float32)
    clair = np.zeros((n, n), bool)
    for r in range(rangs):
        y = r * h
        m[y:y + e] = joint
        clair[(y + e) % n] = True
        off = w // 2 if decale and r % 2 else 0
        for c in range(cols):
            x = (c * w + off) % n
            m[y:y + h, x:x + e] = joint
            clair[y:y + h, (x + e) % n] = True
    a[..., :3] *= m[..., None]
    rgb = a[..., :3]
    rgb[clair & (m == 1)] *= 1.18
    return vers_img(a)


def ciseler(im):
    a = arr(im)
    n = a.shape[0]
    i = n // 5
    a[i:n - i, i:i + 2, :3] *= 0.7
    a[i:i + 2, i:n - i, :3] *= 0.7
    a[i:n - i, n - i - 2:n - i, :3] *= 1.25
    a[n - i - 2:n - i, i:n - i, :3] *= 1.25
    return vers_img(a)


def fissurer(im, graine=1):
    im = im.copy()
    d = ImageDraw.Draw(im)
    rng = np.random.default_rng(graine)
    n = im.size[0]
    for _ in range(3):
        x, y = (int(v) for v in rng.integers(0, n, 2))
        pts = [(x, y)]
        for _ in range(6):
            x += int(rng.integers(-8, 9))
            y += int(rng.integers(2, 10))
            pts.append((x, y))
        d.line(pts, fill=(10, 8, 20, 255), width=2)
    return im


def moussu(im, graine=3):
    a = arr(im)
    m = np.clip((bruit(a.shape[0], graine, 7) - 0.5) * 6, 0, 1)[..., None]
    mousse = np.array([40, 190, 170], np.float32) * (0.5 + 0.7 * lum(a)[..., None])
    a[..., :3] = a[..., :3] * (1 - m) + mousse * m
    return vers_img(a)


def cristaux(minerai):
    """Masque des cristaux d'un minerai : pixels colorés et clairs, la roche est sombre et terne."""
    s, v = sat_val(arr(minerai))
    return np.clip((s - 0.35) * 4, 0, 1) * np.clip((v - 0.3) * 3, 0, 1)


def transplanter(minerai, roche, couleur=None):
    m = cristaux(minerai)[..., None]
    a = arr(teinter(minerai, couleur, 0.9, 1.3) if couleur else minerai)
    r = arr(roche)
    r[..., :3] = r[..., :3] * (1 - m) + a[..., :3] * m
    return vers_img(r)


def pleurer(im):
    a = arr(im)
    n = a.shape[0]
    rng = np.random.default_rng(12)
    m = np.zeros((n, n), np.float32)
    for _ in range(14):
        x, y = (int(v) for v in rng.integers(0, n, 2))
        r = int(rng.integers(1, 3))
        m[max(0, y - r):y + r + 1, max(0, x - r):x + r + 1] = 1
    a[..., :3] = a[..., :3] * (1 - m[..., None]) + np.array([170, 80, 255], np.float32) * m[..., None]
    return vers_img(a), m


def neige_dessus(terre, neige):
    a, b = arr(terre), arr(neige)
    n = a.shape[0]
    for x in range(n):
        y = int(n * 0.25 + 3 * np.sin(x / n * 2 * np.pi * 3))
        a[:y, x] = b[:y, x]
    return vers_img(a)


def ajourer(im, part=0.16):
    a = arr(im)
    l = lum(a)
    a[..., 3] = np.where(l < np.quantile(l, part), 0, 255)
    return vers_img(a)


def beton(rgb, graine, poudre=False):
    n = C
    b = bruit(n, graine, 2.5 if poudre else 6)
    fin = np.random.default_rng(graine).random((n, n))
    k = 0.22 if poudre else 0.08
    a = np.full((n, n, 4), 255, np.float32)
    a[..., :3] = (np.array(rgb, np.float32) * (1 - k + 2 * k * b[..., None])
                  * (1 + (fin[..., None] - 0.5) * (0.18 if poudre else 0.05)))
    rgb_ = a[..., :3]
    et = fin > (0.985 if poudre else 0.993)          # quelques étoiles
    rgb_[et] = rgb_[et] * 0.4 + 255 * 0.6
    return vers_img(a)


def vitrail(verre, rgb, remplissage=0.42):
    a = arr(verre)
    vide = a[..., 3] < 128
    t = arr(teinter(verre, rgb, 0.6, 1.2))
    rgb_ = t[..., :3]
    rgb_[vide] = np.array(rgb, np.float32) * 0.9 + 25
    t[..., 3] = np.where(vide, 255 * remplissage, 255)
    return vers_img(t)


def bord_vitre(im):
    a = arr(im)
    n = a.shape[0]
    x0, x1 = n * 7 // 16, n * 9 // 16
    out = np.zeros_like(a)
    out[:, x0:x1] = a[:, :x1 - x0]
    out[:, x0:x1, 3] = 255
    return vers_img(out)


def etoiles(im):
    """Petits points très clairs (les étoiles peintes) : avec les shaders, ils brillent dans le noir."""
    l = lum(arr(im))
    return np.clip((l - T._wrap_blur(l, 3) - 0.16) * 5, 0, 1) * (l > 0.6)


# ------------------------------------------------------------------ matières PBR
def matiere(n):
    if "glass" in n or n == "ice" or n.startswith("frosted_ice"):
        return "glass"
    if n in ("packed_ice", "blue_ice") or "obsidian" in n:
        return "gem"
    if n.endswith("_ore"):
        return "stone"
    if n in ("iron_block", "netherite_block") or n.startswith(("furnace", "blast_furnace", "smoker")):
        return "metal_iron"
    if n == "gold_block":
        return "metal_gold"
    if "copper" in n:
        return "polished" if ("weathered" in n or "oxidized" in n) else "metal_copper"
    if n in ("diamond_block", "emerald_block", "lapis_block", "amethyst_block", "budding_amethyst",
             "redstone_block", "coal_block"):
        return "gem"
    if ("quartz" in n or "calcite" in n or n.startswith(("polished", "smooth", "cut_")) or n.endswith("concrete")
            or "purpur" in n or n == "end_stone_bricks"):
        return "polished"
    if "leaves" in n:
        return "leaves"
    if n == "grass_block_top":
        return "grass"
    if "wool" in n:
        return "fabric"
    if "snow" in n:
        return "snow"
    if ("planks" in n or "stripped" in n or n.endswith(("log_top", "stem_top")) or "bamboo" in n
            or n.startswith(("bookshelf", "crafting_table", "tnt"))):
        return "wood"
    if n.endswith(("_log", "_stem")):
        return "bark"
    if any(k in n for k in ("dirt", "farmland", "mud", "podzol", "mycelium", "clay", "gravel", "grass_block")):
        return "dirt"
    if "sand" in n and "stone" not in n:
        return "sand"
    if "brick" in n or "terracotta" in n or "tiles" in n:
        return "brick"
    if "deepslate" in n or "blackstone" in n or "tuff" in n:
        return "deepslate"
    if "cobble" in n:
        return "cobblestone"
    return "stone"


ECLAT_MINERAI = {"diamond": 0.35, "emerald": 0.35, "lapis": 0.3, "redstone": 0.7, "gold": 0.15, "quartz": 0.2}


def emission(n, im):
    if n in EMIS:
        return EMIS[n]
    a = arr(im)
    l = lum(a)
    if n == "glowstone":
        return 0.25 + 0.75 * l
    if n.endswith("_front_on"):
        return cristaux(im) * (l > 0.45)
    if n == "magma":
        return np.clip((l - 0.35) * 2.5, 0, 1)
    if n == "redstone_block":
        return np.clip((l - 0.3) * 2, 0, 1) * 0.7
    if n.endswith("_ore"):
        k = next((v for c, v in ECLAT_MINERAI.items() if c in n), 0)
        return np.maximum(cristaux(im) * k, etoiles(im) * 0.4)
    if (n in J.TEINTES or "snow" in n or "ice" in n or "quartz" in n or "calcite" in n
            or "leaves" in n or "glass" in n):
        return None
    if matiere(n) in ("metal_iron", "metal_gold", "metal_copper", "gem", "glass", "polished"):
        return None                      # un reflet sur du métal n'est pas une étoile
    e = etoiles(im) * 0.45
    return e if e.max() > 0.05 else None


# ------------------------------------------------------------------ blocs
def planche(fichier, noms):
    p = os.path.join(PL, fichier)
    if not os.path.exists(p):
        print("  (planche absente : %s)" % fichier)
        return {}
    im = Image.open(p).convert("RGB")
    return {noms[k // 4][k % 4]: J.bloc(c, noms[k // 4][k % 4]) for k, c in enumerate(J.cases(im, 4, 4))}


def blocs():
    B = {}
    for fichier, noms in (("minecraft-galaxie-gemini-1.png", J.PLANCHE1), ("minecraft-galaxie-gemini-2.png", J.PLANCHE2),
                          ("minecraft-galaxie-gemini-3.png", PLANCHE3), ("minecraft-galaxie-gemini-4.png", PLANCHE4)):
        B.update(planche(fichier, noms))
    if "oak_leaves" in B:
        B["oak_leaves"] = ajourer(B["oak_leaves"])
    if "ice" in B:
        a = arr(B["ice"])
        a[..., 3] = 215                       # glace un peu transparente, comme dans le jeu
        B["ice"] = vers_img(a)
    V = {}
    for nom, autres in list(J.AUSSI.items()) + list(AUSSI.items()):
        if nom in B:
            for x in autres:
                V[x] = B[nom]

    def si(*noms):
        return all(x in B for x in noms)

    # pierres et dérivés
    if si("stone_bricks"):
        sb = B["stone_bricks"]
        V.update(mossy_stone_bricks=moussu(sb, 5), cracked_stone_bricks=fissurer(sb, 2), chiseled_stone_bricks=ciseler(sb))
    for r in ("andesite", "diorite", "granite"):
        if si(r):
            V["polished_" + r] = polir(B[r])
    if si("deepslate"):
        pd = polir(B["deepslate"])
        V.update(polished_deepslate=pd, deepslate_bricks=briques(pd, 4, 2), deepslate_tiles=briques(pd, 4, 4, False),
                 chiseled_deepslate=ciseler(pd))
        V["cracked_deepslate_bricks"] = fissurer(V["deepslate_bricks"], 3)
        V["cracked_deepslate_tiles"] = fissurer(V["deepslate_tiles"], 4)
        bs = hsv(B["deepslate"], 25, 1.3, 0.55)                        # pierre noire violacée
        pb = polir(bs)
        V.update(blackstone=bs, blackstone_top=bs, polished_blackstone=pb,
                 polished_blackstone_bricks=briques(pb, 4, 2), chiseled_polished_blackstone=ciseler(pb))
        V["cracked_polished_blackstone_bricks"] = fissurer(V["polished_blackstone_bricks"], 6)
    if si("tuff"):
        pt = polir(B["tuff"])
        tb = briques(pt, 4, 2)
        V.update(polished_tuff=pt, tuff_bricks=tb, chiseled_tuff=ciseler(pt), chiseled_tuff_top=pt,
                 chiseled_tuff_bricks=ciseler(tb), chiseled_tuff_bricks_top=tb)
    if si("end_stone"):
        V["end_stone_bricks"] = briques(polir(B["end_stone"], False), 4, 2)
    if si("quartz_block_side"):
        q = B["quartz_block_side"]
        for x in ("quartz_block_top", "quartz_block_bottom", "quartz_pillar", "quartz_pillar_top"):
            V[x] = q
        V.update(quartz_bricks=briques(q, 4, 2, joint=0.8), chiseled_quartz_block=ciseler(q), chiseled_quartz_block_top=ciseler(q))
    if si("sandstone"):
        s = B["sandstone"]
        rs = hsv(s, -28, 1.15, 0.92)
        V.update(cut_sandstone=polir(s), chiseled_sandstone=ciseler(s), red_sandstone=rs, red_sandstone_top=rs,
                 red_sandstone_bottom=rs, cut_red_sandstone=polir(rs), chiseled_red_sandstone=ciseler(rs))
    if si("sand"):
        V["red_sand"] = hsv(B["sand"], -28, 1.15, 0.92)
    if si("netherrack"):
        nb = hsv(polir(B["netherrack"], False), -10, 1.0, 0.55)
        V.update(nether_bricks=briques(nb, 4, 2), chiseled_nether_bricks=ciseler(nb),
                 red_nether_bricks=briques(hsv(nb, -15, 1.3, 1.25), 4, 2))
        V["cracked_nether_bricks"] = fissurer(V["nether_bricks"], 7)
        if si("gold_ore"):
            V["nether_gold_ore"] = transplanter(B["gold_ore"], B["netherrack"])
        if si("diamond_ore"):
            V["nether_quartz_ore"] = transplanter(B["diamond_ore"], B["netherrack"], (235, 235, 245))
    if si("obsidian"):
        V["crying_obsidian"], EMIS["crying_obsidian"] = pleurer(B["obsidian"])
    if si("dirt"):
        d = B["dirt"]
        pm = polir(hsv(d, 0, 0.9, 0.75), False)
        V.update(coarse_dirt=hsv(d, 0, 1.1, 0.8), rooted_dirt=fissurer(d, 9), podzol_top=hsv(d, 30, 1.4, 0.8),
                 podzol_side=d, mycelium_top=melange(d, (130, 70, 190), 0.55), mycelium_side=d,
                 dirt_path_top=polir(hsv(d, 0, 0.9, 1.1), False), dirt_path_side=d, mud=hsv(d, 0, 0.8, 0.55),
                 packed_mud=pm, mud_bricks=briques(pm, 4, 2))
        if si("snow"):
            V["grass_block_snow"] = neige_dessus(d, B["snow"])
    if si("ice"):
        V.update(packed_ice=melange(B["ice"], (210, 230, 255), 0.35), blue_ice=hsv(B["ice"], 8, 1.4, 0.85))
        for k in range(4):
            V["frosted_ice_%d" % k] = B["ice"]
    # métaux
    if si("copper_block"):
        for nom, k in (("copper_block", 0), ("exposed_copper", 0.3), ("weathered_copper", 0.6), ("oxidized_copper", 0.9)):
            im = B["copper_block"] if k == 0 else melange(B["copper_block"], (70, 175, 150), k)
            if k:
                V[nom] = im
            pre = "" if k == 0 else nom.replace("copper", "")
            V[pre + "cut_copper"] = briques(im, 2, 2, False, 0.55)
            V[pre + "chiseled_copper"] = ciseler(im)
    if si("iron_block"):
        V["netherite_block"] = melange(B["iron_block"], (60, 45, 85), 0.75)
    for face in ("front", "front_on", "side", "top"):
        if si("furnace_" + face):
            V["blast_furnace_" + face] = hsv(B["furnace_" + face], -40, 1.0, 0.8)
            V["smoker_" + face] = hsv(B["furnace_" + face], 160, 0.9, 0.95)
    if si("furnace_top"):
        V["smoker_bottom"] = V["smoker_top"]
    # bois
    if si("oak_planks", "oak_log", "oak_log_top"):
        for w, p in [("oak", None)] + list(BOIS.items()):
            if p is None:
                pl, lg, lt = B["oak_planks"], B["oak_log"], B["oak_log_top"]
            else:   # l'écorce prend la teinte des planches de son essence
                dl = (teinte_moyenne(B["oak_planks"]) + p[0] - teinte_moyenne(B["oak_log"])) % 360
                pl = hsv(B["oak_planks"], *p)
                lg, lt = (hsv(x, dl, p[1], p[2] * 0.85) for x in (B["oak_log"], B["oak_log_top"]))
            st = hsv(pl.rotate(90), 0, 0.9, 1.15)        # bois écorcé : le veinage, sans écorce
            stt = hsv(lt, 0, 0.85, 1.15)
            if w == "bamboo":
                noms = ("bamboo_block", "bamboo_block_top", "stripped_bamboo_block", "stripped_bamboo_block_top")
                V["bamboo_mosaic"] = ciseler(pl)
            elif w in ("crimson", "warped"):
                noms = (w + "_stem", w + "_stem_top", "stripped_%s_stem" % w, "stripped_%s_stem_top" % w)
            else:
                noms = (w + "_log", w + "_log_top", "stripped_%s_log" % w, "stripped_%s_log_top" % w)
            V[w + "_planks"] = pl
            V.update(zip(noms, (lg, lt, st, stt)))
    if si("oak_leaves"):
        lv = B["oak_leaves"]
        for w in ("spruce", "birch", "jungle", "acacia", "dark_oak", "mangrove"):
            V[w + "_leaves"] = lv                        # gris : le jeu les teinte selon le biome
        V.update(cherry_leaves=teinter(lv, (240, 140, 200)), azalea_leaves=teinter(lv, (60, 190, 170)),
                 flowering_azalea_leaves=teinter(lv, (90, 200, 190)), pale_oak_leaves=teinter(lv, (190, 200, 215)))
    # couleurs
    for k, (c, rgb) in enumerate(TEINTURES.items()):
        if si("white_wool") and c != "white":
            V[c + "_wool"] = teinter(B["white_wool"], rgb, 0.92)
        V[c + "_concrete"] = beton(rgb, 100 + k)
        V[c + "_concrete_powder"] = beton(rgb, 200 + k, True)
        if si("terracotta"):
            V[c + "_terracotta"] = teinter(B["terracotta"], np.array(rgb) * 0.7 + np.array((60, 50, 60)) * 0.3, 0.9)
        if si("glass"):
            V[c + "_stained_glass"] = vitrail(B["glass"], rgb)
            V[c + "_stained_glass_pane_top"] = bord_vitre(V[c + "_stained_glass"])
    if si("glass"):
        V["glass_pane_top"] = bord_vitre(B["glass"])
        V["tinted_glass"] = vitrail(B["glass"], (60, 30, 90), 0.8)
    tout = {**V, **B}
    for nom, im in sorted(tout.items()):
        mettre("block/" + nom, im, matiere(nom), emission(nom, im))
    mettre("block/grass_block_side_overlay", Image.new("RGBA", (C, C)))
    print("blocs : %d (%d dessinés par Gemini, %d calculés)" % (len(tout), len(B), len(tout) - len(B)))
    return tout


# ------------------------------------------------------------------ eau et lave animées
def ondes(n, images, graine, nb=48, kmax=5):
    """Vagues qui se raccordent sur les bords ET dans le temps (l'animation boucle sans à-coup)."""
    rng = np.random.default_rng(graine)
    y, x = np.mgrid[0:n, 0:n] * (2 * np.pi / n)
    t = np.arange(images)[:, None, None] * (2 * np.pi / images)
    out = np.zeros((images, n, n), np.float32)
    for _ in range(nb):
        kx, ky = (int(v) for v in rng.integers(-kmax, kmax + 1, 2))
        if kx == 0 and ky == 0:
            continue
        w = int(rng.integers(1, 3)) * (1 if rng.random() < 0.5 else -1)
        out += np.cos(kx * x + ky * y + rng.random() * 2 * np.pi + w * t) / np.hypot(kx, ky) ** 1.2
    return (out - out.min()) / (np.ptp(out) + 1e-9)


def scintillement(n, images, graine, nb=14):
    rng = np.random.default_rng(graine)
    et = np.zeros((images, n, n), np.float32)
    for _ in range(nb):
        x, y = (int(v) for v in rng.integers(0, n, 2))
        ph = rng.random() * 2 * np.pi
        for i in range(images):
            b = max(0.0, np.sin(2 * np.pi * i / images + ph)) ** 3
            et[i, y, x] += b
            for dy, dx in ((0, 1), (1, 0), (0, -1), (-1, 0)):
                et[i, (y + dy) % n, (x + dx) % n] += b * 0.4
    return et


def bande(images_rgba, defile):
    n = images_rgba[0].shape[0]
    k = len(images_rgba)
    return vers_img(np.concatenate([np.roll(im, i * n // k, axis=0) if defile else im
                                    for i, im in enumerate(images_rgba)], axis=0))


def eau_lave():
    k = 32
    for nom, n, defile in (("water_still", C, False), ("water_flow", 2 * C, True)):
        o, et = ondes(n, k, 21), scintillement(n, k, 5 if n == C else 6, 14 if n == C else 40)
        imgs = []
        for i in range(k):
            g = 150 + 70 * o[i] + 120 * et[i]          # gris : le jeu teinte l'eau selon le biome
            imgs.append(np.dstack([g, g, g, np.full_like(g, 185)]))
        if mettre("block/" + nom, bande(imgs, defile)):
            meta("block/" + nom, {"animation": {"frametime": 2}})
    pos = [0.0, 0.45, 0.75, 0.92, 1.0]
    couleurs = np.array([(110, 18, 8), (225, 80, 15), (255, 170, 40), (255, 235, 120), (255, 252, 220)], np.float32)
    k = 20
    for nom, n, defile in (("lava_still", C, False), ("lava_flow", 2 * C, True)):
        o = ondes(n, k, 31, 60, 6)
        r = (1 - np.abs(2 * o - 1)) ** 1.6                  # veines de plasma, comme la surface du soleil
        imgs = [np.dstack([np.interp(r[i], pos, couleurs[:, c]) for c in range(3)] + [np.full((n, n), 255.0)])
                for i in range(k)]
        if mettre("block/" + nom, bande(imgs, defile)):
            meta("block/" + nom, {"animation": {"frametime": 3}})


# ------------------------------------------------------------------ objets
OUTILS = ["sword", "pickaxe", "axe", "shovel"]
OBJETS = {"minecraft-galaxie-objets-1.png": ["diamond", "emerald", "iron_ingot", "gold_ingot", "copper_ingot", "coal",
                                             "redstone", "lapis_lazuli", "stick", "apple", "bread", "cooked_beef",
                                             "golden_apple", "ender_pearl", "bucket", "water_bucket"],
          "minecraft-galaxie-objets-2.png": [t + "_" + o for t in ("wooden", "stone", "iron", "diamond") for o in OUTILS]}


def recolorer(im, couleur, masque):
    a = arr(im)
    m = masque(a)[..., None] * (a[..., 3:4] > 0)
    t = arr(teinter(im, couleur, 1.0, 1.15))
    a[..., :3] = a[..., :3] * (1 - m) + t[..., :3] * m
    return vers_img(a)


def gris_clair(a):        # métal argenté (tête d'outil, seau) ; le manche bleu nuit reste
    s, v = sat_val(a)
    return np.clip((0.32 - s) * 6, 0, 1) * np.clip((v - 0.25) * 4, 0, 1)


def cristal_clair(a):
    s, v = sat_val(a)
    return np.clip((v - 0.45) * 5, 0, 1) * np.clip((s - 0.12) * 6, 0, 1)


def bleu_liquide(a):
    s, v = sat_val(a)
    return np.clip((a[..., 2] - a[..., 0] - 30) / 40, 0, 1) * np.clip((s - 0.3) * 4, 0, 1)


def objets():
    I = {}
    for fichier, noms in OBJETS.items():
        p = os.path.join(PL, fichier)
        if not os.path.exists(p):
            print("  (planche absente : %s)" % fichier)
            continue
        for nom, ic in zip(noms, F.grille_nette(Image.open(p).convert("RGB"), n=4)):
            I[nom] = carre(ic, 64, 1)
    for o in OUTILS:
        if "iron_" + o in I:
            I["golden_" + o] = recolorer(I["iron_" + o], (255, 200, 60), gris_clair)
            I["copper_" + o] = recolorer(I["iron_" + o], (230, 120, 70), gris_clair)
        if "diamond_" + o in I:
            I["netherite_" + o] = recolorer(I["diamond_" + o], (80, 62, 100), cristal_clair)
    if "water_bucket" in I:
        I["lava_bucket"] = recolorer(I["water_bucket"], (255, 120, 30), bleu_liquide)
        I["milk_bucket"] = recolorer(I["water_bucket"], (245, 245, 250), bleu_liquide)
    if "golden_apple" in I:
        I["enchanted_golden_apple"] = I["golden_apple"]
    for nom, im in I.items():
        mettre("item/" + nom, im)
    print("objets : %d" % len(I))


# ------------------------------------------------------------------ HUD
def moitie(im, gauche=True):
    a = arr(im)
    w = a.shape[1] // 2
    if gauche:
        a[:, w:, 3] = 0
    else:
        a[:, :w, 3] = 0
    return vers_img(a)


def eclairer(im, k=0.4):
    a = arr(im)
    a[..., :3] = a[..., :3] * (1 - k) + 255 * k
    return vers_img(a)


def silhouette(im, couleur=(18, 22, 48), alpha=0.9):
    a = arr(im)
    a[..., :3] = couleur
    a[..., 3] *= alpha
    return vers_img(a)


def cadre(d, boite, couleurs, rayon=3):
    x0, y0, x1, y1 = boite
    for i, c in enumerate(couleurs):
        d.rounded_rectangle([x0 + i, y0 + i, x1 - i, y1 - i], max(0, rayon - i), outline=c)


def petites_etoiles(d, boites, graine):
    rng = np.random.default_rng(graine)
    for (x0, y0, x1, y1) in boites:
        for _ in range(2):
            x, y = int(rng.integers(x0, x1)), int(rng.integers(y0, y1))
            d.point([(x, y)], fill=(255, 255, 255, 255))
            d.point([(x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1)], fill=(190, 220, 255, 160))


def barre(w, h, couleurs, fond=False):
    a = np.zeros((h, w, 4), np.float32)
    if fond:
        a[...] = (10, 10, 30, 225)
    else:
        xs = np.linspace(0, 1, w)
        pos = np.linspace(0, 1, len(couleurs))
        for c in range(3):
            a[..., c] = np.interp(xs, pos, [k[c] for k in couleurs])[None, :]
        a[..., 3] = 255
        a[:max(1, h // 4), :, :3] = a[:max(1, h // 4), :, :3] * 0.6 + 255 * 0.4
    im = vers_img(a)
    d = ImageDraw.Draw(im)
    d.rectangle([0, 0, w - 1, h - 1], outline=(110, 90, 210, 255) if fond else None)
    if not fond:
        petites_etoiles(d, [(2, 1, w - 2, h - 1)] * 6, 9)
    return im


def hud():
    H = "gui/sprites/hud/"
    p = os.path.join(PL, "minecraft-galaxie-hud.png")
    if os.path.exists(p):
        noms = ["full", "container", "poisoned", "withered", "frozen", "absorbing", "food", "armor", "air"]
        I = {k: carre(v, 36, 1) for k, v in zip(noms, F.grille_nette(Image.open(p).convert("RGB"), n=3))}
        coeurs = sorted(x[len(H) + 6:] for x in (NOMS or ()) if x.startswith(H + "heart/")) or [
            "container", "full", "half", "hardcore_full", "hardcore_half"]
        for c in coeurs:
            base = next((k for k in ("poisoned", "withered", "frozen", "absorbing") if c.startswith(k)), "full")
            im = I["container"] if "container" in c else I[base]
            if "_half" in c or c == "half":
                im = moitie(im)
            if "blinking" in c:
                im = eclairer(im)
            mettre(H + "heart/" + c, im)
        faim = teinter(I["food"], (120, 170, 50), 0.65)
        vide = silhouette(I["food"])
        for nom, im in (("food_full", I["food"]), ("food_half", moitie(I["food"], False)), ("food_empty", vide),
                        ("food_full_hunger", faim), ("food_half_hunger", moitie(faim, False)),
                        ("food_empty_hunger", teinter(vide, (40, 70, 20), 0.6)),
                        ("armor_full", I["armor"]), ("armor_half", moitie(I["armor"])), ("armor_empty", silhouette(I["armor"])),
                        ("air", I["air"]), ("air_bursting", eclairer(carre(I["air"], 36, 0), 0.3)),
                        ("air_empty", silhouette(I["air"], (40, 60, 110), 0.35))):
            mettre(H + nom, im)
    # barre d'objets (dessinée au double de la taille du jeu)
    im = Image.new("RGBA", (364, 44))
    d = ImageDraw.Draw(im)
    d.rounded_rectangle([0, 0, 363, 43], 6, fill=(8, 10, 30, 190), outline=(120, 80, 220, 255), width=2)
    cases = []
    for i in range(9):
        x = 2 + i * 40
        d.rectangle([x + 2, 4, x + 37, 40], fill=(16, 20, 52, 150))
        cadre(d, (x + 2, 4, x + 37, 40), [(70, 190, 255, 230), (40, 110, 200, 160)], 2)
        cases.append((x + 3, 5, x + 36, 7))
    petites_etoiles(d, cases, 3)
    mettre(H + "hotbar", im)
    im = Image.new("RGBA", (48, 46))
    d = ImageDraw.Draw(im)
    cadre(d, (0, 0, 47, 45), [(255, 255, 255, 255), (255, 255, 255, 255), (120, 225, 255, 255), (80, 150, 255, 200)], 5)
    petites_etoiles(d, [(1, 1, 6, 6), (41, 39, 46, 44)], 4)
    mettre(H + "hotbar_selection", im)
    for nom, boite in (("hotbar_offhand_left", (0, 2, 44, 46)), ("hotbar_offhand_right", (14, 2, 57, 46))):
        im = Image.new("RGBA", (58, 48))
        d = ImageDraw.Draw(im)
        d.rounded_rectangle(boite, 5, fill=(8, 10, 30, 190), outline=(120, 80, 220, 255), width=2)
        cadre(d, (boite[0] + 3, boite[1] + 3, boite[2] - 3, boite[3] - 3), [(70, 190, 255, 230)], 2)
        mettre(H + nom, im)
    for nom, couleurs in (("experience_bar_progress", [(60, 200, 255), (150, 90, 255), (255, 110, 200)]),
                          ("jump_bar_progress", [(255, 200, 60), (255, 120, 40)]),
                          ("jump_bar_cooldown", [(90, 90, 120), (60, 60, 90)])):
        mettre(H + nom, barre(364, 10, couleurs))
    for nom in ("experience_bar_background", "jump_bar_background"):
        mettre(H + nom, barre(364, 10, None, True))
    im = Image.new("RGBA", (60, 60))
    ImageDraw.Draw(im).polygon([(30, 6), (33, 27), (54, 30), (33, 33), (30, 54), (27, 33), (6, 30), (27, 27)],
                               fill=(255, 255, 255, 255))
    mettre(H + "crosshair", im)


# ------------------------------------------------------------------ boutons et fonds des menus
def degrade(w, h, haut, bas):
    t = np.linspace(0, 1, h)[:, None, None]
    return np.repeat(np.array(haut, np.float32) * (1 - t) + np.array(bas, np.float32) * t, w, axis=1)


WIDGETS = {"button": ((36, 34, 92), (16, 16, 48), (110, 100, 220), 3),
           "button_highlighted": ((60, 52, 140), (26, 24, 80), (130, 230, 255), 3),
           "button_disabled": ((22, 22, 34), (12, 12, 20), (55, 55, 75), 3),
           "slider": ((14, 14, 36), (10, 10, 26), (80, 70, 170), 1),
           "slider_highlighted": ((20, 20, 50), (12, 12, 32), (130, 230, 255), 1),
           "slider_handle": ((150, 110, 255), (80, 50, 180), (230, 220, 255), 2),
           "slider_handle_highlighted": ((120, 230, 255), (60, 140, 230), (255, 255, 255), 2),
           "text_field": ((4, 4, 14), (4, 4, 14), (90, 80, 180), 1),
           "text_field_highlighted": ((4, 4, 14), (4, 4, 14), (130, 230, 255), 1)}


def menus(fond):
    for nom, (haut, bas, bord, b) in WIDGETS.items():
        t = "gui/sprites/widget/" + nom
        van = vanilla(t)
        w, h = (van.size if van else ((8, 20) if "handle" in nom else (200, 20)))
        w, h = 2 * w, 2 * h
        r = min(2 * b, 6)
        corps = Image.fromarray(np.dstack([degrade(w, h, haut, bas), np.zeros((h, w))]).astype(np.uint8), "RGBA")
        masque = Image.new("L", (w, h))
        ImageDraw.Draw(masque).rounded_rectangle([0, 0, w - 1, h - 1], r, fill=235)
        corps.putalpha(masque)
        d = ImageDraw.Draw(corps)
        d.rounded_rectangle([0, 0, w - 1, h - 1], r, outline=bord + (255,), width=2)
        if b >= 2:
            d.line([(r, 3), (w - r, 3)], fill=(255, 255, 255, 70), width=1)
        if mettre(t, corps) and JARZ is not None and TX + t + ".png.mcmeta" in JARZ.namelist():
            f[TX + t + ".png.mcmeta"] = JARZ.read(TX + t + ".png.mcmeta")   # découpe en 9 (en unités du jeu)
    for nom in ("menu_background", "menu_list_background", "inworld_menu_background", "inworld_menu_list_background",
                "tab_header_background", "header_separator", "footer_separator", "inworld_header_separator",
                "inworld_footer_separator"):
        van = vanilla("gui/" + nom)
        if van is None:
            continue
        w, h = van.size
        al = np.repeat(np.repeat(np.asarray(van)[..., 3].astype(np.float32), 4, 0), 4, 1)
        W, H = 4 * w, 4 * h
        if "separator" in nom:
            a = np.zeros((H, W, 4), np.float32)
            clair, sombre = (150, 110, 240), (20, 15, 45)
            a[:H // 2, :, :3] = clair if "header" in nom else sombre
            a[H // 2:, :, :3] = sombre if "header" in nom else clair
            a[..., 3] = al
        else:
            t = J.raccordable(np.asarray(fond.resize((W, H), Image.LANCZOS)).astype(np.float32))
            a = np.dstack([t * (0.55 if "list" in nom else 0.75), al])
        mettre("gui/" + nom, vers_img(a))


# ------------------------------------------------------------------ ciel
N_ASTRE, DISQUE = 256, 0.25
PHASES = {"full_moon": (0, 1), "waning_gibbous": (62, -1), "third_quarter": (90, -1), "waning_crescent": (128, -1),
          "new_moon": (180, 1), "waxing_crescent": (128, 1), "first_quarter": (90, 1), "waxing_gibbous": (62, 1)}


def phase(disque, d, angle, cote):
    """Phase de lune éclairée en sphère (méthode du pack Prisma)."""
    n = N_ASTRE
    ys, xs = (np.mgrid[0:n, 0:n] + 0.5) / n - 0.5
    r = np.hypot(xs, ys)
    R = DISQUE / 2
    u, v = xs / R, ys / R
    z = np.sqrt(np.clip(1 - u * u - v * v, 0, 1))
    th = np.radians(angle)
    jour = np.clip((u * cote * np.sin(th) + z * np.cos(th)) / 0.10 + 0.5, 0, 1)
    toile = np.zeros((n, n, 3))
    o = (n - d) // 2
    toile[o:o + d, o:o + d] = disque
    dedans = np.clip((R - r) * n / 1.5, 0, 1)[..., None]
    part = float((jour * (r < R)).sum() / max((r < R).sum(), 1))
    lueur = np.array((150, 200, 255), float) * (np.exp(-np.clip(r - R, 0, None) / 0.05) * (0.05 + 0.12 * part))[..., None]
    img = toile * (0.11 + 1.24 * jour)[..., None] * dedans + lueur * (1 - dedans)
    return Image.fromarray(np.clip(img, 0, 255).astype(np.uint8), "RGB")


def boite_claire(c, seuil=40):
    a = np.asarray(c.convert("RGB")).max(2) > seuil
    ys, xs = np.where(a)
    return c.crop((xs.min(), ys.min(), xs.max() + 1, ys.max() + 1))


def ciel(fond):
    p = os.path.join(PL, "roblox-galaxie-gemini.png")
    if os.path.exists(p):
        cells = list(J.cases(Image.open(p).convert("RGB"), 3, 2))
        s = boite_claire(cells[4])
        s.thumbnail((int(N_ASTRE * 0.45),) * 2, Image.LANCZOS)
        sun = Image.new("RGB", (N_ASTRE, N_ASTRE))
        sun.paste(s, ((N_ASTRE - s.size[0]) // 2, (N_ASTRE - s.size[1]) // 2))
        mettre("environment/celestial/sun", sun)
        m = boite_claire(cells[5])
        w, h = m.size
        k = int(min(w, h) * 0.09)                           # retire le contour blanc de l'autocollant
        d = int(round(N_ASTRE * DISQUE))
        disque = np.asarray(m.crop((k, k, w - k, h - k)).resize((d, d), Image.LANCZOS)).astype(np.float64)
        for nom, (angle, cote) in PHASES.items():
            mettre("environment/celestial/moon/" + nom, phase(disque, d, angle, cote))
    t = J.raccordable(np.asarray(fond.resize((256, 256), Image.LANCZOS)).astype(np.float32)) * 1.8
    mettre("environment/end_sky", vers_img(np.dstack([t, np.full((256, 256), 255.0)])))


# ------------------------------------------------------------------ panorama du menu principal
def bruit3(p, graine):
    rng = np.random.default_rng(graine)
    perm = rng.permutation(256)
    val = rng.random(256).astype(np.float32)
    i = np.floor(p).astype(np.int64)
    fr = (p - i).astype(np.float32)
    u = fr * fr * (3 - 2 * fr)

    def h(dx, dy, dz):
        return val[perm[(perm[(perm[(i[..., 0] + dx) & 255] + i[..., 1] + dy) & 255] + i[..., 2] + dz) & 255]]
    ux, uy, uz = u[..., 0], u[..., 1], u[..., 2]
    a = h(0, 0, 0) * (1 - ux) + h(1, 0, 0) * ux
    b = h(0, 1, 0) * (1 - ux) + h(1, 1, 0) * ux
    c = h(0, 0, 1) * (1 - ux) + h(1, 0, 1) * ux
    e = h(0, 1, 1) * (1 - ux) + h(1, 1, 1) * ux
    return (a * (1 - uy) + b * uy) * (1 - uz) + (c * (1 - uy) + e * uy) * uz


def fbm3(p, graine, octaves=6):
    s, a, tot = 0.0, 0.5, 0.0
    for o in range(octaves):
        s = s + a * bruit3(p * (2 ** o), graine + o)
        tot += a
        a *= 0.5
    return s / tot


def direction(k, u, v):
    """Même découpage du cube que le menu du jeu (panorama_0 à 5)."""
    un = np.ones_like(u)
    x, y = -1 + 2 * u, -1 + 2 * v
    return [np.stack(t, -1) for t in ((x, y, un), (un, y, 1 - 2 * u), (1 - 2 * u, y, -un), (-un, y, x),
                                      (x, -un, -1 + 2 * v), (x, un, 1 - 2 * v))][k]


def projeter(k, d):
    x, y, z = d.T
    ax = np.abs(d).argmax(1)
    with np.errstate(divide="ignore", invalid="ignore"):
        cas = [((ax == 2) & (z > 0), (x / z + 1) / 2, (y / z + 1) / 2),
               ((ax == 0) & (x > 0), (1 - z / x) / 2, (y / x + 1) / 2),
               ((ax == 2) & (z < 0), (1 + x / z) / 2, (1 - y / z) / 2),
               ((ax == 0) & (x < 0), (1 - z / x) / 2, (1 - y / x) / 2),
               ((ax == 1) & (y < 0), (1 - x / y) / 2, (1 - z / y) / 2),
               ((ax == 1) & (y > 0), (x / y + 1) / 2, (1 - z / y) / 2)]
    m, u, v = cas[k]
    return m, u[m], v[m]


def sans_contour(im, bande=12):
    a = arr(im)
    interieur = np.asarray(Image.fromarray(a[..., 3].astype(np.uint8)).filter(ImageFilter.MinFilter(2 * bande + 1)))
    bord = (interieur < 128) & (a[..., 3] > 0)
    blanc = np.clip((a[..., :3].min(2) - 165) / 60, 0, 1)
    a[..., 3] = np.where(bord, a[..., 3] * (1 - blanc), a[..., 3])
    return vers_img(a)


def panorama(n=1024):
    rng = np.random.default_rng(42)
    axe = np.array([0.3, 0.85, 0.42])
    axe /= np.linalg.norm(axe)
    d = rng.standard_normal((60000, 3))
    d /= np.linalg.norm(d, axis=1)[:, None]
    d = d[rng.random(len(d)) < 0.15 + 0.85 * np.exp(-(d @ axe) ** 2 / 0.05)]     # voie lactée
    b = 0.2 + 1.6 * rng.random(len(d)) ** 8
    autocollants = {}
    p = os.path.join(PL, "galaxie_planche.png")
    if os.path.exists(p):
        st = F.grille_nette(Image.open(p).convert("RGB"))
        autocollants = {0: (st[0], 300, (170, 260)), 2: (st[12], 230, (560, 330)), 3: (st[14], 260, (420, 420))}
    m = n // 2
    for k in range(6):
        v, u = (np.mgrid[0:m, 0:m] + 0.5) / m
        q = direction(k, u, v)
        q /= np.linalg.norm(q, axis=-1)[..., None]
        n1, n2 = fbm3(q * 2.2 + 10, 11), fbm3(q * 3.1 + 40, 23)
        voie = np.exp(-(q @ axe) ** 2 / 0.10)
        dens = np.clip((n1 - 0.42) * 2.6 + voie * 0.35, 0, 1) ** 1.6
        mix = np.clip((n2 - 0.35) * 2.5, 0, 1)[..., None]
        col = np.array([110, 40, 170], np.float32) * (1 - mix) + np.array([40, 150, 230], np.float32) * mix
        chaud = np.clip((n1 - 0.62) * 4, 0, 1)[..., None] * 0.6
        col = col * (1 - chaud) + np.array([230, 80, 170], np.float32) * chaud
        neb = np.array([4, 6, 18], np.float32) + col * dens[..., None] * 0.85
        rgb = np.asarray(Image.fromarray(np.clip(neb, 0, 255).astype(np.uint8)).resize((n, n), Image.BICUBIC)).astype(np.float32)
        sel, uu, vv = projeter(k, d)
        couche = np.zeros((n, n), np.float32)
        np.add.at(couche, (np.clip((vv * n).astype(int), 0, n - 1), np.clip((uu * n).astype(int), 0, n - 1)), b[sel])
        lueur = couche + 3 * T._wrap_blur(couche, 1) + 12 * T._wrap_blur(couche, 4)
        rgb += np.clip(lueur, 0, 2)[..., None] * np.array([235, 240, 255], np.float32)
        face = Image.fromarray(np.clip(rgb, 0, 255).astype(np.uint8)).convert("RGBA")
        if k in autocollants:
            ic, cote, (x, y) = autocollants[k]
            face.alpha_composite(sans_contour(carre(ic, cote, 0)), (x, y))
        mettre("gui/title/background/panorama_%d" % k, face.convert("RGB"))


# ------------------------------------------------------------------ cartes PBR
def cartes_pbr():
    for t, (im, mat, e) in sorted(PBR.items()):
        rgb = im.convert("RGB")
        n_im, h = T.build_normal_png(rgb, strength=2.0)
        s = np.asarray(T.build_specular_png(rgb, mat, height=h, emissive_mask=e)).copy()
        if t.endswith("_ore"):                     # les cristaux brillent comme des pierres précieuses
            g = np.asarray(T.build_specular_png(rgb, "gem", height=h))
            m = cristaux(im) > 0.5
            s[m, :3] = g[m, :3]
        f[TX + t + "_n.png"] = J.png(n_im)
        f[TX + t + "_s.png"] = J.png(Image.fromarray(s, "RGBA"))
    print("cartes PBR : %d blocs (relief _n + reflets/lueurs _s)" % len(PBR))


def main():
    fond = Image.open(os.path.join(PL, "galaxie_fond.png")).convert("RGB")
    tout = blocs()
    eau_lave()
    objets()
    hud()
    menus(fond)
    ciel(fond)
    panorama()
    cartes_pbr()
    ic = fond.resize((128, 128), Image.LANCZOS).convert("RGBA")
    p = os.path.join(PL, "galaxie_planche.png")
    if os.path.exists(p):
        ic.alpha_composite(carre(F.grille_nette(Image.open(p).convert("RGB"))[0], 112, 0), (8, 8))
    elif "diamond_ore" in tout:
        ic = tout["diamond_ore"].resize((128, 128))
    f["pack.png"] = J.png(ic)
    f["pack.mcmeta"] = json.dumps({"pack": {
        "description": "Galaxie : blocs, objets, HUD, menus et ciel de l'espace, avec PBR (reflets et lueurs) "
                       "pour les shaders - textures faites avec Gemini",
        "pack_format": 88, "supported_formats": {"min_inclusive": 46, "max_inclusive": 999},
        "min_format": 46, "max_format": 999}}, ensure_ascii=False, indent=2).encode("utf-8")
    if absents:
        print("ignorées (absentes de ce Minecraft) : %d, ex. %s" % (len(absents), ", ".join(absents[:6])))
    J.zipper(os.path.join(J.PACKS, "Minecraft", "Galaxie.zip"), f)


if __name__ == "__main__":
    main()
