# Fabrique les packs de "Fenêtres texturées" à partir des images dessinées par l'IA (Gemini) dans outils\planches.
# Usage : python outils\faire_packs.py [galaxie] [ocean]
import json, os, sys
import numpy as np
from PIL import Image, ImageDraw

ICI = os.path.dirname(os.path.abspath(__file__))
PLANCHES = os.path.join(ICI, "planches")
PACKS = os.path.join(os.path.dirname(ICI), "packs")


def ouvrir(nom):
    return Image.open(os.path.join(PLANCHES, nom)).convert("RGB")


def detourer(img):
    """Fond magenta -> transparent, en douceur, et sans reflet rose sur les bords."""
    a = np.asarray(img.convert("RGB")).astype(np.float32)
    r, g, b = a[..., 0], a[..., 1], a[..., 2]
    exces = np.minimum(r, b) - g
    alpha = np.clip((200.0 - exces) / 110.0, 0, 1)
    alpha[(r < 120) | (b < 120)] = np.maximum(alpha[(r < 120) | (b < 120)], 1.0)
    # bord à moitié transparent : on retire la part de magenta mélangée à la couleur de l'objet
    k = np.maximum(alpha, 0.05)
    r2 = np.where(alpha < 1, (r - 255 * (1 - alpha)) / k, r)
    g2 = np.where(alpha < 1, g / k, g)
    b2 = np.where(alpha < 1, (b - 255 * (1 - alpha)) / k, b)
    out = np.dstack([np.clip(r2, 0, 255), np.clip(g2, 0, 255), np.clip(b2, 0, 255), alpha * 255]).astype(np.uint8)
    return Image.fromarray(out, "RGBA")


def blanc(img):
    """Flocon tout blanc (la transparence garde la forme)."""
    a = np.asarray(img.convert("RGBA")).astype(np.float32)
    lum = a[..., :3].mean(axis=2) / 255.0
    out = np.dstack([np.full(lum.shape, 255.0)] * 3 + [a[..., 3] * np.clip(lum * 1.3, 0, 1)])
    return Image.fromarray(out.astype(np.uint8), "RGBA")


def rogner(img, marge=2):
    bb = img.getchannel("A").point(lambda v: 255 if v > 24 else 0).getbbox()
    if not bb:
        return img
    l, t, r, b = bb
    return img.crop((max(0, l - marge), max(0, t - marge), min(img.width, r + marge), min(img.height, b + marge)))


def grille(img, n=4):
    c = img.width // n
    return [rogner(detourer(img.crop((x * c, y * c, (x + 1) * c, (y + 1) * c)))) for y in range(n) for x in range(n)]


def bandes(img):
    """Sépare les bandes horizontales posées sur le magenta."""
    d = detourer(img)
    al = np.asarray(d.getchannel("A")) > 128
    lignes = al.sum(axis=1) > img.width * 0.03
    res, debut = [], None
    for y, v in enumerate(list(lignes) + [False]):
        if v and debut is None:
            debut = y
        elif not v and debut is not None:
            if y - debut > 6:
                res.append(rogner(d.crop((0, debut, d.width, y)), 0))
            debut = None
    return res


def raccord_horizontal(img, part=0.14):
    """Rend une bande répétable : les deux bouts se fondent l'un dans l'autre."""
    a = np.asarray(img.convert("RGBA")).astype(np.float32)
    w = a.shape[1]
    o = int(w * part)
    base = a[:, : w - o].copy()
    t = np.linspace(0, 1, o)[None, :, None]
    base[:, :o] = a[:, w - o:] * (1 - t) + a[:, :o] * t
    return Image.fromarray(np.clip(base, 0, 255).astype(np.uint8), "RGBA")


def raccord_total(img):
    """Texture répétable dans les deux sens (mélange avec une copie décalée de moitié)."""
    a = np.asarray(img.convert("RGB")).astype(np.float32)
    h, w = a.shape[:2]
    dec = np.roll(a, (h // 2, w // 2), axis=(0, 1))
    mx = np.clip(np.minimum(np.arange(w), w - 1 - np.arange(w)) / (w * 0.22), 0, 1)
    my = np.clip(np.minimum(np.arange(h), h - 1 - np.arange(h)) / (h * 0.22), 0, 1)
    m = np.minimum(my[:, None], mx[None, :])[..., None]
    return Image.fromarray(np.clip(a * m + dec * (1 - m), 0, 255).astype(np.uint8), "RGB")


def eclaircir(img):
    """Version claire d'une texture sombre (pour les applis en thème clair)."""
    a = np.asarray(img.convert("RGB")).astype(np.float32)
    teinte = np.array([236, 242, 252], np.float32)
    out = teinte - (a - a.mean(axis=(0, 1))) * 0.4      # les étoiles claires deviennent des points foncés
    return Image.fromarray(np.clip(out, 0, 255).astype(np.uint8), "RGB")


def pixeliser(img, taille):
    """Contours nets façon pixel art."""
    petit = img.resize((max(1, img.width // taille), max(1, img.height // taille)), Image.NEAREST)
    return petit.resize((petit.width * taille, petit.height * taille), Image.NEAREST)


def reduire(img, cote):
    f = cote / max(img.width, img.height)
    if f >= 1:
        return img
    return img.resize((max(1, round(img.width * f)), max(1, round(img.height * f))), Image.LANCZOS)


def icone(fond, sprite, nom, dossier, pixel=False):
    t = 128
    ic = Image.new("RGBA", (t, t), (0, 0, 0, 0))
    ImageDraw.Draw(ic).rounded_rectangle((2, 2, t - 3, t - 3), 18, fill=fond)
    s = sprite.copy()
    s.thumbnail((100, 100), Image.NEAREST if pixel else Image.LANCZOS)
    ic.alpha_composite(s, ((t - s.width) // 2, (t - s.height) // 2))
    ic.save(os.path.join(dossier, nom))


def ecrire_pack(id_, contenu, images):
    d = os.path.join(PACKS, id_)
    os.makedirs(d, exist_ok=True)
    for nom, img in images.items():
        img.save(os.path.join(d, nom))
    with open(os.path.join(d, "pack.json"), "w", encoding="utf-8") as f:
        json.dump(contenu, f, ensure_ascii=False, indent=2)
    print("pack", id_, ":", len(images), "images")
    return d


def main():
    # ---------------- Noël
    p = grille(ouvrir("noel_planche.png"))
    bonnet, houx, noeud, boule = p[0:4]
    flocons = p[4:8]
    sucre, etoile, cadeau, cloches = p[8:12]
    sapin, chaussette, pain, bonhomme = p[12:16]
    b = bandes(ouvrir("noel_bandes.png"))
    print("bandes de Noël trouvées :", [x.size for x in b])
    b.sort(key=lambda x: x.height)
    rayure = b[0]
    gros = sorted(b[1:], key=lambda x: x.height)
    guirlande, neige = (gros[0], gros[1]) if len(gros) >= 2 else (gros[0], gros[0])
    # la guirlande est la plus colorée, la neige la plus blanche
    if np.asarray(guirlande.convert("RGB")).mean() > np.asarray(neige.convert("RGB")).mean():
        guirlande, neige = neige, guirlande
    imgs = {
        "guirlande.png": reduire(raccord_horizontal(guirlande), 1400),
        "neige.png": reduire(raccord_horizontal(neige), 1400),
        "sucre_orge.png": reduire(raccord_horizontal(rayure), 1400),
        "bonnet.png": reduire(bonnet, 300), "houx.png": reduire(houx, 240), "boule.png": reduire(boule, 120),
        "cadeau.png": reduire(cadeau, 200), "bonhomme.png": reduire(bonhomme, 240), "sapin.png": reduire(sapin, 240),
        "chaussette.png": reduire(chaussette, 200), "noeud.png": reduire(noeud, 160),
    }
    for i, f in enumerate(flocons):
        imgs[f"flocon{i + 1}.png"] = reduire(blanc(f), 96)
    d = ecrire_pack("noel", {
        "nom": "Noël",
        "description": "Guirlande lumineuse, bonnet du Père Noël, sucre d'orge et neige qui tombe",
        "auteur": "Images dessinées par Gemini",
        "conseille": ["YouTube"],
        "cadre": {"bande": "sucre_orge.png", "epaisseur": 9, "coin": "boule.png", "tailleCoin": 26},
        "haut": {"image": "guirlande.png", "hauteur": 54, "decalage": -12},
        "bas": {"image": "neige.png", "hauteur": 46, "decalage": 8},
        "autocollants": [
            {"image": "bonnet.png", "coin": "haut-gauche", "largeur": 104, "x": 34, "y": 2, "rotation": -24},
            {"image": "houx.png", "coin": "haut-droite", "largeur": 74, "x": 168, "y": 30, "rotation": 12},
            {"image": "bonhomme.png", "coin": "bas-droite", "largeur": 84, "x": 62, "y": 54},
            {"image": "cadeau.png", "coin": "bas-gauche", "largeur": 58, "x": 50, "y": 38, "rotation": -6},
        ],
        "particules": [
            {"images": [f"flocon{i}.png" for i in range(1, 5)], "sens": "bas", "nombre": 42, "taille": [10, 24],
             "vitesse": [22, 60], "vent": 8, "oscillation": 16, "opacite": 0.85},
            {"images": ["lueur:#FFE27A", "lueur:#FF5A5A", "lueur:#7CFF8A", "lueur:#7CC8FF"], "sens": "scintille", "zone": "haut",
             "nombre": 12, "taille": [14, 30], "tourne": False, "opacite": 0.9},
        ],
        "effets": {"vignette": 0.16, "couleurVignette": "#3A0010"},
    }, imgs)
    icone((150, 20, 35, 255), bonnet, "icone.png", d)

    fond = raccord_total(ouvrir("noel_fond.png")).resize((512, 512), Image.LANCZOS)
    d = ecrire_pack("fond-de-noel", {
        "nom": "Fond de Noël",
        "description": "Remplace la couleur de fond de l'appli par une nuit de Noël étoilée (les vidéos deviennent un peu moins fluides)",
        "auteur": "Image dessinée par Gemini",
        "filtre": {"fond": {"sombre": "fond_sombre.png", "clair": "fond_clair.png", "force": 0.75, "couleur": 0.85}, "ips": 24},
    }, {"fond_sombre.png": fond, "fond_clair.png": eclaircir(fond)})
    icone((20, 26, 60, 255), reduire(etoile, 90), "icone.png", d)

    # ---------------- Pixel
    p = grille(ouvrir("pixel_planche.png"))
    noms = ["coeur", "etoile", "piece", "bulle", "enveloppe", "telephone", "chat", "smiley",
            "eclair", "diamant", "nuage", "fleur", "flamme", "note", "trophee", "cle"]
    sprites = {n: reduire(s, 96) for n, s in zip(noms, p)}
    cadre = rogner(detourer(ouvrir("pixel_cadre.png")), 0)
    al = np.asarray(cadre.getchannel("A")) > 128
    milieu = al[al.shape[0] // 2]
    debut = int(np.argmax(milieu))
    vides = np.where(~milieu[debut:])[0]
    ep = debut + int(vides[0]) if len(vides) else cadre.width // 8
    coupe = max(8, int(ep * 1.15))
    print("cadre pixel :", cadre.size, "épaisseur", ep, "coupe", coupe)
    ciel = raccord_total(ouvrir("pixel_fond.png")).resize((512, 512), Image.NEAREST)
    commun = {f"{n}.png": s for n, s in sprites.items()}
    commun["cadre.png"] = cadre
    monte = {"images": ["coeur.png", "etoile.png", "piece.png", "note.png", "diamant.png"], "sens": "haut", "nombre": 16,
             "taille": [16, 26], "vitesse": [18, 40], "oscillation": 10, "tourne": False, "opacite": 0.9}
    chat = {"image": "chat.png", "coin": "haut", "position": 0.78, "largeur": 46, "y": 8}
    d = ecrire_pack("pixel-8-bit", {
        "nom": "Pixel 8-bit",
        "description": "Toute la fenêtre en gros pixels, couleurs de console rétro, cadre en pierre et cœurs qui montent",
        "auteur": "Images dessinées par Gemini",
        "conseille": ["WhatsApp"],
        "cadre": {"image": "cadre.png", "coupe": coupe, "epaisseur": 20, "repeter": True},
        "autocollants": [chat],
        "particules": [monte],
        "filtre": {"pixels": 3, "palette": "pico8", "tramage": 0.35, "ips": 30},
    }, commun)
    icone((29, 43, 83, 255), sprites["coeur"], "icone.png", d, pixel=True)
    commun2 = dict(commun)
    commun2.update({"fond_sombre.png": ciel, "fond_clair.png": eclaircir(ciel)})
    d = ecrire_pack("pixel-lisible", {
        "nom": "Pixel (texte lisible)",
        "description": "Cadre en pixels, ciel étoilé en pixels derrière les messages, mais le texte reste net",
        "auteur": "Images dessinées par Gemini",
        "conseille": ["WhatsApp"],
        "cadre": {"image": "cadre.png", "coupe": coupe, "epaisseur": 18, "repeter": True},
        "autocollants": [chat, {"image": "bulle.png", "coin": "bas-gauche", "largeur": 40, "x": 40, "y": 34}],
        "particules": [dict(monte, nombre=10)],
        "filtre": {"fond": {"sombre": "fond_sombre.png", "clair": "fond_clair.png", "force": 0.8, "couleur": 0.8}, "ips": 24},
    }, commun2)
    icone((29, 43, 83, 255), sprites["chat"], "icone.png", d, pixel=True)


# ---------------- packs du 12/12 : Galaxie et Océan (planches Gemini : 4 x 4 autocollants, 3 bandes, 1 fond)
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


def grille_nette(img, n=4, marge=0.05):
    """Comme grille(), mais en laissant de côté les fins traits de séparation que Gemini dessine entre les cases."""
    img = sans_traits(img)
    c = img.width // n
    m = int(c * marge)
    return [rogner(detourer(img.crop((x * c + m, y * c + m, (x + 1) * c - m, (y + 1) * c - m)))) for y in range(n) for x in range(n)]


def trois_bandes(nom):
    b = sorted(bandes(ouvrir(nom)), key=lambda x: x.height)
    print(nom, ":", [x.size for x in b])
    return b[0], b[1:]


def fond_pack(id_, nom, description, planche, couleur_icone, sprite):
    fond = raccord_total(ouvrir(planche)).resize((512, 512), Image.LANCZOS)
    d = ecrire_pack(id_, {"nom": nom, "description": description, "auteur": "Image dessinée par Gemini",
                          "filtre": {"fond": {"sombre": "fond_sombre.png", "clair": "fond_clair.png", "force": 0.75, "couleur": 0.85}, "ips": 24}},
                    {"fond_sombre.png": fond, "fond_clair.png": eclaircir(fond)})
    icone(couleur_icone, reduire(sprite, 96), "icone.png", d)


def galaxie():
    p = grille_nette(ouvrir("galaxie_planche.png"))
    noms = ["planete", "fusee", "astronaute", "soucoupe", "etoile1", "etoile2", "etoile3", "etoile4",
            "comete", "lune", "satellite", "extraterrestre", "terre", "etoile_filante", "trou_noir", "asteroide"]
    s = dict(zip(noms, p))
    fine, autres = trois_bandes("galaxie_bandes.png")
    guirlande, asteroides = autres[0], autres[-1]
    imgs = {f"{n}.png": reduire(im, 96 if n.startswith("etoile") and n[-1].isdigit() else 240) for n, im in s.items()}
    imgs.update({"cadre_etoiles.png": reduire(raccord_horizontal(fine), 1400), "guirlande.png": reduire(raccord_horizontal(guirlande), 1400),
                 "asteroides.png": reduire(raccord_horizontal(asteroides), 1400)})
    d = ecrire_pack("galaxie", {
        "nom": "Galaxie",
        "description": "Guirlande de planètes, ceinture d'astéroïdes, astronaute, fusée et étoiles qui scintillent",
        "auteur": "Images dessinées par Gemini",
        "conseille": ["ChatGPT", "Claude"],
        "cadre": {"bande": "cadre_etoiles.png", "epaisseur": 9, "coin": "etoile3.png", "tailleCoin": 26},
        "haut": {"image": "guirlande.png", "hauteur": 40, "decalage": -8},
        "bas": {"image": "asteroides.png", "hauteur": 50, "decalage": 10},
        "autocollants": [
            {"image": "astronaute.png", "coin": "haut-gauche", "largeur": 84, "x": 40, "y": 12, "rotation": -12},
            {"image": "planete.png", "coin": "haut-droite", "largeur": 96, "x": 170, "y": 28, "rotation": 8},
            {"image": "fusee.png", "coin": "bas-droite", "largeur": 72, "x": 62, "y": 62, "rotation": 18},
            {"image": "extraterrestre.png", "coin": "bas-gauche", "largeur": 58, "x": 52, "y": 46},
        ],
        "particules": [
            {"images": [f"etoile{i}.png" for i in range(1, 5)], "sens": "scintille", "nombre": 26, "taille": [10, 22], "tourne": False, "opacite": 0.95},
            {"images": ["comete.png", "etoile_filante.png", "lune.png", "terre.png", "soucoupe.png", "satellite.png"], "sens": "flotte",
             "nombre": 6, "taille": [22, 34], "vitesse": [10, 22], "tourne": False, "opacite": 0.9},
        ],
        "effets": {"vignette": 0.18, "couleurVignette": "#0A0630"},
    }, imgs)
    icone((20, 18, 60, 255), s["planete"], "icone.png", d)
    fond_pack("fond-de-galaxie", "Fond de galaxie", "Remplace la couleur de fond de l'appli par un ciel de galaxie étoilé (les vidéos deviennent un peu moins fluides)",
              "galaxie_fond.png", (12, 10, 40, 255), s["etoile3"])


def ocean():
    p = grille_nette(ouvrir("ocean_planche.png"))
    noms = ["poisson_orange", "poisson_bleu", "tortue", "pieuvre", "bulle1", "bulle2", "bulle3", "bulle4",
            "etoile_mer", "coquillage", "hippocampe", "crabe", "meduse", "corail", "algue", "baleine"]
    s = dict(zip(noms, p))
    corde, autres = trois_bandes("ocean_bandes.png")
    bleu = lambda im: np.asarray(im.convert("RGB")).astype(np.float32)[..., 2].mean() - np.asarray(im.convert("RGB")).astype(np.float32)[..., 0].mean()
    vagues, sable = sorted(autres[:2], key=bleu, reverse=True)
    imgs = {f"{n}.png": reduire(im, 96 if n.startswith("bulle") else 240) for n, im in s.items()}
    imgs.update({"corde.png": reduire(raccord_horizontal(corde), 1400), "vagues.png": reduire(raccord_horizontal(vagues), 1400),
                 "sable.png": reduire(raccord_horizontal(sable), 1400)})
    d = ecrire_pack("ocean", {
        "nom": "Océan",
        "description": "Vagues, corde marine, sable plein de coquillages, poissons qui nagent et bulles qui montent",
        "auteur": "Images dessinées par Gemini",
        "conseille": ["WhatsApp"],
        "cadre": {"bande": "corde.png", "epaisseur": 9, "coin": "coquillage.png", "tailleCoin": 30},
        "haut": {"image": "vagues.png", "hauteur": 46, "decalage": -12},
        "bas": {"image": "sable.png", "hauteur": 44, "decalage": 8},
        "autocollants": [
            {"image": "poisson_orange.png", "coin": "haut-gauche", "largeur": 80, "x": 44, "y": 16, "rotation": -8},
            {"image": "pieuvre.png", "coin": "haut-droite", "largeur": 76, "x": 170, "y": 30, "rotation": 10},
            {"image": "tortue.png", "coin": "bas-droite", "largeur": 86, "x": 64, "y": 50},
            {"image": "crabe.png", "coin": "bas-gauche", "largeur": 64, "x": 54, "y": 36},
        ],
        "particules": [
            {"images": [f"bulle{i}.png" for i in range(1, 5)], "sens": "haut", "nombre": 30, "taille": [10, 26], "vitesse": [20, 50],
             "oscillation": 14, "opacite": 0.8},
            {"images": ["poisson_bleu.png", "meduse.png", "hippocampe.png", "baleine.png"], "sens": "flotte", "nombre": 5,
             "taille": [26, 40], "vitesse": [10, 20], "tourne": False, "opacite": 0.9},
        ],
        "effets": {"vignette": 0.18, "couleurVignette": "#00203A"},
    }, imgs)
    icone((10, 60, 110, 255), s["poisson_orange"], "icone.png", d)
    fond_pack("fond-marin", "Fond marin", "Remplace la couleur de fond de l'appli par de l'eau sous-marine (les vidéos deviennent un peu moins fluides)",
              "ocean_fond.png", (8, 30, 60, 255), s["bulle4"])


NOUVEAUX = {"galaxie": galaxie, "ocean": ocean}


if __name__ == "__main__":
    # sans argument : les packs de Noël et Pixel ; sinon seulement ceux nommés (galaxie, ocean)
    for n in sys.argv[1:] or ["noel-pixel"]:
        (main if n == "noel-pixel" else NOUVEAUX[n])()
