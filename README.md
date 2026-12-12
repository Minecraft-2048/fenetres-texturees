# Fenêtres texturées

Des **packs de textures façon Minecraft**, mais pour tout le reste :

- **la fenêtre de tes applis** (ChatGPT, WhatsApp, YouTube, Claude… n'importe quelle appli ouverte ou installée) : cadre, autocollants, neige, interface néon, gros pixels ;
- **tes jeux** : Among Us, Minecraft, Roblox, Roblox Studio, et n'importe quel programme dont les images sont des fichiers.

![Fenêtres texturées](docs/capture.png)

## Comment ça marche

1. **Choisis l'appli ou le jeu** en haut.
2. **Glisse un pack** de la colonne de droite vers celle de gauche. Le pack du haut passe avant les autres, comme dans Minecraft.
3. **Clique sur « Appliquer ».**

L'aperçu à droite montre le résultat : la fenêtre habillée pour une appli, les images du pack pour un jeu.
Passe la souris sur un pack pour l'essayer avant de l'activer.

## Deux sortes de packs

**Packs de fenêtres** : des calques posés *par-dessus* la vraie fenêtre, qui suivent ses mouvements et laissent passer les clics.
Rien n'est modifié dans l'appli. Les thèmes se remettent tout seuls quand tu rouvres l'appli (et au démarrage de Windows si tu coches la case).

**Packs de jeux** : exactement la méthode de Minecraft. Les images du pack remplacent celles du jeu ; les originales sont gardées de côté et reviennent quand tu retires le pack.

| Jeu | Comment |
| --- | --- |
| Among Us | avec le mod [Packs de textures pour Among Us](https://github.com/Minecraft-2048/among-us-texture-packs-mod) (BepInEx) : les packs sont copiés dans son dossier et rechargés en direct |
| Minecraft | le pack est copié dans `resourcepacks` de l'instance choisie et activé dans `options.txt` (Minecraft fermé) |
| Roblox, Roblox Studio | remplacement des images de `content\textures` (version classique ou Microsoft Store) |
| Autre programme | « + Ajouter » → « Changer les images d'un jeu ou d'un programme (.exe) » |

## Packs fournis

| Pour | Packs |
| --- | --- |
| Fenêtres | Galaxie, Fond de galaxie, Océan, Fond marin, Néon, Néon rose, Noël, Noël (interface), Fond de Noël, Pixel 8-bit, Pixel (texte lisible) |
| Among Us | Galaxie, Océan, Noël |
| Minecraft | Galaxie (blocs, objets, HUD, boutons, ciel, panorama du menu, eau et lave animées, PBR), Néon |
| Roblox | Galaxie, Néon, Noël |

Le pack Minecraft Galaxie contient aussi des cartes PBR au format LabPBR (relief, reflets, étoiles qui brillent dans le noir). Pour les voir, il faut des shaders : dans Complementary, mettre **RP Support** sur **labPBR** ; il se refait avec `python -I outils/minecraft_galaxie.py`.

Les images des packs ont été dessinées avec Gemini et ChatGPT, puis découpées et mises au bon format par les scripts du dossier `outils`.

## Faire son pack

- **Dépose un dossier ou un .zip** sur la fenêtre : il apparaît à droite.
- **Pack de jeu** : range les images comme dans le dossier du jeu (même nom, même chemin). Elles sont converties toutes seules au format d'origine (PNG, JPEG, DDS…).
- **« Créer un pack modèle »** (Roblox et programmes ajoutés) copie toutes les images d'origine dans un nouveau pack, prêt à retoucher.
- Le bouton **« Dossier des packs »** ouvre le dossier du pack choisi.

## Autres boutons

- **📸 Photo** et **Ctrl+Alt+P** : photo de tes fenêtres habillées (les captures de Windows ne voient pas toujours les calques). Elle est aussi copiée pour Ctrl+V.
- **⏸ Pause** : enlève tous les thèmes de fenêtres pour l'instant, sans rien oublier.
- L'icône près de l'horloge garde les thèmes actifs quand la fenêtre est fermée.

## Installer

Télécharge le .zip de la [dernière version](../../releases/latest), dézippe-le et lance **Fenêtres texturées.exe**.
Il faut Windows 10 ou 11 (.NET Framework 4.8, déjà dans Windows). Le programme n'est pas signé : si Windows affiche un avertissement, clique sur « Informations complémentaires » puis « Exécuter quand même ».

## Construire

`construire.ps1` compile l'appli avec le compilateur C# du SDK .NET (un seul .exe pour .NET Framework 4.8) et les essais du moteur des jeux (`essais\EssaisJeux.exe`).
`"Fenêtres texturées.exe" --capture <image.png> "Among Us" "Galaxie|Noël"` dessine la fenêtre dans une image sans l'afficher.
