# Fabrique les packs de "Fenêtres texturées" à partir des images dessinées par l'IA (Gemini) dans outils\planches.
# Usage : python outils\faire_packs.py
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


if __name__ == "__main__":
    main()
