# Packs « interface » calculés (sans IA) : icônes et pack.json de Néon, Néon rose, Noël (interface)
import json, os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ICI = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

def icone(chemin, c1, c2, fond=(10, 13, 40), neige=False):
    t = 128
    im = Image.new("RGBA", (t, t), (0, 0, 0, 0))
    d = ImageDraw.Draw(im)
    d.rounded_rectangle((4, 4, t - 5, t - 5), 22, fill=fond + (255,))
    trait = Image.new("RGBA", (t, t), (0, 0, 0, 0))
    e = ImageDraw.Draw(trait)
    e.rounded_rectangle((18, 22, 110, 104), 10, outline=c1 + (255,), width=4)
    e.line((18, 40, 110, 40), fill=c1 + (255,), width=3)
    e.rounded_rectangle((28, 52, 70, 64), 6, outline=c2 + (255,), width=3)
    e.rounded_rectangle((28, 74, 98, 92), 8, outline=c1 + (255,), width=3)
    for x in (88, 98):
        e.ellipse((x - 3, 28, x + 3, 34), fill=c2 + (255,))
    halo = trait.filter(ImageFilter.GaussianBlur(5))
    im = Image.alpha_composite(im, halo)
    im = Image.alpha_composite(im, halo)
    im = Image.alpha_composite(im, trait)
    if neige:
        n = ImageDraw.Draw(im)
        for x0, x1 in ((16, 112),):
            for x in range(x0, x1, 9):
                n.ellipse((x - 6, 14, x + 7, 26), fill=(246, 250, 255, 255))
    im.save(chemin)

def pack(dossier, contenu):
    with open(os.path.join(ICI, "packs", dossier, "pack.json"), "w", encoding="utf-8") as f:
        json.dump(contenu, f, ensure_ascii=False, indent=2)

icone(os.path.join(ICI, "packs", "neon", "icone.png"), (0, 225, 255), (255, 70, 190))
icone(os.path.join(ICI, "packs", "neon-rose", "icone.png"), (255, 70, 190), (135, 90, 255))
icone(os.path.join(ICI, "packs", "noel-interface", "icone.png"), (255, 205, 90), (235, 60, 60), fond=(12, 38, 28), neige=True)
pack("neon-rose", {"nom": "Néon rose", "description": "Comme Néon, mais les contours des surfaces grises brillent en rose et violet",
     "auteur": "Néon calculé (sans IA)", "conseille": ["WhatsApp", "Discord"], "interface": {"accent": "rose", "ips": 24}})
pack("noel-interface", {"nom": "Noël (interface)", "description": "Chaque élément de l'interface habillé pour Noël : surfaces vert sapin, contours dorés qui brillent, textes crème et neige posée sur le haut des barres, boutons et images",
     "auteur": "Calculé (sans IA)", "conseille": ["YouTube"],
     "interface": {"accent": "or", "nuit": "#0C2A1E", "texte": "#FFF4E0", "teinte": 0.05, "neige": True, "lueur": 0.8, "ips": 24}})
print("ok")
