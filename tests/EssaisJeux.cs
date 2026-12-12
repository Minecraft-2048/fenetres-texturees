using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Media.Imaging;

namespace PacksDeTextures.Essais
{
    /// <summary>Essais du moteur, sans fenêtre : fausses applications dans un dossier temporaire.</summary>
    public static class Programme
    {
        static int _ok, _rate;
        static string _tmp;

        static void Verifier(bool condition, string nom)
        {
            if (condition) { _ok++; Console.WriteLine("  ok    " + nom); }
            else { _rate++; Console.WriteLine("  RATE  " + nom); }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            _tmp = Path.Combine(args.Length > 0 ? args[0] : Path.GetTempPath(), "pdt-essais-" + DateTime.Now.ToString("HHmmss"));
            Directory.CreateDirectory(_tmp);
            Outils.Base = Path.Combine(_tmp, "base");
            Directory.CreateDirectory(Outils.Base);
            try
            {
                EssaiDds();
                EssaiConversions();
                EssaiFichiers();
                EssaiAmongUs();
                EssaiMinecraft();
                EssaiLecturePacks();
            }
            catch (Exception e) { _rate++; Console.WriteLine("EXCEPTION " + e); }
            Console.WriteLine();
            Console.WriteLine($"{_ok} réussis, {_rate} ratés");
            try { Directory.Delete(_tmp, true); } catch { }
            return _rate == 0 ? 0 : 1;
        }

        // ------------------------------------------------------------------ outils d'essai

        static Bgra Degrade(int l, int h, bool alpha)
        {
            var b = new Bgra(l, h);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < l; x++)
                {
                    int i = (y * l + x) * 4;
                    b.P[i] = (byte)(x * 255 / Math.Max(1, l - 1));
                    b.P[i + 1] = (byte)(y * 255 / Math.Max(1, h - 1));
                    b.P[i + 2] = (byte)((x + y) * 127 / Math.Max(1, l + h - 2));
                    b.P[i + 3] = alpha ? (byte)((x < l / 2) ? 255 : 0) : (byte)255;
                }
            return b;
        }

        static Bgra Uni(int l, int h, byte r, byte g, byte bl)
        {
            var b = new Bgra(l, h);
            for (int i = 0; i < b.P.Length; i += 4) { b.P[i] = bl; b.P[i + 1] = g; b.P[i + 2] = r; b.P[i + 3] = 255; }
            return b;
        }

        /// <summary>En-tête DDS (128 octets) : DXT1/DXT5/ATI1 ou RGBA 32 bits.</summary>
        static byte[] EnteteDds(int l, int h, int mips, string format)
        {
            var e = new byte[128];
            Encoding.ASCII.GetBytes("DDS ").CopyTo(e, 0);
            BitConverter.GetBytes(124).CopyTo(e, 4);
            BitConverter.GetBytes(0x1007 | (mips > 1 ? 0x20000 : 0) | 0x80000).CopyTo(e, 8);
            BitConverter.GetBytes(h).CopyTo(e, 12);
            BitConverter.GetBytes(l).CopyTo(e, 16);
            BitConverter.GetBytes(mips).CopyTo(e, 28);
            BitConverter.GetBytes(32).CopyTo(e, 76);
            if (format == "RGBA")
            {
                BitConverter.GetBytes(0x41).CopyTo(e, 80);
                BitConverter.GetBytes(32).CopyTo(e, 88);
                BitConverter.GetBytes(0x00FF0000u).CopyTo(e, 92);
                BitConverter.GetBytes(0x0000FF00u).CopyTo(e, 96);
                BitConverter.GetBytes(0x000000FFu).CopyTo(e, 100);
                BitConverter.GetBytes(0xFF000000u).CopyTo(e, 104);
            }
            else
            {
                BitConverter.GetBytes(0x4).CopyTo(e, 80);
                Encoding.ASCII.GetBytes(format).CopyTo(e, 84);
            }
            BitConverter.GetBytes(0x1000 | (mips > 1 ? 0x400008 : 0)).CopyTo(e, 108);
            return e;
        }

        static byte[] FabriquerDds(Bgra img, int mips, string format)
        {
            // un « original » : en-tête + données nulles de la bonne taille, puis encodé une fois pour avoir de vrais blocs
            var vide = new List<byte>(EnteteDds(img.L, img.H, mips, format));
            int l = img.L, h = img.H;
            for (int m = 0; m < mips; m++)
            {
                int n = format == "RGBA" ? l * h * 4 : Math.Max(1, (l + 3) / 4) * Math.Max(1, (h + 3) / 4) * (format == "DXT1" || format == "ATI1" ? 8 : 16);
                vide.AddRange(new byte[n]);
                l = Math.Max(1, l / 2); h = Math.Max(1, h / 2);
            }
            return Dds.Encoder(img, vide.ToArray());
        }

        static double Ecart(Bgra a, Bgra b, bool avecAlpha = true)
        {
            double s = 0; int n = 0;
            for (int i = 0; i < a.P.Length; i++)
            {
                if (!avecAlpha && i % 4 == 3) continue;
                s += Math.Abs(a.P[i] - b.P[i]); n++;
            }
            return s / n;
        }

        static void EcrireImage(string chemin, Bgra img, BitmapEncoder enc)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(chemin));
            File.WriteAllBytes(chemin, Images.Encoder(enc, img));
        }

        // ------------------------------------------------------------------ essais

        static void EssaiDds()
        {
            Console.WriteLine("DDS");
            var img = Degrade(64, 32, false);
            foreach (var f in new[] { "DXT1", "DXT5", "RGBA" })
            {
                var d = FabriquerDds(img, 7, f);
                var e = Dds.LireEntete(d);
                Verifier(e.Largeur == 64 && e.Hauteur == 32 && e.Mips == 7, f + " : en-tête relu (64 x 32, 7 mipmaps)");
                var dec = Dds.Decoder(d);
                double ecart = Ecart(img, dec);
                Verifier(ecart < (f == "RGBA" ? 0.5 : 6), f + $" : image relue fidèle (écart moyen {ecart:0.00})");
            }
            var alpha = Degrade(32, 32, true);
            var d5 = FabriquerDds(alpha, 1, "DXT5");
            var a5 = Dds.Decoder(d5);
            Verifier(a5.P[3] == 255 && a5.P[(31) * 4 + 3] == 0, "DXT5 : transparence gardée");
            var d4 = FabriquerDds(Degrade(16, 16, false), 1, "ATI1");
            Verifier(Dds.LireEntete(d4).Format == "BC4" && Dds.Decoder(d4).L == 16, "BC4 (ATI1) : écrit et relu");
            var e1 = Dds.Encoder(Uni(8, 8, 200, 10, 10), FabriquerDds(img, 7, "DXT1"));
            Verifier(e1.Length == FabriquerDds(img, 7, "DXT1").Length, "Une image plus petite prend la taille et les mipmaps de l'original DDS");
        }

        static void EssaiConversions()
        {
            Console.WriteLine("Conversions");
            var src = Images.Png(Uni(100, 100, 255, 0, 0));
            var jpg = Images.Encoder(new JpegBitmapEncoder(), Uni(64, 64, 0, 0, 255));
            var r = Images.Preparer(src, "a.png", jpg, "b.jpg", true, out string rq);
            Verifier(r != null && Images.Detecter(r) == FormatImage.Jpeg, "PNG du pack -> JPEG de l'original");
            var t = Images.Taille(r, "b.jpg");
            Verifier(t.Item1 == 64 && t.Item2 == 64, "à la taille de l'original (64 x 64)");
            var ico = FabriquerIco();
            var ri = Images.Preparer(src, "a.png", ico, "c.ico", true, out rq);
            Verifier(ri != null && Images.Detecter(ri) == FormatImage.Ico && BitConverter.ToUInt16(ri, 4) == 2, "PNG -> ICO avec les 2 tailles de l'original");
            var tga = Tga.Encoder(Uni(16, 8, 1, 2, 3), null);
            var rt = Images.Preparer(src, "a.png", tga, "d.tga", true, out rq);
            var dt = Tga.Decoder(rt);
            Verifier(dt.L == 16 && dt.H == 8 && dt.P[2] > 200, "PNG -> TGA (16 x 8, rouge)");
            var memePng = Images.Png(Uni(10, 10, 1, 1, 1));
            var rm = Images.Preparer(src, "a.png", Images.Png(Uni(100, 100, 5, 5, 5)), "e.png", true, out rq);
            Verifier(rm != null && rm.SequenceEqual(src), "même format, même taille : fichier du pack tel quel");
        }

        static byte[] FabriquerIco()
        {
            var a = Images.Png(Uni(16, 16, 9, 9, 9)); var b = Images.Png(Uni(32, 32, 9, 9, 9));
            using (var m = new MemoryStream())
            using (var w = new BinaryWriter(m))
            {
                w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)2);
                int pos = 6 + 32;
                foreach (var x in new[] { Tuple.Create(16, a), Tuple.Create(32, b) })
                {
                    w.Write((byte)x.Item1); w.Write((byte)x.Item1); w.Write((byte)0); w.Write((byte)0); w.Write((ushort)1); w.Write((ushort)32);
                    w.Write(x.Item2.Length); w.Write(pos); pos += x.Item2.Length;
                }
                w.Write(a); w.Write(b);
                return m.ToArray();
            }
        }

        static void Zipper(string dossier, string zip)
        {
            if (File.Exists(zip)) File.Delete(zip);
            ZipFile.CreateFromDirectory(dossier, zip);
        }

        static Dictionary<string, string> Empreintes(string racine) =>
            Directory.GetFiles(racine, "*", SearchOption.AllDirectories).ToDictionary(f => Outils.Rel(racine, f), Outils.Sha1Fichier);

        static void EssaiFichiers()
        {
            Console.WriteLine("Application quelconque (remplacement de fichiers)");
            string app = Path.Combine(_tmp, "MonAppli");
            EcrireImage(Path.Combine(app, "images", "logo.png"), Uni(32, 32, 10, 200, 10), new PngBitmapEncoder());
            EcrireImage(Path.Combine(app, "images", "fond.jpg"), Uni(64, 48, 90, 90, 90), new JpegBitmapEncoder());
            Directory.CreateDirectory(Path.Combine(app, "sky"));
            File.WriteAllBytes(Path.Combine(app, "sky", "sun.tex"), FabriquerDds(Degrade(64, 64, false), 7, "DXT1"));
            Directory.CreateDirectory(Path.Combine(app, "sounds"));
            File.WriteAllBytes(Path.Combine(app, "sounds", "clic.ogg"), new byte[] { 1, 2, 3, 4 });
            File.WriteAllBytes(Path.Combine(app, "app.exe"), new byte[] { 77, 90 });
            var origine = Empreintes(app);

            var cible = new CibleFichiers("essai", "MonAppli", app, Path.Combine(app, "app.exe"));
            Directory.CreateDirectory(cible.DossierPacks);
            string a = Path.Combine(cible.DossierPacks, "Rouge");
            EcrireImage(Path.Combine(a, "images", "logo.png"), Uni(128, 128, 255, 0, 0), new PngBitmapEncoder());
            EcrireImage(Path.Combine(a, "sky", "sun.png"), Uni(128, 128, 255, 0, 0), new PngBitmapEncoder());
            File.WriteAllText(Path.Combine(a, "pack.txt"), "Pack rouge");
            string bdos = Path.Combine(_tmp, "Bleu-source");
            EcrireImage(Path.Combine(bdos, "images", "logo.png"), Uni(32, 32, 0, 0, 255), new PngBitmapEncoder());
            EcrireImage(Path.Combine(bdos, "images", "fond.png"), Uni(200, 150, 0, 255, 0), new PngBitmapEncoder());
            EcrireImage(Path.Combine(bdos, "images", "nouveau.png"), Uni(8, 8, 0, 0, 0), new PngBitmapEncoder());
            Directory.CreateDirectory(Path.Combine(bdos, "sounds"));
            File.WriteAllBytes(Path.Combine(bdos, "sounds", "clic.ogg"), new byte[] { 9, 9 });
            File.WriteAllBytes(Path.Combine(bdos, "app.exe"), new byte[] { 0 });
            Zipper(bdos, Path.Combine(cible.DossierPacks, "Bleu.zip"));

            var packs = LecteurDePacks.Lister(cible.DossierPacks, "app");
            var rouge = packs.First(p => p.Nom == "Rouge");
            var bleu = packs.First(p => p.Nom == "Bleu");
            Verifier(rouge.Description == "Pack rouge", "description lue dans pack.txt");

            var r1 = cible.Appliquer(new List<Pack> { bleu, rouge }, null);
            var logo = Images.Decoder(File.ReadAllBytes(Path.Combine(app, "images", "logo.png")), "logo.png");
            Verifier(logo.P[0] > 200 && logo.P[2] < 50 && logo.L == 32, "le pack du haut (Bleu) passe avant Rouge pour logo.png");
            var fond = File.ReadAllBytes(Path.Combine(app, "images", "fond.jpg"));
            var tf = Images.Taille(fond, "fond.jpg");
            Verifier(Images.Detecter(fond) == FormatImage.Jpeg && tf.Item1 == 64 && tf.Item2 == 48, "fond.png du pack devient fond.jpg en 64 x 48");
            var sun = File.ReadAllBytes(Path.Combine(app, "sky", "sun.tex"));
            var sunOrig = FabriquerDds(Degrade(64, 64, false), 7, "DXT1");
            Verifier(sun.Length == sunOrig.Length && sun.Take(128).SequenceEqual(sunOrig.Take(128)) && Dds.Decoder(sun).P[2] > 200,
                "sun.png de Rouge devient sun.tex (même en-tête DDS, dessin rouge)");
            Verifier(File.ReadAllBytes(Path.Combine(app, "sounds", "clic.ogg")).SequenceEqual(new byte[] { 9, 9 }), "un son peut être remplacé");
            Verifier(Outils.Sha1Fichier(Path.Combine(app, "app.exe")) == origine["app.exe"], "un .exe n'est jamais remplacé");
            Verifier(!File.Exists(Path.Combine(app, "images", "nouveau.png")), "une image sans original n'est pas ajoutée");
            Verifier(r1.Remplaces == 4 && r1.Ignores == 2, $"rapport : {r1.Resume}");

            var r2 = cible.Appliquer(new List<Pack> { rouge }, null);
            logo = Images.Decoder(File.ReadAllBytes(Path.Combine(app, "images", "logo.png")), "logo.png");
            Verifier(logo.P[2] > 200 && logo.L == 32, "Bleu retiré : logo.png vient de Rouge (128 px ramené à 32)");
            Verifier(Outils.Sha1Fichier(Path.Combine(app, "images", "fond.jpg")) == origine["images/fond.jpg"], "fond.jpg revient à l'original exact");
            Verifier(Outils.Sha1Fichier(Path.Combine(app, "sounds", "clic.ogg")) == origine["sounds/clic.ogg"], "clic.ogg revient à l'original exact");

            // mise à jour de l'application pendant qu'un pack est actif
            EcrireImage(Path.Combine(app, "images", "logo.png"), Uni(32, 32, 1, 2, 3), new PngBitmapEncoder());
            string nouveauLogo = Outils.Sha1Fichier(Path.Combine(app, "images", "logo.png"));
            Verifier(cible.Verifier().Niveau == Niveau.Attention, "une mise à jour qui remet une image est signalée");
            cible.Appliquer(new List<Pack> { rouge }, null);
            cible.Appliquer(new List<Pack>(), null);
            var fin = Empreintes(app);
            Verifier(fin["images/logo.png"] == nouveauLogo, "après une mise à jour, le nouveau logo devient l'original");
            Verifier(fin.Where(kv => kv.Key != "images/logo.png").All(kv => origine[kv.Key] == kv.Value), "tout le reste revient à l'original exact");
            Verifier(!Directory.EnumerateFiles(Path.Combine(cible.DossierDonnees, "originaux"), "*", SearchOption.AllDirectories).Any(), "plus aucune sauvegarde quand rien n'est appliqué");

            // l'application change de dossier (mise à jour de Roblox) : l'ancien dossier est remis
            string app2 = Path.Combine(_tmp, "MonAppli2");
            foreach (var f in Directory.GetFiles(app, "*", SearchOption.AllDirectories))
            {
                string d = Path.Combine(app2, f.Substring(app.Length + 1));
                Directory.CreateDirectory(Path.GetDirectoryName(d));
                File.Copy(f, d);
            }
            cible.Appliquer(new List<Pack> { rouge }, null);
            var cible2 = new CibleFichiers("essai", "MonAppli", app2, Path.Combine(app2, "app.exe"));
            cible2.Appliquer(new List<Pack> { rouge }, null);
            Verifier(Outils.Sha1Fichier(Path.Combine(app, "images", "logo.png")) == nouveauLogo, "nouveau dossier : l'ancien retrouve ses images");
            var lg2 = Images.Decoder(File.ReadAllBytes(Path.Combine(app2, "images", "logo.png")), "logo.png");
            Verifier(lg2.P[2] > 200, "nouveau dossier : le pack y est appliqué");

            // pack modèle
            var rm = cible2.CreerModele(Path.Combine(cible2.DossierPacks, "Modèle"), null);
            Verifier(File.Exists(Path.Combine(cible2.DossierPacks, "Modèle", "sky", "sun.png")) && rm.Remplaces == 3,
                "pack modèle : 3 images d'origine, le DDS en PNG");
            var lm = Images.Decoder(File.ReadAllBytes(Path.Combine(cible2.DossierPacks, "Modèle", "images", "logo.png")), "x.png");
            Verifier(lm.P[0] < 10 && lm.P[2] < 10, "pack modèle : l'original mis de côté, pas l'image du pack");
        }

        static void EssaiAmongUs()
        {
            Console.WriteLine("Among Us (mod de packs)");
            string jeu = Path.Combine(_tmp, "Among Us");
            Directory.CreateDirectory(Path.Combine(jeu, "BepInEx", "plugins"));
            Directory.CreateDirectory(Path.Combine(jeu, "BepInEx", "config"));
            Directory.CreateDirectory(Path.Combine(jeu, "BepInEx", "packs-de-textures", "DejaLa"));
            File.WriteAllText(Path.Combine(jeu, "BepInEx", "packs-de-textures", "DejaLa", "pack.txt"), "pack du jeu");
            File.WriteAllBytes(Path.Combine(jeu, "Among Us.exe"), new byte[] { 1 });
            File.WriteAllBytes(Path.Combine(jeu, "BepInEx", "plugins", "AmongUsPacks.dll"), new byte[] { 1 });
            string cfg = Path.Combine(jeu, "BepInEx", "config", "fr.mods.amongus.packs.cfg");
            File.WriteAllText(cfg, "## Settings file\n\n[1. Packs]\n\n# Default value: \nPacksActifs = Ancien.zip\n\nFiltrage = Auto\n", Outils.Utf8);
            var c = new CibleAmongUs(jeu, "essai");
            Verifier(c.ActifsEnregistres().SequenceEqual(new[] { "Ancien.zip" }), "PacksActifs relu");
            Directory.CreateDirectory(c.DossierPacks);
            string src = Path.Combine(_tmp, "noel-src");
            EcrireImage(Path.Combine(src, "use.png"), Uni(10, 10, 255, 0, 0), new PngBitmapEncoder());
            Zipper(src, Path.Combine(c.DossierPacks, "Noël.zip"));
            var noel = LecteurDePacks.Lister(c.DossierPacks, "app")[0];
            var deja = c.PacksDeLApplication().First(p => p.Nom == "DejaLa");
            var r = c.Appliquer(new List<Pack> { noel, deja }, null);
            Verifier(File.Exists(Path.Combine(jeu, "BepInEx", "packs-de-textures", "Noël.zip")), "le pack de l'application est copié dans le jeu");
            Verifier(c.ActifsEnregistres().SequenceEqual(new[] { "Noël.zip", "DejaLa" }), "PacksActifs = Noël.zip, DejaLa");
            Verifier(File.ReadAllText(cfg).Contains("Filtrage = Auto"), "les autres réglages sont gardés");
            Verifier(!File.Exists(Path.Combine(jeu, "BepInEx", "packs-commandes.txt")), "jeu fermé : pas de commande de rechargement");
            Verifier(c.Verifier().Pret, "mod présent : prêt");
            File.Move(Path.Combine(jeu, "BepInEx", "plugins", "AmongUsPacks.dll"), Path.Combine(jeu, "BepInEx", "AmongUsPacks.dll"));
            Verifier(!c.Verifier().Pret, "mod absent : signalé");
        }

        static void EssaiMinecraft()
        {
            Console.WriteLine("Minecraft (options.txt)");
            string inst = Path.Combine(_tmp, "Instance MC");
            Directory.CreateDirectory(Path.Combine(inst, "resourcepacks", "Perso"));
            File.WriteAllText(Path.Combine(inst, "resourcepacks", "Perso", "pack.mcmeta"), "{\"pack\":{\"pack_format\":88,\"description\":{\"text\":\"Mon pack\",\"color\":\"gold\"}}}");
            File.WriteAllText(Path.Combine(inst, "options.txt"), "version:4000\nresourcePacks:[\"vanilla\",\"fabric\",\"file/Vieux.zip\"]\nincompatibleResourcePacks:[\"file/Vieux.zip\"]\nlang:fr_fr\n", Outils.Utf8);
            var c = new CibleMinecraft(inst, "essai", "Instance MC", "26.3");
            Directory.CreateDirectory(c.DossierPacks);
            string src = Path.Combine(_tmp, "neon-src");
            Directory.CreateDirectory(src);
            File.WriteAllText(Path.Combine(src, "pack.mcmeta"), "{\"pack\":{\"pack_format\":88,\"description\":\"Néon\"}}", Outils.Utf8);
            Zipper(src, Path.Combine(c.DossierPacks, "Néon.zip"));
            var neon = LecteurDePacks.Lister(c.DossierPacks, "app")[0];
            var perso = c.PacksDeLApplication().First(p => p.Nom == "Perso");
            Verifier(perso.Description == "Mon pack" && perso.FormatMinecraft == 88, "pack.mcmeta lu (description en composant, format 88)");
            Verifier(c.ActifsEnregistres().SequenceEqual(new[] { "Vieux.zip" }), "packs actifs relus dans options.txt");
            c.Appliquer(new List<Pack> { neon, perso }, null);
            string opt = File.ReadAllText(Path.Combine(inst, "options.txt"));
            Verifier(opt.Contains("resourcePacks:[\"vanilla\",\"fabric\",\"file/Perso\",\"file/Néon.zip\"]"), "options.txt : vanilla et fabric gardés, Néon en haut (dernier)");
            Verifier(opt.Contains("incompatibleResourcePacks:[]") && opt.Contains("lang:fr_fr"), "options.txt : le reste est gardé");
            Verifier(File.Exists(Path.Combine(inst, "resourcepacks", "Néon.zip")), "Néon.zip copié dans resourcepacks");
            Verifier(c.ActifsEnregistres().SequenceEqual(new[] { "Néon.zip", "Perso" }), "relu dans le bon ordre");
        }

        static void EssaiLecturePacks()
        {
            Console.WriteLine("Lecture des packs");
            string src = Path.Combine(_tmp, "zip-dossier");
            Directory.CreateDirectory(Path.Combine(src, "MonPack", "images"));
            File.WriteAllText(Path.Combine(src, "MonPack", "pack.txt"), "# commentaire\nUn joli pack\n");
            File.WriteAllBytes(Path.Combine(src, "MonPack", "pack.png"), Images.Png(Uni(16, 16, 1, 2, 3)));
            File.WriteAllBytes(Path.Combine(src, "MonPack", "images", "a.png"), Images.Png(Uni(4, 4, 1, 2, 3)));
            string dos = Path.Combine(_tmp, "zips");
            Directory.CreateDirectory(dos);
            Zipper(src, Path.Combine(dos, "Double.zip"));
            var p = LecteurDePacks.Lister(dos, "app")[0];
            Verifier(p.Description == "Un joli pack" && p.Icone != null, "zip avec un dossier dedans : icône et description trouvées");
            using (var c = new ContenuPack(p.Chemin))
                Verifier(c.Fichiers().SequenceEqual(new[] { "images/a.png" }), "zip avec un dossier dedans : chemins relatifs au pack");
        }
    }
}
