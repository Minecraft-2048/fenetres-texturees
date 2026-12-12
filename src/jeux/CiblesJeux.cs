using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace PacksDeTextures
{
    // =====================================================================================================
    //  Among Us : le mod « Packs de textures » (BepInEx) sait déjà appliquer des packs. L'application copie les packs
    //  dans BepInEx/packs-de-textures, écrit la liste dans son réglage PacksActifs, et si le jeu est ouvert lui demande
    //  de recharger (fichier BepInEx/packs-commandes.txt, lu chaque seconde par le mod) : le jeu change tout de suite.
    // =====================================================================================================
    public sealed class CibleAmongUs : Cible
    {
        public readonly string DossierJeu;

        public CibleAmongUs(string dossierJeu, string variante)
        {
            DossierJeu = dossierJeu;
            Id = "among-us";
            Nom = "Among Us";
            SousTitre = variante;
            DossierPacksNom = "Among Us";
        }

        string BepInEx => Path.Combine(DossierJeu, "BepInEx");
        string DossierPacksDuJeu => Path.Combine(BepInEx, "packs-de-textures");
        string Reglages => Path.Combine(BepInEx, "config", "fr.mods.amongus.packs.cfg");
        string Mod => Path.Combine(BepInEx, "plugins", "AmongUsPacks.dll");
        public string Exe => Path.Combine(DossierJeu, "Among Us.exe");

        public override string DossierApplication => DossierJeu;

        public override string Explication =>
            "Les packs sont copiés dans le dossier des packs du mod « Packs de textures » d'Among Us et choisis dans ses réglages ; si le jeu est ouvert, il les recharge tout de suite.";

        public override string AideFormat =>
            "Un pack Among Us = un dossier (ou un .zip) d'images PNG nommées comme les sprites du jeu (use.png, report.png, kill.png...), avec pack.png et pack.txt.";

        public static string Trouver(out string variante)
        {
            var essais = new List<Tuple<string, string>>
            {
                Tuple.Create(@"C:\XboxGames\Among Us\Content", "Xbox / Microsoft Store"),
                Tuple.Create(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Epic Games", "AmongUs"), "Epic Games"),
            };
            foreach (var steam in DossiersSteam())
                essais.Add(Tuple.Create(Path.Combine(steam, "steamapps", "common", "Among Us"), "Steam"));
            foreach (var e in essais)
                if (File.Exists(Path.Combine(e.Item1, "Among Us.exe"))) { variante = e.Item2; return e.Item1; }
            variante = null;
            return null;
        }

        /// <summary>Bibliothèques Steam (libraryfolders.vdf).</summary>
        public static List<string> DossiersSteam()
        {
            var l = new List<string>();
            string steam = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam");
            if (Directory.Exists(steam)) l.Add(steam);
            string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                {
                    string p = m.Groups[1].Value.Replace(@"\\", @"\");
                    if (Directory.Exists(p) && !l.Contains(p, StringComparer.OrdinalIgnoreCase)) l.Add(p);
                }
            return l;
        }

        bool JeuOuvert() => Outils.ProcessusOuvert(new[] { "Among Us" });

        public override EtatCible Verifier()
        {
            var e = new EtatCible();
            if (!Directory.Exists(BepInEx))
            {
                e.Pret = false; e.Niveau = Niveau.Erreur;
                e.Message = "BepInEx n'est pas installé dans Among Us : installe le mod « Packs de textures » avec InstallateurPacks.exe.";
                return e;
            }
            if (!File.Exists(Mod))
            {
                bool desactive = File.Exists(Path.Combine(BepInEx, "mods-desactives", "AmongUsPacks.dll"));
                e.Pret = false; e.Niveau = Niveau.Erreur;
                e.Message = desactive
                    ? "Le mod « Packs de textures » est désactivé : réactive-le dans « Mods Among Us »."
                    : "Le mod « Packs de textures » n'est pas installé dans Among Us (AmongUsPacks.dll).";
                return e;
            }
            if (JeuOuvert())
            {
                e.Niveau = Niveau.Info;
                e.Message = "Among Us est ouvert : en cliquant sur « Appliquer », le jeu recharge les packs tout de suite.";
                return e;
            }
            e.Message = "Mod « Packs de textures » installé. Les packs choisis seront là au prochain lancement du jeu.";
            return e;
        }

        public override List<Pack> PacksDeLApplication() => LecteurDePacks.Lister(DossierPacksDuJeu, "jeu");

        public override List<string> ActifsEnregistres()
        {
            if (!File.Exists(Reglages)) return new List<string>();
            foreach (var l in File.ReadAllLines(Reglages, Outils.Utf8))
            {
                var m = Regex.Match(l, @"^\s*PacksActifs\s*=\s*(.*)$");
                if (m.Success)
                    return m.Groups[1].Value.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            }
            return new List<string>();
        }

        public override Rapport Appliquer(IList<Pack> actifs, Action<string> progres)
        {
            var rap = new Rapport();
            Directory.CreateDirectory(DossierPacksDuJeu);
            var noms = new List<string>();
            foreach (var p in actifs)
            {
                string nom = p.Fichier;
                if (p.Origine == "app")
                {
                    nom = p.Fichier.Replace(",", " ");
                    string dest = Path.Combine(DossierPacksDuJeu, nom);
                    progres?.Invoke("Copie de « " + p.Nom + " » dans Among Us...");
                    try
                    {
                        if (p.EstZip)
                        {
                            var fi = new FileInfo(dest);
                            if (!fi.Exists || fi.Length != p.Taille || Outils.Sha1Fichier(dest) != Outils.Sha1Fichier(p.Chemin))
                                File.Copy(p.Chemin, dest, true);
                        }
                        else
                        {
                            if (Directory.Exists(dest)) Directory.Delete(dest, true);
                            Outils.CopierDossier(p.Chemin, dest);
                        }
                        rap.Remplaces++;
                    }
                    catch (Exception ex) { rap.Reussi = false; rap.Details.Add(p.Nom + " : " + ex.Message); continue; }
                }
                noms.Add(nom);
            }
            EcrireReglage(string.Join(", ", noms));
            bool direct = JeuOuvert();
            if (direct) File.AppendAllText(Path.Combine(BepInEx, "packs-commandes.txt"), "recharger" + Environment.NewLine);
            rap.Resume = (noms.Count == 0 ? "Aucun pack actif dans Among Us" : noms.Count + " pack(s) actif(s) dans Among Us") +
                         (direct ? " : le jeu les recharge maintenant." : " : ils seront là au prochain lancement.");
            Outils.Journal(rap.Resume + " (" + string.Join(", ", noms) + ")");
            return rap;
        }

        void EcrireReglage(string valeur)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Reglages));
            if (!File.Exists(Reglages))
            {
                // le mod complètera ce fichier à son premier lancement, en gardant cette valeur
                File.WriteAllText(Reglages, "[1. Packs]" + Environment.NewLine + Environment.NewLine + "PacksActifs = " + valeur + Environment.NewLine, Outils.Utf8);
                return;
            }
            var lignes = File.ReadAllLines(Reglages, Outils.Utf8).ToList();
            int i = lignes.FindIndex(l => Regex.IsMatch(l, @"^\s*PacksActifs\s*="));
            if (i >= 0) lignes[i] = "PacksActifs = " + valeur;
            else
            {
                int s = lignes.FindIndex(l => l.Trim() == "[1. Packs]");
                if (s < 0) { lignes.Insert(0, "[1. Packs]"); s = 0; }
                lignes.Insert(s + 1, "PacksActifs = " + valeur);
            }
            File.WriteAllLines(Reglages, lignes, Outils.Utf8);
        }
    }

    // =====================================================================================================
    //  Minecraft (Java) : la vraie méthode de Minecraft. Les packs vont dans resourcepacks/ de l'instance, et la liste
    //  des packs choisis est écrite dans options.txt (resourcePacks), comme le fait l'écran des packs du jeu.
    // =====================================================================================================
    public sealed class CibleMinecraft : Cible
    {
        public readonly string DossierInstance;
        public readonly string Lanceur;
        public readonly string Version;

        public CibleMinecraft(string dossier, string lanceur, string nomInstance, string version)
        {
            DossierInstance = dossier;
            Lanceur = lanceur;
            Version = version ?? "";
            Id = "minecraft-" + Outils.Sha1(Outils.Utf8.GetBytes(dossier.ToLowerInvariant())).Substring(0, 10);
            Nom = nomInstance;
            SousTitre = lanceur + (string.IsNullOrEmpty(Version) ? "" : " · " + Version);
            Groupe = "Minecraft";
            DossierPacksNom = "Minecraft";
        }

        string Options => Path.Combine(DossierInstance, "options.txt");
        string Resourcepacks => Path.Combine(DossierInstance, "resourcepacks");
        public override string DossierApplication => DossierInstance;
        public DateTime DernierePartie => File.Exists(Options) ? File.GetLastWriteTime(Options) : Directory.GetLastWriteTime(DossierInstance);

        public override string Explication =>
            "Exactement la méthode de Minecraft : les packs sont copiés dans resourcepacks/ de l'instance et activés dans options.txt.";

        public override string AideFormat =>
            "Un pack Minecraft = un pack de ressources normal : pack.mcmeta, pack.png et un dossier assets/minecraft/textures/...";

        public override EtatCible Verifier()
        {
            var e = new EtatCible();
            if (MinecraftOuvert())
            {
                e.Pret = false; e.Niveau = Niveau.Attention;
                e.Message = "Minecraft est ouvert sur cette instance : ferme-le avant d'appliquer (il réécrit options.txt en quittant).";
                return e;
            }
            e.Message = "Instance « " + Nom + " » (" + Lanceur + ") : les packs seront actifs au prochain lancement.";
            return e;
        }

        bool MinecraftOuvert()
        {
            try
            {
                using (var s = new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE Name='javaw.exe' OR Name='java.exe'"))
                    foreach (ManagementObject o in s.Get())
                    {
                        string cl = o["CommandLine"] as string ?? "";
                        if (cl.IndexOf(DossierInstance.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    }
            }
            catch { }
            return false;
        }

        public override List<Pack> PacksDeLApplication()
        {
            var l = new List<Pack>();
            if (!Directory.Exists(Resourcepacks)) return l;
            foreach (var p in LecteurDePacks.Lister(Resourcepacks, "jeu"))
                if (p.EstZip || File.Exists(Path.Combine(p.Chemin, "pack.mcmeta"))) l.Add(p);
            return l;
        }

        static List<string> LireListe(string json)
        {
            try
            {
                var o = new JavaScriptSerializer().DeserializeObject(json) as object[];
                return o?.Select(x => x?.ToString() ?? "").ToList() ?? new List<string>();
            }
            catch { return new List<string>(); }
        }

        static string EcrireListe(IEnumerable<string> l) => new JavaScriptSerializer().Serialize(l.ToArray());

        List<string> ListeOptions(string cle)
        {
            if (!File.Exists(Options)) return null;
            foreach (var l in File.ReadAllLines(Options, Outils.Utf8))
                if (l.StartsWith(cle + ":")) return LireListe(l.Substring(cle.Length + 1));
            return null;
        }

        public override List<string> ActifsEnregistres()
        {
            var l = ListeOptions("resourcePacks") ?? new List<string>();
            // dans options.txt, le dernier passe avant les autres : on renverse pour avoir le haut de la liste en premier
            return l.Where(x => x.StartsWith("file/")).Select(x => x.Substring(5)).Reverse().ToList();
        }

        public override Rapport Appliquer(IList<Pack> actifs, Action<string> progres)
        {
            var rap = new Rapport();
            Directory.CreateDirectory(Resourcepacks);
            foreach (var p in actifs.Where(a => a.Origine == "app"))
            {
                progres?.Invoke("Copie de « " + p.Nom + " » dans resourcepacks...");
                try
                {
                    string dest = Path.Combine(Resourcepacks, p.Fichier);
                    if (p.EstZip)
                    {
                        if (!File.Exists(dest) || Outils.Sha1Fichier(dest) != Outils.Sha1Fichier(p.Chemin)) File.Copy(p.Chemin, dest, true);
                    }
                    else { if (Directory.Exists(dest)) Directory.Delete(dest, true); Outils.CopierDossier(p.Chemin, dest); }
                    rap.Remplaces++;
                }
                catch (Exception ex) { rap.Reussi = false; rap.Details.Add(p.Nom + " : " + ex.Message); }
            }
            var actuels = ListeOptions("resourcePacks") ?? new List<string> { "vanilla" };
            var integres = actuels.Where(x => !x.StartsWith("file/")).ToList();
            if (integres.Count == 0) integres.Add("vanilla");
            var nouveaux = integres.Concat(actifs.Reverse().Select(p => "file/" + p.Fichier)).ToList();
            var incompatibles = (ListeOptions("incompatibleResourcePacks") ?? new List<string>()).Where(x => nouveaux.Contains(x)).ToList();
            var lignes = File.Exists(Options) ? File.ReadAllLines(Options, Outils.Utf8).ToList() : new List<string>();
            Remplacer(lignes, "resourcePacks", EcrireListe(nouveaux));
            Remplacer(lignes, "incompatibleResourcePacks", EcrireListe(incompatibles));
            File.WriteAllLines(Options, lignes, Outils.Utf8);
            foreach (var p in actifs.Where(a => a.FormatMinecraft > 0 && a.FormatMinecraft < 15))
                rap.Details.Add("« " + p.Nom + " » est fait pour une ancienne version de Minecraft (pack_format " + p.FormatMinecraft + ") : le jeu peut le marquer « incompatible ».");
            rap.Resume = actifs.Count == 0 ? "Aucun pack actif dans « " + Nom + " »." : actifs.Count + " pack(s) actif(s) dans « " + Nom + " » : lance Minecraft pour les voir.";
            Outils.Journal("Minecraft " + Nom + " : " + string.Join(", ", nouveaux));
            return rap;
        }

        static void Remplacer(List<string> lignes, string cle, string valeur)
        {
            int i = lignes.FindIndex(l => l.StartsWith(cle + ":"));
            if (i >= 0) lignes[i] = cle + ":" + valeur; else lignes.Add(cle + ":" + valeur);
        }

        // ------------------------------------------------------------------ recherche des instances

        public static List<CibleMinecraft> Trouver()
        {
            var l = new List<CibleMinecraft>();
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string profil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            string officiel = Path.Combine(appData, ".minecraft");
            if (Directory.Exists(officiel)) l.Add(new CibleMinecraft(officiel, "Launcher officiel", ".minecraft", null));

            AjouterInstances(l, Path.Combine(profil, "curseforge", "minecraft", "Instances"), "CurseForge", d => d, VersionCurseForge);
            AjouterInstances(l, Path.Combine(appData, "PrismLauncher", "instances"), "Prism", d => Directory.Exists(Path.Combine(d, ".minecraft")) ? Path.Combine(d, ".minecraft") : Path.Combine(d, "minecraft"), VersionPrism);
            AjouterInstances(l, Path.Combine(appData, "ModrinthApp", "profiles"), "Modrinth", d => d, d => null);
            AjouterInstances(l, Path.Combine(local, ".ftba", "instances"), "FTB", d => d, d => null);
            return l.OrderByDescending(c => c.DernierePartie).ToList();
        }

        static void AjouterInstances(List<CibleMinecraft> l, string racine, string lanceur, Func<string, string> jeu, Func<string, string> version)
        {
            if (!Directory.Exists(racine)) return;
            foreach (var d in Directory.GetDirectories(racine))
            {
                try
                {
                    string g = jeu(d);
                    if (!Directory.Exists(g)) continue;
                    if (!File.Exists(Path.Combine(g, "options.txt")) && !Directory.Exists(Path.Combine(g, "resourcepacks")) && !Directory.Exists(Path.Combine(g, "mods"))) continue;
                    string nom = Path.GetFileName(d);
                    if (lanceur == "FTB") nom = NomFtb(d) ?? nom;
                    l.Add(new CibleMinecraft(g, lanceur, nom, version(d)));
                }
                catch { }
            }
        }

        static string VersionCurseForge(string d)
        {
            try
            {
                string f = Path.Combine(d, "minecraftinstance.json");
                if (!File.Exists(f)) return null;
                var m = Regex.Match(File.ReadAllText(f), "\"gameVersion\"\\s*:\\s*\"([^\"]+)\"");
                return m.Success ? m.Groups[1].Value : null;
            }
            catch { return null; }
        }

        static string VersionPrism(string d)
        {
            try
            {
                string f = Path.Combine(d, "mmc-pack.json");
                if (!File.Exists(f)) return null;
                var m = Regex.Match(File.ReadAllText(f), "\"uid\"\\s*:\\s*\"net.minecraft\"[^}]*?\"version\"\\s*:\\s*\"([^\"]+)\"", RegexOptions.Singleline);
                return m.Success ? m.Groups[1].Value : null;
            }
            catch { return null; }
        }

        static string NomFtb(string d)
        {
            try
            {
                string f = Path.Combine(d, "instance.json");
                if (!File.Exists(f)) return null;
                var m = Regex.Match(File.ReadAllText(f), "\"name\"\\s*:\\s*\"([^\"]+)\"");
                return m.Success ? m.Groups[1].Value : null;
            }
            catch { return null; }
        }
    }

    /// <summary>Toutes les applications reconnues sur ce PC, et celles ajoutées à la main.</summary>
    public static class Detecteur
    {
        public static List<Cible> Toutes()
        {
            var l = new List<Cible>();
            try
            {
                string dossier = CibleAmongUs.Trouver(out string variante);
                if (dossier != null) l.Add(new CibleAmongUs(dossier, variante));
            }
            catch { }
            try { l.AddRange(CibleMinecraft.Trouver()); } catch { }
            try
            {
                var r = new CibleRoblox(false); if (r.Trouve) l.Add(r);
                var s = new CibleRoblox(true); if (s.Trouve) l.Add(s);
            }
            catch { }
            l.AddRange(Personnalisees());
            return l;
        }

        /// <summary>Applications ajoutées par « Ajouter une application » : un fichier par application dans applications/.</summary>
        public static List<Cible> Personnalisees()
        {
            var l = new List<Cible>();
            if (!Directory.Exists(Outils.DossierApplications)) return l;
            foreach (var f in Directory.GetFiles(Outils.DossierApplications, "*.txt"))
            {
                var c = Outils.LireCles(f);
                if (!c.TryGetValue("nom", out var nom) || !c.TryGetValue("dossier", out var dossier)) continue;
                c.TryGetValue("exe", out var exe);
                var cible = new CibleFichiers("app-" + Path.GetFileNameWithoutExtension(f), nom, dossier, exe)
                {
                    Personnalisee = true,
                    MemeTaille = !c.TryGetValue("memetaille", out var mt) || mt != "non",
                    SousTitre = "ajoutée"
                };
                l.Add(cible);
            }
            return l;
        }

        public static string AjouterApplication(string exe)
        {
            string nom = null;
            try { nom = System.Diagnostics.FileVersionInfo.GetVersionInfo(exe).ProductName; } catch { }
            if (string.IsNullOrWhiteSpace(nom)) nom = Path.GetFileNameWithoutExtension(exe);
            nom = nom.Trim();
            Directory.CreateDirectory(Outils.DossierApplications);
            string id = Outils.NomSur(nom).Replace(' ', '-').ToLowerInvariant();
            string f = Path.Combine(Outils.DossierApplications, id + ".txt");
            for (int i = 2; File.Exists(f); i++) f = Path.Combine(Outils.DossierApplications, id + "-" + i + ".txt");
            File.WriteAllText(f, "# Application ajoutée dans « Packs de textures »" + Environment.NewLine +
                "nom=" + nom + Environment.NewLine + "exe=" + exe + Environment.NewLine +
                "dossier=" + Path.GetDirectoryName(exe) + Environment.NewLine + "memetaille=oui" + Environment.NewLine, Outils.Utf8);
            return "app-" + Path.GetFileNameWithoutExtension(f);
        }

        public static void RetirerApplication(Cible c)
        {
            if (!c.Personnalisee) return;
            string f = Path.Combine(Outils.DossierApplications, c.Id.Substring(4) + ".txt");
            if (File.Exists(f)) File.Delete(f);
        }
    }
}
