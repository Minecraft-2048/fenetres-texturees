using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FenetresTexturees
{
    // ---------- Les morceaux d'un pack (voir LISEZMOI.txt pour écrire un pack.json à la main)
    public class CadreDef
    {
        public double Epaisseur = 16, Decalage = 0, Opacite = 1, TailleCoin = 40;
        public bool Repeter = true;
        public BitmapSource Bande, BandeV, Coin;                  // bande répétée sur les 4 côtés (+ un ornement dans chaque coin)
        public BitmapSource HG, H, HD, G, D, BG, B, BD;           // ou bien un cadre en 9 morceaux
        public bool NeufMorceaux => HG != null;
    }

    public class BandeDef
    {
        public BitmapSource Image;
        public double Hauteur = 48, Decalage = 0, Opacite = 1;
        public bool Etirer;
    }

    public class AutocollantDef
    {
        public BitmapSource Image;
        public string Coin = "haut-gauche";
        public double Largeur = 80, X = 30, Y = 20, Rotation = 0, Position = 0.5, Opacite = 1;
        public bool Miroir;
    }

    public class ParticulesDef
    {
        public BitmapSource[] Images = new BitmapSource[0];
        public string Sens = "bas", Zone = "tout";
        public int Nombre = 40;
        public double TailleMin = 12, TailleMax = 28, VitesseMin = 30, VitesseMax = 80, Vent = 0, Oscillation = 20, Opacite = 0.9;
        public bool Tourne = true;
    }

    public class TextureFond
    {
        public int[] Px; public int L, H; public int MoyR, MoyG, MoyB;
        public static TextureFond Depuis(BitmapSource b)
        {
            if (b == null) return null;
            b = Outils.Reduire(b, 512, 512);
            var px = Outils.Pixels(b, out int l, out int h);
            var t = new TextureFond { Px = new int[l * h], L = l, H = h };
            long r = 0, g = 0, bl = 0;
            for (int i = 0; i < l * h; i++)
            {
                int B = px[i * 4], G = px[i * 4 + 1], R = px[i * 4 + 2];
                t.Px[i] = (R << 16) | (G << 8) | B;
                r += R; g += G; bl += B;
            }
            int n = Math.Max(1, l * h);
            t.MoyR = (int)(r / n); t.MoyG = (int)(g / n); t.MoyB = (int)(bl / n);
            return t;
        }
    }

    public class FiltreDef
    {
        public int Pixels = 1, Niveaux = 0, Ips = 30;
        public Color[] Palette;
        public double Tramage = 0, Saturation = 1, Luminosite = 0, Contraste = 1, ForceTeinte = 0;
        public Color Teinte = Colors.White;
        public TextureFond FondSombre, FondClair;
        public double ForceFond = 0.5, CouleurFond = 0.5;
        public InterfaceDef Interface;     // habille chaque élément de l'interface (voir Retexture)
        public bool AFond => FondSombre != null || FondClair != null;
        public bool ACouleurs => Math.Abs(Saturation - 1) > 0.01 || Math.Abs(Luminosite) > 0.5 || Math.Abs(Contraste - 1) > 0.01 || ForceTeinte > 0.001;
    }

    // Habillage de l'interface : surfaces, contours, textes et images de l'application, élément par élément
    public class InterfaceDef
    {
        public Color Nuit = Color.FromRgb(10, 13, 40);                 // couleur de base des surfaces
        public Color Accent1 = Color.FromRgb(0, 225, 255);             // contours des surfaces grises claires (et des images)
        public Color Accent2 = Color.FromRgb(70, 110, 255);            // contours des surfaces grises sombres
        public Color Texte = Color.FromRgb(196, 246, 255);             // textes et icônes gris, blancs ou noirs
        public double Lueur = 1, LueurTexte = 0.35, Traits = 1, Images = 0.92, ForceMotif = 0.6, Teinte = 0.07;
        public bool Bordure = true, Neige = false, Couleurs = true;
        public Color CouleurNeige = Color.FromRgb(246, 250, 255);
        public TextureFond Motif;                                      // posé sur le fond principal (grille, ciel...)

        public static readonly Dictionary<string, Color[]> Accents = new Dictionary<string, Color[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["cyan"] = new[] { Color.FromRgb(0, 225, 255), Color.FromRgb(70, 110, 255) },
            ["rose"] = new[] { Color.FromRgb(255, 70, 190), Color.FromRgb(135, 90, 255) },
            ["vert"] = new[] { Color.FromRgb(120, 255, 90), Color.FromRgb(0, 225, 255) },
            ["orange"] = new[] { Color.FromRgb(255, 150, 40), Color.FromRgb(255, 70, 190) },
            ["or"] = new[] { Color.FromRgb(255, 205, 90), Color.FromRgb(235, 60, 60) },
        };
    }

    public class EffetsDef
    {
        public double Vignette, Lignes;
        public Color CouleurVignette = Colors.Black;
    }

    public class Pack
    {
        public string Id, Nom, Description = "", Auteur = "", Dossier;
        public string[] Conseille = new string[0];
        public BitmapSource Icone;
        public CadreDef Cadre;
        public BandeDef Haut, Bas;
        public List<AutocollantDef> Autocollants = new List<AutocollantDef>();
        public List<ParticulesDef> Particules = new List<ParticulesDef>();
        public FiltreDef Filtre;
        public EffetsDef Effets;

        public string Resume
        {
            get
            {
                var l = new List<string>();
                if (Cadre != null) l.Add("cadre");
                if (Haut != null || Bas != null) l.Add("bandes");
                if (Autocollants.Count > 0) l.Add("autocollants");
                if (Particules.Count > 0) l.Add("animations");
                if (Filtre?.Interface != null) l.Add("interface");
                else if (Filtre != null) l.Add(Filtre.Pixels > 1 ? "pixels" : "couleurs");
                if (Filtre != null && Filtre.AFond) l.Add("fond texturé");
                return string.Join(" · ", l);
            }
        }
    }

    // ---------- Plusieurs packs empilés : celui du haut passe avant
    public class Composition
    {
        public CadreDef Cadre;
        public BandeDef Haut, Bas;
        public List<AutocollantDef> Autocollants = new List<AutocollantDef>();
        public List<ParticulesDef> Particules = new List<ParticulesDef>();
        public FiltreDef Filtre;
        public EffetsDef Effets;

        public bool ADeco => Cadre != null || Haut != null || Bas != null || Autocollants.Count > 0 || Particules.Count > 0 || Effets != null;
        public bool AFiltre => Filtre != null;
        public bool Vide => !ADeco && !AFiltre;

        public static Composition Depuis(IEnumerable<Pack> packs)
        {
            var c = new Composition();
            foreach (var p in packs.Where(x => x != null))
            {
                if (c.Cadre == null) c.Cadre = p.Cadre;
                if (c.Haut == null) c.Haut = p.Haut;
                if (c.Bas == null) c.Bas = p.Bas;
                if (c.Filtre == null) c.Filtre = p.Filtre;
                if (c.Effets == null) c.Effets = p.Effets;
                foreach (var a in p.Autocollants)
                    if (!c.Autocollants.Any(x => x.Coin == a.Coin && (a.Coin != "haut" && a.Coin != "bas" || Math.Abs(x.Position - a.Position) < 0.15)))
                        c.Autocollants.Add(a);
                c.Particules.AddRange(p.Particules);
            }
            return c;
        }
    }

    public static class LecteurDePacks
    {
        public static List<Pack> Tous()
        {
            var r = new List<Pack>();
            foreach (var d in Directory.GetDirectories(Outils.DossierPacks).OrderBy(x => x, StringComparer.CurrentCultureIgnoreCase))
            {
                if (!File.Exists(Path.Combine(d, "pack.json"))) continue;
                try { r.Add(Lire(d)); }
                catch (Exception e) { Outils.Journal("Pack illisible " + d + " : " + e.Message); }
            }
            return r;
        }

        public static Pack Lire(string dossier)
        {
            var j = Outils.LireJson(Path.Combine(dossier, "pack.json")) as IDictionary<string, object>;
            if (j == null) throw new InvalidDataException("pack.json n'est pas un objet JSON");
            var p = new Pack
            {
                Id = Path.GetFileName(dossier),
                Dossier = dossier,
                Nom = Outils.Texte(j, "nom", Path.GetFileName(dossier)),
                Description = Outils.Texte(j, "description", ""),
                Auteur = Outils.Texte(j, "auteur", ""),
                Conseille = Outils.Liste(j, "conseille").Select(x => Convert.ToString(x)).ToArray()
            };
            Func<string, BitmapSource> img = nom =>
            {
                if (string.IsNullOrWhiteSpace(nom)) return null;
                if (nom.StartsWith("lueur:", StringComparison.OrdinalIgnoreCase)) return Outils.Lueur(Outils.Couleur(nom.Substring(6), Colors.Gold));
                var f = Path.Combine(dossier, nom);
                return File.Exists(f) ? Outils.ChargerImage(f) : throw new FileNotFoundException("image manquante : " + nom);
            };
            string ic = Outils.Texte(j, "icone", File.Exists(Path.Combine(dossier, "icone.png")) ? "icone.png" : null);
            if (ic != null) p.Icone = Outils.Reduire(img(ic), 128, 128);

            var cj = Outils.Objet(j, "cadre");
            if (cj != null)
            {
                var c = new CadreDef
                {
                    Epaisseur = Outils.Nombre(cj, "epaisseur", 16),
                    Decalage = Outils.Nombre(cj, "decalage", 0),
                    Opacite = Outils.Nombre(cj, "opacite", 1),
                    TailleCoin = Outils.Nombre(cj, "tailleCoin", 40),
                    Repeter = Outils.Oui(cj, "repeter", true)
                };
                var bande = img(Outils.Texte(cj, "bande"));
                if (bande != null)
                {
                    c.Bande = Outils.Reduire(bande, 100000, c.Epaisseur * 2.5);
                    c.BandeV = Tourner(c.Bande);
                }
                c.Coin = Outils.Reduire(img(Outils.Texte(cj, "coin")), c.TailleCoin * 2.5, c.TailleCoin * 2.5);
                var neuf = img(Outils.Texte(cj, "image"));
                if (neuf != null)
                {
                    double coupe = Outils.Nombre(cj, "coupe", Math.Min(neuf.PixelWidth, neuf.PixelHeight) / 4.0);
                    double f = Math.Min(1, c.Epaisseur * 2.5 / coupe);
                    var r = Outils.Reduire(neuf, neuf.PixelWidth * f, neuf.PixelHeight * f);
                    int k = Math.Max(1, (int)Math.Round(coupe * r.PixelWidth / (double)neuf.PixelWidth));
                    int L = r.PixelWidth, H = r.PixelHeight;
                    c.HG = Couper(r, 0, 0, k, k); c.H = Couper(r, k, 0, L - 2 * k, k); c.HD = Couper(r, L - k, 0, k, k);
                    c.G = Couper(r, 0, k, k, H - 2 * k); c.D = Couper(r, L - k, k, k, H - 2 * k);
                    c.BG = Couper(r, 0, H - k, k, k); c.B = Couper(r, k, H - k, L - 2 * k, k); c.BD = Couper(r, L - k, H - k, k, k);
                }
                if (c.Bande != null || c.NeufMorceaux) p.Cadre = c;
            }

            p.Haut = Bande(Outils.Objet(j, "haut"), img);
            p.Bas = Bande(Outils.Objet(j, "bas"), img);

            foreach (var o in Outils.Liste(j, "autocollants").OfType<IDictionary<string, object>>())
            {
                var a = new AutocollantDef
                {
                    Coin = Outils.Texte(o, "coin", "haut-gauche").ToLowerInvariant(),
                    Largeur = Outils.Nombre(o, "largeur", 80),
                    X = Outils.Nombre(o, "x", 30),
                    Y = Outils.Nombre(o, "y", 20),
                    Rotation = Outils.Nombre(o, "rotation", 0),
                    Position = Outils.Nombre(o, "position", 0.5),
                    Opacite = Outils.Nombre(o, "opacite", 1),
                    Miroir = Outils.Oui(o, "miroir", false)
                };
                a.Image = Outils.Reduire(img(Outils.Texte(o, "image")), a.Largeur * 2.5, a.Largeur * 5);
                if (a.Image != null) p.Autocollants.Add(a);
            }

            foreach (var o in Outils.Liste(j, "particules").OfType<IDictionary<string, object>>())
            {
                var d = new ParticulesDef
                {
                    Sens = Outils.Texte(o, "sens", "bas").ToLowerInvariant(),
                    Zone = Outils.Texte(o, "zone", "tout").ToLowerInvariant(),
                    Nombre = (int)Outils.Nombre(o, "nombre", 40),
                    Vent = Outils.Nombre(o, "vent", 0),
                    Oscillation = Outils.Nombre(o, "oscillation", 20),
                    Opacite = Outils.Nombre(o, "opacite", 0.9),
                    Tourne = Outils.Oui(o, "tourne", true)
                };
                Outils.Intervalle(o, "taille", ref d.TailleMin, ref d.TailleMax);
                Outils.Intervalle(o, "vitesse", ref d.VitesseMin, ref d.VitesseMax);
                double t = Math.Max(48, d.TailleMax * 2.5);
                d.Images = Outils.Liste(o, "images").Select(x => Outils.Reduire(img(Convert.ToString(x)), t, t)).Where(x => x != null).ToArray();
                if (d.Images.Length > 0 && d.Nombre > 0) p.Particules.Add(d);
            }

            var fj = Outils.Objet(j, "filtre");
            if (fj != null)
            {
                var f = new FiltreDef
                {
                    Pixels = Math.Max(1, Math.Min(16, (int)Outils.Nombre(fj, "pixels", 1))),
                    Niveaux = (int)Outils.Nombre(fj, "niveaux", 0),
                    Ips = Math.Max(5, Math.Min(60, (int)Outils.Nombre(fj, "ips", 30))),
                    Tramage = Outils.Nombre(fj, "tramage", 0),
                    Saturation = Outils.Nombre(fj, "saturation", 1),
                    Luminosite = Outils.Nombre(fj, "luminosite", 0),
                    Contraste = Outils.Nombre(fj, "contraste", 1),
                    Teinte = Outils.Couleur(Outils.Texte(fj, "teinte"), Colors.White),
                    ForceTeinte = Outils.Nombre(fj, "forceTeinte", 0)
                };
                var pal = Outils.Valeur(fj, "palette");
                if (pal is string nomPal) f.Palette = Palettes.Nommee(nomPal);
                else if (pal != null) f.Palette = Outils.Liste(fj, "palette").Select(x => Outils.Couleur(Convert.ToString(x), Colors.Black)).ToArray();
                if (f.Palette != null && f.Palette.Length == 0) f.Palette = null;
                var fond = Outils.Objet(fj, "fond");
                if (fond != null)
                {
                    f.FondSombre = TextureFond.Depuis(img(Outils.Texte(fond, "sombre")));
                    f.FondClair = TextureFond.Depuis(img(Outils.Texte(fond, "clair")));
                    f.ForceFond = Outils.Nombre(fond, "force", 0.5);
                    f.CouleurFond = Outils.Nombre(fond, "couleur", 0.5);
                }
                p.Filtre = f;
            }

            var ej = Outils.Objet(j, "effets");
            if (ej != null)
                p.Effets = new EffetsDef
                {
                    Vignette = Outils.Nombre(ej, "vignette", 0),
                    Lignes = Outils.Nombre(ej, "lignes", 0),
                    CouleurVignette = Outils.Couleur(Outils.Texte(ej, "couleurVignette"), Colors.Black)
                };

            var ij = Outils.Objet(j, "interface");
            if (ij != null)
            {
                var d = new InterfaceDef();
                if (InterfaceDef.Accents.TryGetValue(Outils.Texte(ij, "accent", "cyan"), out var acc)) { d.Accent1 = acc[0]; d.Accent2 = acc[1]; }
                d.Accent1 = Outils.Couleur(Outils.Texte(ij, "accent1"), d.Accent1);
                d.Accent2 = Outils.Couleur(Outils.Texte(ij, "accent2"), d.Accent2);
                d.Nuit = Outils.Couleur(Outils.Texte(ij, "nuit"), d.Nuit);
                d.Texte = Outils.Couleur(Outils.Texte(ij, "texte"), d.Texte);
                d.CouleurNeige = Outils.Couleur(Outils.Texte(ij, "couleurNeige"), d.CouleurNeige);
                d.Lueur = Outils.Nombre(ij, "lueur", d.Lueur);
                d.LueurTexte = Outils.Nombre(ij, "lueurTexte", d.LueurTexte);
                d.Traits = Outils.Nombre(ij, "traits", d.Traits);
                d.Images = Outils.Nombre(ij, "images", d.Images);
                d.Teinte = Outils.Nombre(ij, "teinte", d.Teinte);
                d.ForceMotif = Outils.Nombre(ij, "forceMotif", d.ForceMotif);
                d.Bordure = Outils.Oui(ij, "bordure", d.Bordure);
                d.Neige = Outils.Oui(ij, "neige", d.Neige);
                d.Couleurs = Outils.Oui(ij, "couleurs", d.Couleurs);
                d.Motif = TextureFond.Depuis(img(Outils.Texte(ij, "motif")));
                var f = p.Filtre ?? new FiltreDef();
                f.Interface = d;
                f.Pixels = 1;
                f.Ips = Math.Max(5, Math.Min(60, (int)Outils.Nombre(ij, "ips", 24)));
                p.Filtre = f;
            }
            return p;
        }

        static BandeDef Bande(IDictionary<string, object> o, Func<string, BitmapSource> img)
        {
            if (o == null) return null;
            var b = new BandeDef
            {
                Hauteur = Outils.Nombre(o, "hauteur", 48),
                Decalage = Outils.Nombre(o, "decalage", 0),
                Opacite = Outils.Nombre(o, "opacite", 1),
                Etirer = Outils.Oui(o, "etirer", false)
            };
            b.Image = Outils.Reduire(img(Outils.Texte(o, "image")), 100000, b.Hauteur * 2.5);
            return b.Image == null ? null : b;
        }

        static BitmapSource Couper(BitmapSource b, int x, int y, int l, int h)
        {
            var c = new CroppedBitmap(b, new Int32Rect(x, y, Math.Max(1, l), Math.Max(1, h)));
            c.Freeze();
            return c;
        }

        static BitmapSource Tourner(BitmapSource b)
        {
            var t = new TransformedBitmap(b, new RotateTransform(90));
            t.Freeze();
            return t;
        }

        // Ajoute un pack déposé (dossier ou .zip) dans le dossier des packs ; renvoie son nom
        public static string Importer(string chemin)
        {
            string dest;
            if (Directory.Exists(chemin))
            {
                string source = TrouverRacine(chemin) ?? throw new InvalidDataException("pas de pack.json dans ce dossier");
                dest = Libre(Path.GetFileName(source.TrimEnd('\\')));
                CopierDossier(source, dest);
            }
            else if (chemin.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                string tmp = Path.Combine(Path.GetTempPath(), "fenetres-texturees-" + Guid.NewGuid().ToString("N"));
                ZipFile.ExtractToDirectory(chemin, tmp);
                try
                {
                    string source = TrouverRacine(tmp) ?? throw new InvalidDataException("pas de pack.json dans ce .zip");
                    dest = Libre(source == tmp ? Path.GetFileNameWithoutExtension(chemin) : Path.GetFileName(source));
                    CopierDossier(source, dest);
                }
                finally { try { Directory.Delete(tmp, true); } catch { } }
            }
            else throw new InvalidDataException("il faut un dossier ou un fichier .zip");
            Lire(dest);
            return Path.GetFileName(dest);
        }

        static string TrouverRacine(string d)
        {
            if (File.Exists(Path.Combine(d, "pack.json"))) return d;
            var f = Directory.GetFiles(d, "pack.json", SearchOption.AllDirectories).OrderBy(x => x.Length).FirstOrDefault();
            return f == null ? null : Path.GetDirectoryName(f);
        }

        static string Libre(string nom)
        {
            string d = Path.Combine(Outils.DossierPacks, nom);
            for (int i = 2; Directory.Exists(d); i++) d = Path.Combine(Outils.DossierPacks, nom + " " + i);
            return d;
        }

        static void CopierDossier(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(src)) CopierDossier(d, Path.Combine(dst, Path.GetFileName(d)));
        }
    }

    public static class Palettes
    {
        public static Color[] Nommee(string nom)
        {
            string[] hex;
            switch ((nom ?? "").Trim().ToLowerInvariant())
            {
                case "pico8":
                    hex = new[] { "#000000", "#1D2B53", "#7E2553", "#008751", "#AB5236", "#5F574F", "#C2C3C7", "#FFF1E8",
                                  "#FF004D", "#FFA300", "#FFEC27", "#00E436", "#29ADFF", "#83769C", "#FF77A8", "#FFCCAA" }; break;
                case "gameboy": hex = new[] { "#0F380F", "#306230", "#8BAC0F", "#9BBC0F" }; break;
                case "noel":
                    hex = new[] { "#0B0B12", "#1C2541", "#3A506B", "#F4F4F8", "#C1121F", "#780000", "#2D6A4F", "#52B788",
                                  "#FFD166", "#B08968", "#8D99AE", "#FFFFFF" }; break;
                default: return null;
            }
            return hex.Select(h => (Color)ColorConverter.ConvertFromString(h)).ToArray();
        }
    }
}
