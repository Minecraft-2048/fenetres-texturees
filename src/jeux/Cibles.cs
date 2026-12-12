using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;

namespace PacksDeTextures
{
    public enum Niveau { Bien, Info, Attention, Erreur }

    public sealed class EtatCible
    {
        public bool Pret = true;           // on peut appliquer maintenant
        public string Message = "";
        public Niveau Niveau = Niveau.Bien;
    }

    public sealed class Rapport
    {
        public bool Reussi = true;
        public bool BesoinAdmin;
        public string Resume = "";
        public readonly List<string> Details = new List<string>();
        public int Remplaces, Restaures, Ignores;
    }

    /// <summary>Une application dont on peut changer les textures, et sa façon de les appliquer.</summary>
    public abstract class Cible
    {
        public string Id = "";              // unique, utilisable comme nom de fichier
        public string Nom = "";             // titre de la carte
        public string SousTitre = "";       // ligne sous le titre (version, lanceur...)
        public string Groupe;               // cartes regroupées (Minecraft : une carte, une liste d'instances)
        public string DossierPacksNom = ""; // sous-dossier de « packs » (Among Us, Minecraft, Roblox...)
        public ImageSource Icone;
        public bool Personnalisee;          // ajoutée par l'utilisateur

        public string DossierPacks => Path.Combine(Outils.DossierPacks, DossierPacksNom);
        public string DossierDonnees => Path.Combine(Outils.DossierDonnees, Id);

        /// <summary>Une phrase : comment les packs sont appliqués à cette application.</summary>
        public abstract string Explication { get; }
        public abstract EtatCible Verifier();
        /// <summary>Packs déjà présents dans l'application visée (dossier de packs du jeu).</summary>
        public virtual List<Pack> PacksDeLApplication() => new List<Pack>();
        /// <summary>Packs actifs (noms de fichier), celui qui passe avant les autres en premier.</summary>
        public abstract List<string> ActifsEnregistres();
        public abstract Rapport Appliquer(IList<Pack> actifs, Action<string> progres);
        public virtual bool PeutCreerModele => false;
        public virtual Rapport CreerModele(string dossierPack, Action<string> progres) { throw new NotSupportedException(); }
        public virtual string DossierApplication => null;
        /// <summary>Texte d'aide affiché quand la liste des packs disponibles est vide.</summary>
        public virtual string AideFormat => "";

        public override string ToString() => Nom + (string.IsNullOrEmpty(SousTitre) ? "" : " — " + SousTitre);
    }

    // =====================================================================================================
    //  Remplacement de fichiers (n'importe quelle application dont les images sont des fichiers) : les images d'un
    //  pack sont rangées comme dans le dossier de l'application ; l'original est mis de côté avant d'être remplacé
    //  et revient quand le pack est retiré, comme les textures de Minecraft reviennent quand on retire un pack.
    // =====================================================================================================
    public class CibleFichiers : Cible
    {
        protected string _dossier;
        public string Exe = "";                       // pour l'icône et pour savoir si l'application est ouverte
        public List<string> Processus = new List<string>();
        public bool MemeTaille = true;                // une image du pack prend la taille de l'original

        public CibleFichiers(string id, string nom, string dossier, string exe)
        {
            Id = id; Nom = nom; _dossier = dossier; Exe = exe ?? "";
            DossierPacksNom = Outils.NomSur(nom);
            if (!string.IsNullOrEmpty(Exe)) Processus.Add(Path.GetFileNameWithoutExtension(Exe));
        }

        public override string DossierApplication => _dossier;

        public override string Explication =>
            "Les images du pack remplacent les fichiers du même nom dans le dossier de l'application (les originaux sont gardés de côté et reviennent quand tu retires le pack).";

        public override string AideFormat =>
            "Un pack = un dossier (ou un .zip) rangé comme le dossier de l'application : par exemple « MonPack/" +
            ExempleChemin() + " ». « Créer un pack modèle » copie toutes les images d'origine pour les retoucher.";

        protected virtual string ExempleChemin() => "images/logo.png";

        public override bool PeutCreerModele => true;

        public override EtatCible Verifier()
        {
            var e = new EtatCible();
            string d = DossierApplication;
            if (string.IsNullOrEmpty(d) || !Directory.Exists(d))
            {
                e.Pret = false; e.Niveau = Niveau.Erreur; e.Message = Nom + " est introuvable (dossier « " + d + " »).";
                return e;
            }
            if (Outils.ProcessusOuvert(Processus))
            {
                e.Pret = false; e.Niveau = Niveau.Attention;
                e.Message = Nom + " est ouvert : ferme-le avant d'appliquer les packs (ses images sont en cours d'utilisation).";
                return e;
            }
            var etat = Etat.Lire(this);
            if (etat.Dossier != null && etat.Fichiers.Count > 0 && !string.Equals(etat.Dossier, d, StringComparison.OrdinalIgnoreCase))
            {
                e.Niveau = Niveau.Attention;
                e.Message = Nom + " a été mis à jour : ses packs ne sont plus appliqués. Clique sur « Appliquer » pour les remettre.";
                return e;
            }
            if (etat.Fichiers.Count > 0 && etat.Fichiers.Any(f => Outils.Sha1Fichier(Path.Combine(d, Outils.VersWindows(f.Rel))) != f.Empreinte))
            {
                e.Niveau = Niveau.Attention;
                e.Message = "Certaines images ont été remplacées par une mise à jour de " + Nom + " : clique sur « Appliquer » pour remettre les packs.";
                return e;
            }
            e.Message = etat.Fichiers.Count > 0
                ? etat.Fichiers.Count + " fichier(s) de " + Nom + " remplacé(s) par les packs actifs."
                : "Aucun pack appliqué pour l'instant : " + Nom + " a ses images d'origine.";
            e.Niveau = etat.Fichiers.Count > 0 ? Niveau.Bien : Niveau.Info;
            return e;
        }

        public override List<string> ActifsEnregistres() => Etat.Lire(this).Actifs;

        // ------------------------------------------------------------------ état enregistré

        public sealed class FichierRemplace
        {
            public string Rel = "";        // chemin relatif dans le dossier de l'application
            public string Empreinte = "";  // SHA-1 de ce qu'on a écrit
            public bool OriginalExistait = true;
            public string Pack = "";
        }

        public sealed class Etat
        {
            public string Dossier;
            public List<string> Actifs = new List<string>();
            public List<FichierRemplace> Fichiers = new List<FichierRemplace>();

            static string Chemin(Cible c) => Path.Combine(c.DossierDonnees, "etat.txt");

            public static Etat Lire(Cible c)
            {
                var e = new Etat();
                string f = Chemin(c);
                if (!File.Exists(f)) return e;
                foreach (var l in File.ReadAllLines(f, Outils.Utf8))
                {
                    if (l.StartsWith("dossier=")) e.Dossier = l.Substring(8);
                    else if (l.StartsWith("actifs=")) e.Actifs = l.Substring(7).Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                    else if (l.StartsWith("f\t"))
                    {
                        var p = l.Split('\t');
                        if (p.Length >= 5) e.Fichiers.Add(new FichierRemplace { Rel = p[1], Empreinte = p[2], OriginalExistait = p[3] == "1", Pack = p[4] });
                    }
                }
                return e;
            }

            public void Ecrire(Cible c)
            {
                var sb = new StringBuilder();
                sb.AppendLine("# État des packs appliqués par « Packs de textures » (ne pas modifier à la main)");
                sb.AppendLine("dossier=" + Dossier);
                sb.AppendLine("actifs=" + string.Join("|", Actifs));
                foreach (var f in Fichiers) sb.AppendLine("f\t" + f.Rel + "\t" + f.Empreinte + "\t" + (f.OriginalExistait ? "1" : "0") + "\t" + f.Pack);
                Directory.CreateDirectory(c.DossierDonnees);
                File.WriteAllText(Chemin(c), sb.ToString(), Outils.Utf8);
            }
        }

        string DossierOriginaux => Path.Combine(DossierDonnees, "originaux");

        /// <summary>Index des fichiers de l'application : chemin exact, et chemin sans extension pour les images (une
        /// image .png du pack peut remplacer un .jpg, un .dds ou un .tex : elle est convertie).</summary>
        sealed class Index
        {
            public readonly Dictionary<string, string> Exact = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, List<string>> SansExtension = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

            public Index(string racine)
            {
                foreach (var f in Directory.EnumerateFiles(racine, "*", SearchOption.AllDirectories))
                {
                    if (!Images.Autorise(f)) continue;
                    string rel = Outils.Rel(racine, f);
                    Exact[rel] = rel;
                    if (Images.EstImage(f))
                    {
                        string cle = SansExt(rel);
                        if (!SansExtension.TryGetValue(cle, out var l)) SansExtension[cle] = l = new List<string>();
                        l.Add(rel);
                    }
                }
            }

            public static string SansExt(string rel)
            {
                int s = rel.LastIndexOf('/'), p = rel.LastIndexOf('.');
                return p > s ? rel.Substring(0, p) : rel;
            }

            public string Trouver(string relPack)
            {
                if (Exact.TryGetValue(relPack, out var r)) return r;
                if (!Images.EstImage(relPack)) return null;
                if (SansExtension.TryGetValue(SansExt(relPack), out var l)) return l[0];
                return null;
            }
        }

        public override Rapport Appliquer(IList<Pack> actifs, Action<string> progres)
        {
            var rap = new Rapport();
            string racine = DossierApplication;
            if (string.IsNullOrEmpty(racine) || !Directory.Exists(racine))
            {
                rap.Reussi = false; rap.Resume = Nom + " est introuvable."; return rap;
            }
            if (!Outils.PeutEcrire(racine)) { rap.Reussi = false; rap.BesoinAdmin = true; rap.Resume = "Le dossier de " + Nom + " est protégé par Windows."; return rap; }

            var ancien = Etat.Lire(this);
            Directory.CreateDirectory(DossierOriginaux);

            // 1. l'application a changé de dossier (mise à jour de Roblox...) : on remet l'ancien dossier s'il existe encore
            if (ancien.Dossier != null && !string.Equals(ancien.Dossier, racine, StringComparison.OrdinalIgnoreCase))
            {
                if (Directory.Exists(ancien.Dossier) && Outils.PeutEcrire(ancien.Dossier))
                    foreach (var f in ancien.Fichiers) Remettre(ancien.Dossier, f, rap, false);
                try { Directory.Delete(DossierOriginaux, true); } catch { }
                Directory.CreateDirectory(DossierOriginaux);
                ancien = new Etat();
            }

            progres?.Invoke("Lecture des fichiers de " + Nom + "...");
            var index = new Index(racine);

            // 2. ce que veulent les packs actifs : le premier de la liste passe avant les autres
            var voulu = new Dictionary<string, Tuple<Pack, string>>(StringComparer.OrdinalIgnoreCase); // rel original -> (pack, rel dans le pack)
            for (int i = actifs.Count - 1; i >= 0; i--)
            {
                var p = actifs[i];
                using (var c = new ContenuPack(p.Chemin))
                {
                    foreach (var rel in c.Fichiers())
                    {
                        if (!Images.Autorise(rel)) { rap.Ignores++; Note(rap, p.Nom + " : « " + rel + " » ignoré (seuls les images, sons et polices peuvent être remplacés)."); continue; }
                        string cible = index.Trouver(rel);
                        if (cible == null) { rap.Ignores++; Note(rap, p.Nom + " : « " + rel + " » n'existe pas dans " + Nom + "."); continue; }
                        voulu[cible] = Tuple.Create(p, rel);
                    }
                }
            }

            var nouveau = new Etat { Dossier = racine, Actifs = actifs.Select(a => a.Fichier).ToList() };
            var dejaFaits = ancien.Fichiers.ToDictionary(f => f.Rel, StringComparer.OrdinalIgnoreCase);

            // 3. fichiers qu'aucun pack ne remplace plus : l'original revient
            foreach (var f in ancien.Fichiers)
            {
                if (voulu.ContainsKey(f.Rel)) continue;
                Remettre(racine, f, rap, true);
            }

            // 4. fichiers à remplacer (en ouvrant chaque pack une seule fois)
            int n = 0;
            foreach (var groupe in voulu.GroupBy(v => v.Value.Item1))
            {
                using (var c = new ContenuPack(groupe.Key.Chemin))
                {
                    foreach (var v in groupe)
                    {
                        n++;
                        if (n % 20 == 0) progres?.Invoke($"Application des packs : {n} / {voulu.Count}...");
                        string rel = v.Key;
                        string chemin = Path.Combine(racine, Outils.VersWindows(rel));
                        string sauvegarde = Path.Combine(DossierOriginaux, Outils.VersWindows(rel));
                        dejaFaits.TryGetValue(rel, out var avant);
                        try
                        {
                            string actuel = Outils.Sha1Fichier(chemin);
                            if (avant == null && !File.Exists(sauvegarde))
                            {
                                // première fois : l'original est mis de côté (une sauvegarde déjà là sans état = reste d'un
                                // essai interrompu : c'est elle le vrai original, on la garde)
                                if (File.Exists(chemin)) Outils.Copier(chemin, sauvegarde);
                            }
                            else if (avant != null && actuel != avant.Empreinte && File.Exists(chemin))
                            {
                                // l'application a remis son propre fichier (mise à jour) : il devient l'original
                                Outils.Copier(chemin, sauvegarde);
                            }
                            byte[] original = File.Exists(sauvegarde) ? File.ReadAllBytes(sauvegarde) : File.ReadAllBytes(chemin);
                            byte[] source = c.Lire(v.Value.Item2);
                            string remarque = null;
                            byte[] pret = Images.EstImage(rel)
                                ? Images.Preparer(source, v.Value.Item2, original, rel, MemeTaille, out remarque)
                                : source;
                            if (pret == null)
                            {
                                rap.Ignores++;
                                Note(rap, groupe.Key.Nom + " : « " + v.Value.Item2 + " » non appliqué (" + remarque + ").");
                                if (avant != null) Remettre(racine, avant, rap, true);
                                else if (File.Exists(sauvegarde))
                                {
                                    if (Outils.Sha1Fichier(sauvegarde) != actuel) Outils.Copier(sauvegarde, chemin);
                                    Outils.Supprimer(sauvegarde);
                                }
                                continue;
                            }
                            if (remarque != null) Note(rap, groupe.Key.Nom + " : « " + v.Value.Item2 + " » : " + remarque + ".");
                            string empreinte = Outils.Sha1(pret);
                            if (actuel != empreinte) Outils.Ecrire(chemin, pret);
                            nouveau.Fichiers.Add(new FichierRemplace { Rel = rel, Empreinte = empreinte, OriginalExistait = true, Pack = groupe.Key.Fichier });
                            rap.Remplaces++;
                        }
                        catch (UnauthorizedAccessException)
                        {
                            rap.Reussi = false; rap.BesoinAdmin = true;
                            Note(rap, "Accès refusé à « " + rel + " ».");
                        }
                        catch (Exception ex)
                        {
                            rap.Ignores++;
                            Note(rap, groupe.Key.Nom + " : « " + rel + " » : " + ex.Message);
                        }
                    }
                }
            }

            nouveau.Ecrire(this);
            Outils.RetirerDossiersVides(DossierOriginaux, false);
            rap.Resume = actifs.Count == 0
                ? (rap.Restaures > 0 ? $"Images d'origine remises ({rap.Restaures} fichier(s))." : "Aucun pack actif : rien à changer.")
                : $"{rap.Remplaces} fichier(s) remplacé(s)" + (rap.Restaures > 0 ? $", {rap.Restaures} remis d'origine" : "") +
                  (rap.Ignores > 0 ? $", {rap.Ignores} ignoré(s)" : "") + ".";
            Outils.Journal(Nom + " : " + rap.Resume);
            return rap;
        }

        static void Note(Rapport r, string s) { if (r.Details.Count < 200) r.Details.Add(s); }

        /// <summary>Remet l'original d'un fichier remplacé. Si l'application a écrit son propre fichier entre-temps (mise à
        /// jour), on le laisse : c'est le nouvel original.</summary>
        void Remettre(string racine, FichierRemplace f, Rapport rap, bool compter)
        {
            string chemin = Path.Combine(racine, Outils.VersWindows(f.Rel));
            string sauvegarde = Path.Combine(DossierOriginaux, Outils.VersWindows(f.Rel));
            try
            {
                if (Outils.Sha1Fichier(chemin) == f.Empreinte)
                {
                    if (File.Exists(sauvegarde)) Outils.Copier(sauvegarde, chemin);
                    else if (!f.OriginalExistait) Outils.Supprimer(chemin);
                }
                Outils.Supprimer(sauvegarde);
                if (compter) rap.Restaures++;
            }
            catch (Exception ex) { Note(rap, "Impossible de remettre « " + f.Rel + " » : " + ex.Message); }
        }

        public override Rapport CreerModele(string dossierPack, Action<string> progres)
        {
            var rap = new Rapport();
            string racine = DossierApplication;
            var etat = Etat.Lire(this);
            var remplaces = new HashSet<string>(etat.Fichiers.Select(f => f.Rel), StringComparer.OrdinalIgnoreCase);
            Directory.CreateDirectory(dossierPack);
            int n = 0;
            foreach (var f in Directory.EnumerateFiles(racine, "*", SearchOption.AllDirectories))
            {
                if (!Images.EstImage(f)) continue;
                string rel = Outils.Rel(racine, f);
                // si un pack est appliqué, on exporte l'original mis de côté, pas l'image du pack
                string source = remplaces.Contains(rel) ? Path.Combine(DossierOriginaux, Outils.VersWindows(rel)) : f;
                if (!File.Exists(source)) source = f;
                try
                {
                    byte[] d = File.ReadAllBytes(source);
                    var fmt = Images.Detecter(d);
                    string dest = Path.Combine(dossierPack, Outils.VersWindows(rel));
                    if (fmt == FormatImage.Dds)
                    {
                        // un DDS devient un PNG facile à retoucher ; il sera reconverti en DDS à l'application
                        var e = Dds.LireEntete(d);
                        if (!Dds.PrisEnCharge(e)) { rap.Ignores++; continue; }
                        dest = Path.ChangeExtension(dest, ".png");
                        Outils.Ecrire(dest, Images.Png(Dds.Decoder(d)));
                    }
                    else Outils.Ecrire(dest, d);
                    n++;
                    if (n % 50 == 0) progres?.Invoke($"Copie des images d'origine : {n}...");
                }
                catch (Exception ex) { rap.Ignores++; Note(rap, rel + " : " + ex.Message); }
            }
            File.WriteAllText(Path.Combine(dossierPack, "pack.txt"),
                "Modèle : les images d'origine de " + Nom + ", à retoucher. Supprime celles que tu ne changes pas.", Outils.Utf8);
            rap.Remplaces = n;
            rap.Resume = n + " image(s) d'origine copiées dans « " + Path.GetFileName(dossierPack) + " ».";
            return rap;
        }
    }

    /// <summary>Roblox (ou Roblox Studio) : le dossier change à chaque mise à jour (Versions\version-xxxx).</summary>
    public sealed class CibleRoblox : CibleFichiers
    {
        readonly string _exe;

        public CibleRoblox(bool studio) : base(studio ? "roblox-studio" : "roblox", studio ? "Roblox Studio" : "Roblox", null, null)
        {
            _exe = studio ? "RobloxStudioBeta.exe" : "RobloxPlayerBeta.exe";
            DossierPacksNom = "Roblox";
            Processus.Clear();
            Processus.Add(Path.GetFileNameWithoutExtension(_exe));
            _dossier = Trouver(_exe);
            if (_dossier != null)
            {
                Exe = Path.Combine(_dossier, _exe);
                SousTitre = _dossier.IndexOf(@"\XboxGames\", StringComparison.OrdinalIgnoreCase) >= 0
                    ? "Xbox / Microsoft Store" : Path.GetFileName(_dossier);
            }
        }

        public bool Trouve => _dossier != null;

        public override string DossierApplication => Trouver(_exe) ?? _dossier;

        protected override string ExempleChemin() => "content/textures/Cursors/KeyboardMouse/ArrowFarCursor.png";

        public static string Trouver(string exe)
        {
            var dossiers = new List<string>();
            foreach (var b in new[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Bloxstrap", "Versions"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Fishstrap", "Versions"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Roblox", "Versions") })
            {
                if (!Directory.Exists(b)) continue;
                foreach (var v in Directory.GetDirectories(b))
                    if (File.Exists(Path.Combine(v, exe))) dossiers.Add(v);
            }
            // Roblox du Microsoft Store (application Xbox) : <disque>:\XboxGames\Roblox\Content, mêmes dossiers d'images
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                    string c = Path.Combine(d.RootDirectory.FullName, "XboxGames", "Roblox", "Content");
                    if (File.Exists(Path.Combine(c, exe))) dossiers.Add(c);
                }
                catch { }
            }
            return dossiers.OrderByDescending(v => File.GetLastWriteTime(Path.Combine(v, exe))).FirstOrDefault();
        }
    }
}
