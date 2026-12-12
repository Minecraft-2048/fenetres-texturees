# Fabrique les packs des JEUX de « Fenêtres texturées » (Among Us, Minecraft, Roblox) à partir des planches dessinées par Gemini / ChatGPT.
#   python -I outils/faire_packs_jeux.py <dossier des planches> <dossier de l'application> [pack ...]
# Planches attendues : roblox-neon-gemini.png, roblox-noel-gemini.png (3 x 2 sur fond noir),
# amongus-noel-gemini.png (3 x 3 sur fond magenta), amongus-galaxie-chatgpt.png (3 x 3 sur fond vert, dans outils/planches),
# minecraft-neon-gemini-1.png et -2.png (4 x 4 blocs). Noms des packs : voir PACKS_A_FAIRE en bas.
# Les originaux de Roblox sont seulement LUS (taille et pointe des curseurs) ; rien n'est écrit chez Roblox.
import io
import json
import os
import shutil
import subprocess
import tempfile
import sys
import zipfile

import numpy as np
from PIL import Image, ImageFilter

PLANCHES, APP = sys.argv[1], sys.argv[2]
PACKS = os.path.join(APP, "packs")   # packs\Among Us, packs\Minecraft, packs\Roblox
# outil de découpe du mod Among Us « Packs de textures » (dépôt among-us-texture-packs-mod) ; autre emplacement : variable OUTIL_AMONG_US
OUTIL_AMONG_US = os.environ.get("OUTIL_AMONG_US") or os.path.join(os.path.expanduser("~"), "Downloads", "Mod Among Us 3d", "packs", "outils", "decouper_planche.py")


def roblox():
    base = os.path.join(os.environ["LOCALAPPDATA"], "Roblox", "Versions")
    vs = [os.path.join(base, v) for v in os.listdir(base) if os.path.exists(os.path.join(base, v, "RobloxPlayerBeta.exe"))] if os.path.isdir(base) else []
    # Roblox du Microsoft Store / Xbox : mêmes dossiers content\textures
    vs += [c for c in (os.path.join(l + ":\\", "XboxGames", "Roblox", "Content") for l in "CDEFGH") if os.path.exists(os.path.join(c, "RobloxPlayerBeta.exe"))]
    return max(vs, key=lambda v: os.path.getmtime(os.path.join(v, "RobloxPlayerBeta.exe")))


# ------------------------------------------------------------------ découpe des planches

def cases(img, cols, lignes):
    w, h = img.size
    for j in range(lignes):
        for i in range(cols):
            yield img.crop((round(i * w / cols), round(j * h / lignes), round((i + 1) * w / cols), round((j + 1) * h / lignes)))


def boite(rgb, seuil):
    """Rectangle des pixels plus clairs que le seuil (l'objet et sa lueur) sur fond noir."""
    a = np.asarray(rgb.convert("RGB")).astype(np.int32).max(axis=2)
    ys, xs = np.nonzero(a > seuil)
    return (xs.min(), ys.min(), xs.max() + 1, ys.max() + 1)


def lueur_en_alpha(rgb):
    """Néon sur fond noir -> RGBA : la luminosité devient l'opacité (la lueur reste douce sur n'importe quel fond)."""
    a = np.asarray(rgb.convert("RGB")).astype(np.float32)
    al = a.max(axis=2)
    al = np.clip((al - 12) * (255.0 / 225.0), 0, 255)          # le noir du fond devient transparent
    coul = np.where(al[..., None] > 0, a * (255.0 / np.maximum(al[..., None], 1)), 0)
    out = np.dstack([np.clip(coul, 0, 255), al]).astype(np.uint8)
    return Image.fromarray(out, "RGBA")


def remplir(sombre, graines):
    """Pixels sombres reliés aux graines (remplissage par diffusion)."""
    h, w = sombre.shape
    zone = np.zeros_like(sombre)
    pile = list(graines)
    while pile:
        y, x = pile.pop()
        if zone[y, x] or not sombre[y, x]:
            continue
        zone[y, x] = True
        if y > 0: pile.append((y - 1, x))
        if y < h - 1: pile.append((y + 1, x))
        if x > 0: pile.append((y, x - 1))
        if x < w - 1: pile.append((y, x + 1))
    return zone


def detourer(rgb, seuil=34):
    """Dessin opaque (contour blanc) sur fond noir -> RGBA : le noir relié au bord devient transparent, et aussi les
    « trous » noirs enfermés dans le dessin (le milieu de la couronne), pas les fins traits sombres du dessin."""
    a = np.asarray(rgb.convert("RGB")).astype(np.int32)
    sombre = a.max(axis=2) < seuil
    h, w = sombre.shape
    fond = remplir(sombre, [(0, x) for x in range(w)] + [(h - 1, x) for x in range(w)] + [(y, 0) for y in range(h)] + [(y, w - 1) for y in range(h)])
    vus = fond.copy()
    for y, x in zip(*np.nonzero(sombre & ~fond)):
        if vus[y, x]:
            continue
        zone = remplir(sombre & ~vus, [(y, x)])
        vus |= zone
        ys, xs = np.nonzero(zone)
        aire = len(ys)
        cadre = (ys.max() - ys.min() + 1) * (xs.max() - xs.min() + 1)
        if aire >= max(30, 0.004 * h * w) and aire >= 0.35 * cadre:
            fond |= zone
    alpha = Image.fromarray(np.where(fond, 0, 255).astype(np.uint8)).filter(ImageFilter.GaussianBlur(1.2))
    im = Image.fromarray(a.astype(np.uint8), "RGB").convert("RGBA")
    im.putalpha(alpha)
    return im


def rogner(im):
    bb = im.getchannel("A").getbbox()
    return im.crop(bb) if bb else im


def pointe(im, sorte):
    """Point chaud d'un curseur : pointe de la flèche (en haut à gauche), bout du doigt (en haut), centre (I, viseur)."""
    a = np.asarray(im.getchannel("A")) > 100
    ys, xs = np.nonzero(a)
    if sorte == "fleche":
        y = ys.min()
        return (int(xs[ys <= y + 1].min()), int(y))
    if sorte == "main":
        y = ys.min()
        sel = xs[ys <= y + 2]
        return (int(round(sel.mean())), int(y))
    return (int(round((xs.min() + xs.max()) / 2)), int(round((ys.min() + ys.max()) / 2)))


def curseur(glyphe, original, sorte, echelle=1.0):
    """Pose le glyphe sur une image de la taille de l'original, sa pointe au même endroit que celle de l'original,
    à la même hauteur que le dessin d'origine."""
    o = original.convert("RGBA")
    W, H = o.size
    bb = o.getchannel("A").getbbox()
    hauteur = (bb[3] - bb[1]) * echelle
    g0 = rogner(glyphe)
    po = pointe(o, sorte)
    while True:
        # un peu plus petit tant que le dessin dépasse de l'image (la pointe reste à sa place)
        f = hauteur / g0.size[1]
        g = g0.resize((max(1, round(g0.size[0] * f)), max(1, round(g0.size[1] * f))), Image.LANCZOS)
        pg = pointe(g, sorte)
        x, y = po[0] - pg[0], po[1] - pg[1]
        if (x >= 1 and y >= 0 and x + g.size[0] <= W - 1 and y + g.size[1] <= H - 1) or hauteur < 8:
            break
        hauteur *= 0.95
    out = Image.new("RGBA", o.size, (0, 0, 0, 0))
    cx, cy = max(0, -x), max(0, -y)
    out.alpha_composite(g.crop((cx, cy, g.size[0], g.size[1])), (x + cx, y + cy))
    return out


def astre(cellule, taille=128, marge=10):
    """Soleil ou lune : l'objet et sa lueur centrés sur fond noir (Roblox les dessine en lumière ajoutée)."""
    x0, y0, x1, y1 = boite(cellule, 18)
    c = cellule.convert("RGB").crop((x0, y0, x1, y1))
    cote = taille - 2 * marge
    f = cote / max(c.size)
    c = c.resize((max(1, round(c.size[0] * f)), max(1, round(c.size[1] * f))), Image.LANCZOS)
    out = Image.new("RGB", (taille, taille), (0, 0, 0))
    out.paste(c, ((taille - c.size[0]) // 2, (taille - c.size[1]) // 2))
    return out


def icone(im, taille=128, fond=(0, 0, 0)):
    im = rogner(im.convert("RGBA")) if im.mode == "RGBA" else im
    f = (taille * 0.86) / max(im.size)
    im = im.resize((max(1, round(im.size[0] * f)), max(1, round(im.size[1] * f))), Image.LANCZOS)
    out = Image.new("RGBA", (taille, taille), fond + (255,))
    out.alpha_composite(im.convert("RGBA"), ((taille - im.size[0]) // 2, (taille - im.size[1]) // 2))
    return out


def png(im):
    b = io.BytesIO(); im.save(b, "PNG", optimize=True); return b.getvalue()


def jpg(im):
    b = io.BytesIO(); im.convert("RGB").save(b, "JPEG", quality=95); return b.getvalue()


def zipper(chemin, fichiers):
    os.makedirs(os.path.dirname(chemin), exist_ok=True)
    with zipfile.ZipFile(chemin, "w", zipfile.ZIP_DEFLATED) as z:
        for nom, donnees in fichiers.items():
            z.writestr(nom, donnees)
    print("  ->", chemin, "(%d fichiers, %d Ko)" % (len(fichiers), os.path.getsize(chemin) // 1024))


# ------------------------------------------------------------------ Roblox

def pack_roblox(planche, nom, description, neon):
    rb = roblox()
    print("Roblox (%s) : originaux lus dans %s" % (nom, os.path.basename(rb)))
    img = Image.open(os.path.join(PLANCHES, planche)).convert("RGB")
    cel = list(cases(img, 3, 2))
    glyphes = []
    for c in cel[:4]:
        x0, y0, x1, y1 = boite(c, 40)
        m = 14
        sous = c.crop((max(0, x0 - m), max(0, y0 - m), min(c.size[0], x1 + m), min(c.size[1], y1 + m)))
        glyphes.append(lueur_en_alpha(sous) if neon else detourer(sous))
    main, fleche, ibeam, viseur = glyphes
    T = "content/textures/"
    orig = lambda rel: Image.open(os.path.join(rb, rel.replace("/", os.sep)))
    f = {}
    f[T + "Cursors/KeyboardMouse/ArrowCursor.png"] = png(curseur(main, orig(T + "Cursors/KeyboardMouse/ArrowCursor.png"), "main", 1.15))
    f[T + "Cursors/KeyboardMouse/ArrowFarCursor.png"] = png(curseur(fleche, orig(T + "Cursors/KeyboardMouse/ArrowFarCursor.png"), "fleche", 1.15))
    f[T + "Cursors/KeyboardMouse/IBeamCursor.png"] = png(curseur(ibeam, orig(T + "Cursors/KeyboardMouse/IBeamCursor.png"), "centre", 1.1))
    f[T + "ArrowCursor.png"] = png(curseur(main, orig(T + "ArrowCursor.png"), "main", 1.15))
    f[T + "ArrowFarCursor.png"] = png(curseur(fleche, orig(T + "ArrowFarCursor.png"), "fleche", 1.15))
    v = rogner(viseur).resize((32, 32), Image.LANCZOS)
    f[T + "MouseLockedCursor.png"] = png(v)
    f["content/sky/sun.jpg"] = jpg(astre(cel[4]))
    f["content/sky/moon.jpg"] = jpg(astre(cel[5]))
    f["pack.png"] = png(icone(astre(cel[4] if neon else cel[5], 256, 6).convert("RGBA"), 128))
    f["pack.txt"] = description.encode("utf-8")
    zipper(os.path.join(PACKS, "Roblox", nom + ".zip"), f)
    return f


# ------------------------------------------------------------------ Among Us (outil de découpe du mod de packs)

def sans_traits(img):
    """Efface les fins traits de séparation des cases (lignes presque complètes d'une autre couleur que le fond)."""
    a = np.asarray(img.convert("RGB")).copy()
    fond = np.median(a.reshape(-1, 3), axis=0).astype(np.uint8)
    autre = np.abs(a.astype(np.int16) - fond.astype(np.int16)).sum(axis=2) > 90
    for axe in (0, 1):
        for i in np.where(autre.mean(axis=1 - axe) > 0.85)[0]:
            sl = slice(max(0, i - 2), i + 3)
            if axe == 0:
                a[sl] = fond
            else:
                a[:, sl] = fond
    return Image.fromarray(a)



def pack_among_us(planche, nom, description):
    print("Among Us (%s)" % nom)
    tmp = tempfile.mkdtemp(prefix="pdt-among-us-")
    cases_sprites = ["1=use:107x107", "2=report:113x110", "3=kill:110x110", "4=sabotage:106x112",
                     "5=vent:110x72", "5=roles_vent_ability:110x73", "6=security:110x74",
                     "7=vitalsButton:113x79", "7=roles_vitals_ability:115x80",
                     "8=mapAdmin:110x110", "8=mapAdminAirship:110x105", "8=mapAdminMIRA:110x127", "8=mapAdminPolus:110x114",
                     "9=pack:64x64"]
    propre = tmp + "-planche.png"   # planche sans les traits entre les cases
    sans_traits(Image.open(os.path.join(PLANCHES, planche))).save(propre)
    subprocess.run([sys.executable, "-I", OUTIL_AMONG_US, propre, tmp, "3x3", "--lisse"] + cases_sprites, check=True)
    os.remove(propre)
    f = {n: open(os.path.join(tmp, n), "rb").read() for n in os.listdir(tmp)}
    shutil.rmtree(tmp, ignore_errors=True)
    f["pack.txt"] = description.encode("utf-8")
    zipper(os.path.join(PACKS, "Among Us", nom + ".zip"), f)
    return f


# ------------------------------------------------------------------ Minecraft

PLANCHE1 = [["stone", "cobblestone", "dirt", "grass_block_top"],
            ["oak_planks", "oak_log", "sand", "gravel"],
            ["glass", "bricks", "coal_ore", "iron_ore"],
            ["gold_ore", "diamond_ore", "redstone_ore", "obsidian"]]
PLANCHE2 = [["grass_block_side", "oak_log_top", "oak_leaves", "stone_bricks"],
            ["deepslate", "cobbled_deepslate", "netherrack", "glowstone"],
            ["sandstone", "snow", "ice", "white_wool"],
            ["bookshelf", "crafting_table_top", "tnt_side", "lapis_ore"]]
# mêmes images pour des blocs proches (dessus/dessous, version profonde des minerais)
AUSSI = {"deepslate": ["deepslate_top"], "sandstone": ["sandstone_top", "sandstone_bottom"],
         "coal_ore": ["deepslate_coal_ore"], "iron_ore": ["deepslate_iron_ore"], "gold_ore": ["deepslate_gold_ore"],
         "diamond_ore": ["deepslate_diamond_ore"], "redstone_ore": ["deepslate_redstone_ore"], "lapis_ore": ["deepslate_lapis_ore"],
         "snow": ["powder_snow"], "oak_log_top": ["stripped_oak_log_top"]}
TEINTES = {"grass_block_top", "oak_leaves"}   # teintés par le jeu selon le biome : on donne une image en gris
COTE = 64


def raccordable(a):
    """Adoucit les bords pour que la texture se répète sans couture visible."""
    a = a.astype(np.float32)
    n = 5
    for k in range(n):
        t = 0.5 * (1 - k / n)
        g, d = a[:, k].copy(), a[:, -1 - k].copy()
        a[:, k] = g * (1 - t) + d * t
        a[:, -1 - k] = d * (1 - t) + g * t
        h, b = a[k].copy(), a[-1 - k].copy()
        a[k] = h * (1 - t) + b * t
        a[-1 - k] = b * (1 - t) + h * t
    return a


def bloc(cellule, nom):
    w, h = cellule.size
    m = int(w * 0.03)
    c = cellule.crop((m, m, w - m, h - m)).resize((COTE, COTE), Image.LANCZOS)
    a = raccordable(np.asarray(c.convert("RGB")))
    if nom in TEINTES:
        lum = a @ np.array([0.30, 0.59, 0.11], dtype=np.float32)
        lum = np.clip((lum - lum.min()) / max(1, lum.max() - lum.min()) * 230 + 25, 0, 255)
        a = np.dstack([lum, lum, lum])
    rgba = np.dstack([np.clip(a, 0, 255), np.full(a.shape[:2], 255, np.float32)]).astype(np.uint8)
    if nom == "glass":
        lum = a.max(axis=2)
        rgba[..., 3] = np.where(lum > 70, 255, 0)  # verre « découpé » : les lignes restent, le reste est vide
        rgba[0, :, 3] = rgba[-1, :, 3] = rgba[:, 0, 3] = rgba[:, -1, 3] = 255
    if nom == "grass_block_side":
        pass
    return Image.fromarray(rgba, "RGBA")


def pack_minecraft(nom_pack="Néon", planches=("minecraft-neon-gemini-1.png", "minecraft-neon-gemini-2.png"),
                   description="Néon : blocs sombres aux lignes lumineuses (textures faites avec Gemini)"):
    print("Minecraft (%s)" % nom_pack)
    f = {}
    blocs = {}
    for planche, noms in zip(planches, (PLANCHE1, PLANCHE2)):
        img = Image.open(os.path.join(PLANCHES, planche)).convert("RGB")
        for k, c in enumerate(cases(img, 4, 4)):
            nom = noms[k // 4][k % 4]
            im = bloc(c, nom)
            blocs[nom] = im
            for n in [nom] + AUSSI.get(nom, []):
                f["assets/minecraft/textures/block/%s.png" % n] = png(im)
    # le liseré d'herbe du jeu (teinté) passerait par-dessus notre côté néon : on le rend invisible
    f["assets/minecraft/textures/block/grass_block_side_overlay.png"] = png(Image.new("RGBA", (COTE, COTE), (0, 0, 0, 0)))
    ic = Image.new("RGBA", (128, 128))
    for k, n in enumerate(["diamond_ore", "grass_block_side", "glowstone", "obsidian"]):
        src = blocs[n] if n != "grass_block_side" else blocs[n]
        ic.paste(src.resize((64, 64), Image.NEAREST), ((k % 2) * 64, (k // 2) * 64))
    f["pack.png"] = png(ic)
    meta = {"pack": {"description": description,
                     "pack_format": 88, "supported_formats": {"min_inclusive": 46, "max_inclusive": 999},
                     "min_format": 46, "max_format": 999}}
    f["pack.mcmeta"] = json.dumps(meta, ensure_ascii=False, indent=2).encode("utf-8")
    zipper(os.path.join(PACKS, "Minecraft", nom_pack + ".zip"), f)
    return f


BOUTONS = "(Utiliser, Signaler, Tuer, Saboter, Aération, caméras, signes vitaux, carte)"
PACKS_A_FAIRE = {
    "roblox-neon": lambda: pack_roblox("roblox-neon-gemini.png", "Néon",
                                       "Néon : curseurs, viseur, soleil synthwave et lune en tubes lumineux (images faites avec Gemini)", True),
    "roblox-noel": lambda: pack_roblox("roblox-noel-gemini.png", "Noël",
                                       "Noël : curseur en sucre d'orge, gant du père Noël, couronne, étoile dorée et lune au bonnet (images faites avec Gemini)", False),
    "amongus-noel": lambda: pack_among_us("amongus-noel-gemini.png", "Noël",
                                          "Noël : boutons d'action en décor de Noël, avec de la neige " + BOUTONS + " — images faites avec Gemini"),
    "amongus-galaxie": lambda: pack_among_us("amongus-galaxie-chatgpt.png", "Galaxie",
                                             "Galaxie : boutons d'action en métal bleu nuit et violet, avec étoiles et planètes " + BOUTONS + " — images faites avec ChatGPT"),
    "minecraft-neon": lambda: pack_minecraft(),
    # 12/12 : Galaxie et Océan (planches Gemini)
    "roblox-galaxie": lambda: pack_roblox("roblox-galaxie-gemini.png", "Galaxie",
                                          "Galaxie : gant d'astronaute, curseur fusée, viseur doré, soleil éclatant et lune bleue (images faites avec Gemini)", False),
    "amongus-ocean": lambda: pack_among_us("amongus-ocean-gemini.png", "Océan",
                                           "Océan : boutons d'action sous-marins, conque, trident, mine marine et carte au trésor " + BOUTONS + " — images faites avec Gemini"),
    # le pack Galaxie complet (variantes, objets, HUD, menus, ciel, PBR) a son propre programme
    "minecraft-galaxie": lambda: subprocess.run([sys.executable, "-I", os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                                                                    "minecraft_galaxie.py")], check=True),
}

if __name__ == "__main__":
    # sans 3e argument : tous les packs ; sinon seulement ceux nommés (ex. amongus-galaxie)
    for n in sys.argv[3:] or list(PACKS_A_FAIRE):
        PACKS_A_FAIRE[n]()
