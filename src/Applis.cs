using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FenetresTexturees
{
    // Une application à habiller (une carte en haut de la fenêtre)
    public class Appli
    {
        public string Id, Nom, Aumid, Exe;
        public List<string> Packs = new List<string>();
        public BitmapSource Icone;

        public string SourceIcone => !string.IsNullOrEmpty(Aumid) ? "shell:AppsFolder\\" + Aumid : Exe;

        internal IntPtr Fenetre;   // essais : seulement cette fenêtre-là

        public bool Correspond(InfoFenetre f)
        {
            if (f == null) return false;
            if (Fenetre != IntPtr.Zero) return f.Hwnd == Fenetre;
            if (!string.IsNullOrEmpty(Aumid)) return string.Equals(f.Aumid, Aumid, StringComparison.OrdinalIgnoreCase)
                                                  || string.Equals(f.AumidProc, Aumid, StringComparison.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(Exe) && !string.IsNullOrEmpty(f.Exe))
                return Exe.Contains("\\") ? string.Equals(f.Exe, Exe, StringComparison.OrdinalIgnoreCase)
                                          : string.Equals(Path.GetFileName(f.Exe), Exe, StringComparison.OrdinalIgnoreCase);
            return false;
        }

        public Appli Copie() => new Appli { Id = Id, Nom = Nom, Aumid = Aumid, Exe = Exe, Packs = new List<string>(Packs), Icone = Icone, Fenetre = Fenetre };
    }

    public class InfoFenetre
    {
        public IntPtr Hwnd; public uint Pid; public string Aumid, AumidProc, Exe, Titre, Classe;
        public string NomExe => Exe == null ? "?" : Path.GetFileName(Exe);
    }

    // ---------- Les fenêtres ouvertes
    public static class Fenetres
    {
        static readonly Dictionary<IntPtr, InfoFenetre> cache = new Dictionary<IntPtr, InfoFenetre>();
        static readonly object verrou = new object();
        static readonly uint monPid = (uint)Process.GetCurrentProcess().Id;

        public static List<InfoFenetre> Principales()
        {
            var r = new List<InfoFenetre>();
            Natif.EnumWindows((h, l) => { if (EstPrincipale(h)) { var i = Info(h); if (i != null) r.Add(i); } return true; }, IntPtr.Zero);
            lock (verrou) foreach (var k in cache.Keys.Where(k => !Natif.IsWindow(k)).ToList()) cache.Remove(k);
            return r;
        }

        public static bool EstPrincipale(IntPtr h)
        {
            if (!Natif.IsWindowVisible(h) || Natif.GetWindow(h, 4 /* propriétaire */) != IntPtr.Zero) return false;
            if ((Natif.LireStyle(h, Natif.GWL_EXSTYLE) & Natif.WS_EX_TOOLWINDOW) != 0) return false;
            if ((Natif.LireStyle(h, Natif.GWL_STYLE) & Natif.WS_CHILD) != 0) return false;
            if (Masquee(h)) return false;
            if (!Natif.IsIconic(h) && (!Natif.GetWindowRect(h, out var r) || r.Largeur < 160 || r.Hauteur < 120)) return false;
            Natif.GetWindowThreadProcessId(h, out uint pid);
            return pid != monPid;
        }

        public static InfoFenetre Info(IntPtr h)
        {
            InfoFenetre i;
            lock (verrou) cache.TryGetValue(h, out i);
            if (i == null)
            {
                Natif.GetWindowThreadProcessId(h, out uint pid);
                if (pid == 0) return null;
                var cl = new StringBuilder(256);
                Natif.GetClassName(h, cl, 256);
                i = new InfoFenetre { Hwnd = h, Pid = pid, Classe = cl.ToString(), Exe = ExeProcessus(pid) };
                i.AumidProc = AumidProcessus(pid);
                i.Aumid = AumidFenetre(h) ?? i.AumidProc;
                lock (verrou) cache[h] = i;
            }
            var t = new StringBuilder(512);
            Natif.GetWindowText(h, t, 512);
            i.Titre = t.ToString();
            return i;
        }

        public static string AumidFenetre(IntPtr h)
        {
            var iid = typeof(Natif.IPropertyStore).GUID;
            try
            {
                if (Natif.SHGetPropertyStoreForWindow(h, ref iid, out var ps) != 0 || ps == null) return null;
                try
                {
                    var k = new Natif.PROPERTYKEY { fmtid = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), pid = 5 };
                    if (ps.GetValue(ref k, out var pv) != 0) return null;
                    try { return pv.vt == 31 && pv.p != IntPtr.Zero ? Marshal.PtrToStringUni(pv.p) : null; }
                    finally { Natif.PropVariantClear(ref pv); }
                }
                finally { Marshal.ReleaseComObject(ps); }
            }
            catch { return null; }
        }

        public static string AumidProcessus(uint pid)
        {
            var h = Natif.OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;
            try { int n = 512; var sb = new StringBuilder(n); return Natif.GetApplicationUserModelId(h, ref n, sb) == 0 ? sb.ToString() : null; }
            finally { Natif.CloseHandle(h); }
        }

        public static string ExeProcessus(uint pid)
        {
            var h = Natif.OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;
            try { int n = 1024; var sb = new StringBuilder(n); return Natif.QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString() : null; }
            finally { Natif.CloseHandle(h); }
        }

        // Le rectangle vraiment visible (sans les bords invisibles qui servent à redimensionner)
        public static bool Bords(IntPtr h, out Natif.RECT r)
        {
            if (Natif.DwmGetWindowAttribute(h, 9, out r, Marshal.SizeOf(typeof(Natif.RECT))) == 0 && !r.Vide) return true;
            return Natif.GetWindowRect(h, out r) && !r.Vide;
        }

        public static bool Masquee(IntPtr h) => Natif.DwmGetWindowAttribute(h, 14, out int v, 4) == 0 && v != 0;

        public static Natif.RECT EcranDe(IntPtr h)
        {
            var mi = new Natif.MONITORINFO { cbSize = Marshal.SizeOf(typeof(Natif.MONITORINFO)) };
            Natif.GetMonitorInfo(Natif.MonitorFromWindow(h, 2), ref mi);
            return mi.rcMonitor;
        }

        public static IntPtr Trouver(Appli a)
        {
            var f = Principales().Where(a.Correspond).OrderBy(x => Natif.IsIconic(x.Hwnd) ? 1 : 0).FirstOrDefault();
            return f == null ? IntPtr.Zero : f.Hwnd;
        }
    }

    // ---------- Les applications installées (comme le menu Démarrer)
    public class AppliInstallee { public string Nom, Id; }

    public static class Catalogue
    {
        public static readonly string[] Connues = { "YouTube", "WhatsApp", "Discord", "Spotify", "Netflix", "TikTok", "Instagram",
            "Messenger", "Snapchat", "ChatGPT", "Deezer", "Telegram", "Twitch", "Microsoft Teams", "Prime Video", "Disney+" };

        public static List<AppliInstallee> Lister()
        {
            var r = new List<AppliInstallee>();
            try
            {
                dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
                dynamic dossier = shell.NameSpace("shell:AppsFolder");
                foreach (dynamic it in dossier.Items())
                {
                    string nom = it.Name, id = it.Path;
                    if (!string.IsNullOrEmpty(nom) && !string.IsNullOrEmpty(id) && !nom.StartsWith("Désinstaller") && !nom.StartsWith("Uninstall"))
                        r.Add(new AppliInstallee { Nom = NomPropre(nom, id), Id = id });
                }
            }
            catch (Exception e) { Outils.Journal("Liste des applis impossible : " + e.Message); }
            return r.GroupBy(a => a.Id).Select(g => g.First()).OrderBy(a => a.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static Appli VersAppli(AppliInstallee a)
        {
            var ap = new Appli { Nom = a.Nom, Id = Outils.Slug(a.Nom) };
            string id = DossierConnu(a.Id);
            if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && id.Contains("\\")) ap.Exe = id; else ap.Aumid = a.Id;
            return ap;
        }

        public static Appli VersAppli(InfoFenetre f)
        {
            string nom = !string.IsNullOrWhiteSpace(f.Titre) && f.Titre.Length <= 40 ? f.Titre : Path.GetFileNameWithoutExtension(f.NomExe);
            nom = NomPropre(NomPropre(nom, f.Aumid), f.AumidProc);
            var ap = new Appli { Nom = nom, Id = Outils.Slug(nom) };
            if (!string.IsNullOrEmpty(f.Aumid)) ap.Aumid = f.Aumid; else ap.Exe = f.Exe;
            return ap;
        }

        // Windows appelle « ChatGPT » la nouvelle appli d'OpenAI qui est en fait Codex (paquet OpenAI.Codex)
        // et « ChatGPT Classic » le ChatGPT habituel (paquet OpenAI.ChatGPT-Desktop)
        const string PaquetCodex = "OpenAI.Codex_", PaquetChatGPT = "OpenAI.ChatGPT-Desktop_";

        public static string NomPropre(string nom, string aumid)
        {
            if (string.IsNullOrEmpty(aumid)) return nom;
            if (aumid.StartsWith(PaquetCodex, StringComparison.OrdinalIgnoreCase)) return "Codex";
            if (aumid.StartsWith(PaquetChatGPT, StringComparison.OrdinalIgnoreCase)) return "ChatGPT";
            return nom;
        }

        // anciens réglages : la carte « ChatGPT » visait Codex ; elle devient « Codex » et une vraie carte ChatGPT arrive
        public static bool CorrigerOpenAI(Reglages r)
        {
            int i = r.Applis.FindIndex(a => a.Nom == "ChatGPT" && a.Aumid != null && a.Aumid.StartsWith(PaquetCodex, StringComparison.OrdinalIgnoreCase));
            if (i < 0) return false;
            r.Applis[i].Nom = "Codex"; r.Applis[i].Id = "codex";
            if (!r.Applis.Any(a => a.Aumid != null && a.Aumid.StartsWith(PaquetChatGPT, StringComparison.OrdinalIgnoreCase)))
            {
                var vrai = Lister().FirstOrDefault(x => x.Id.StartsWith(PaquetChatGPT, StringComparison.OrdinalIgnoreCase));
                if (vrai != null) r.Applis.Insert(i, new Appli { Id = "chatgpt", Nom = "ChatGPT", Aumid = vrai.Id });
            }
            Outils.Journal("Carte « ChatGPT » corrigée : c'était Codex");
            return true;
        }

        static string DossierConnu(string id)
        {
            int f = id.IndexOf('}');
            if (!id.StartsWith("{") || f < 0) return id;
            try
            {
                var g = new Guid(id.Substring(0, f + 1));
                if (Natif.SHGetKnownFolderPath(ref g, 0, IntPtr.Zero, out var p) != 0) return id;
                string d = Marshal.PtrToStringUni(p);
                Marshal.FreeCoTaskMem(p);
                return d + id.Substring(f + 1);
            }
            catch { return id; }
        }

        public static BitmapSource Icone(string source, int taille)
        {
            if (string.IsNullOrEmpty(source)) return null;
            try
            {
                var iid = typeof(Natif.IShellItemImageFactory).GUID;
                if (Natif.SHCreateItemFromParsingName(source, IntPtr.Zero, ref iid, out var fab) != 0 || fab == null) return null;
                try
                {
                    if (fab.GetImage(new Natif.SIZE { cx = taille, cy = taille }, 0x4 /* icône seulement */, out var hb) != 0 || hb == IntPtr.Zero) return null;
                    return DepuisHBitmap(hb);
                }
                finally { Marshal.ReleaseComObject(fab); }
            }
            catch { return null; }
        }

        static BitmapSource DepuisHBitmap(IntPtr hb)
        {
            try
            {
                Natif.GetObject(hb, Marshal.SizeOf(typeof(Natif.BITMAP)), out var bm);
                int l = bm.bmWidth, h = Math.Abs(bm.bmHeight);
                if (l <= 0 || h <= 0) return null;
                var bi = new Natif.BITMAPINFOHEADER { biSize = 40, biWidth = l, biHeight = -h, biPlanes = 1, biBitCount = 32 };
                var px = new byte[l * h * 4];
                var dc = Natif.GetDC(IntPtr.Zero);
                Natif.GetDIBits(dc, hb, 0, (uint)h, px, ref bi, 0);
                Natif.ReleaseDC(IntPtr.Zero, dc);
                bool alpha = false, premult = true;
                for (int i = 0; i < px.Length; i += 4)
                {
                    byte a = px[i + 3];
                    if (a != 0) alpha = true;
                    if (px[i] > a || px[i + 1] > a || px[i + 2] > a) premult = false;
                }
                if (!alpha) for (int i = 3; i < px.Length; i += 4) px[i] = 255;
                var b = BitmapSource.Create(l, h, 96, 96, alpha && premult ? PixelFormats.Pbgra32 : PixelFormats.Bgra32, null, px, l * 4);
                b.Freeze();
                return b;
            }
            finally { Natif.DeleteObject(hb); }
        }
    }

    // ---------- Réglages enregistrés dans donnees\reglages.json
    public class Reglages
    {
        public List<Appli> Applis = new List<Appli>();
        public bool Pause, CacherPleinEcran = true, Animations = true, Initialise;

        public static string Fichier => Path.Combine(Outils.DossierDonnees, "reglages.json");

        public static Reglages Charger()
        {
            var r = new Reglages();
            try
            {
                if (!File.Exists(Fichier)) return r;
                var j = Outils.LireJson(Fichier) as IDictionary<string, object>;
                r.Pause = Outils.Oui(j, "pause", false);
                r.CacherPleinEcran = Outils.Oui(j, "cacherPleinEcran", true);
                r.Animations = Outils.Oui(j, "animations", true);
                r.Initialise = Outils.Oui(j, "initialise", false);
                foreach (var o in Outils.Liste(j, "applis").OfType<IDictionary<string, object>>())
                {
                    var a = new Appli
                    {
                        Id = Outils.Texte(o, "id"), Nom = Outils.Texte(o, "nom"), Aumid = Outils.Texte(o, "aumid"), Exe = Outils.Texte(o, "exe"),
                        Packs = Outils.Liste(o, "packs").Select(x => Convert.ToString(x)).ToList()
                    };
                    if (!string.IsNullOrEmpty(a.Id) && !string.IsNullOrEmpty(a.Nom)) r.Applis.Add(a);
                }
                if (Catalogue.CorrigerOpenAI(r)) r.Sauver();
            }
            catch (Exception e) { Outils.Journal("Réglages illisibles : " + e.Message); }
            return r;
        }

        public void Sauver()
        {
            var d = new Dictionary<string, object>
            {
                ["pause"] = Pause, ["cacherPleinEcran"] = CacherPleinEcran, ["animations"] = Animations, ["initialise"] = Initialise,
                ["applis"] = Applis.Select(a => new Dictionary<string, object>
                {
                    ["id"] = a.Id, ["nom"] = a.Nom, ["aumid"] = a.Aumid, ["exe"] = a.Exe, ["packs"] = a.Packs.ToArray()
                }).ToArray()
            };
            File.WriteAllText(Fichier, Outils.EcrireJson(d), Outils.Utf8);
        }

        public Reglages Copie() => new Reglages
        {
            Pause = Pause, CacherPleinEcran = CacherPleinEcran, Animations = Animations, Initialise = Initialise,
            Applis = Applis.Select(a => a.Copie()).ToList()
        };
    }
}
