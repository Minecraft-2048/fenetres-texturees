# Enregistre l'image du presse-papiers dans un fichier PNG.
# Usage : python outils\presse_papiers.py <fichier.png>
import sys
from PIL import ImageGrab

img = ImageGrab.grabclipboard()
if img is None or isinstance(img, list):
    print("RIEN : pas d'image dans le presse-papiers")
    sys.exit(1)
img.convert("RGB").save(sys.argv[1])
print("OK", img.size, sys.argv[1])
