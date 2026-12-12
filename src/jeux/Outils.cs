using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PacksDeTextures
{
    /// <summary>Petits outils partagés : fichiers, empreintes, processus, tailles lisibles.</summary>
    public static class Outils
    {
        /// <summary>Dossier de l'application : celui du .exe. Les essais peuvent le remplacer.</summary>
        public static string Base = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');

        public static string DossierPacks => Path.Combine(Base, "packs");   // à côté des packs de fenêtres (dossiers avec pack.json)
        public static string DossierDonnees => Path.Combine(Base, "donnees");
        public static string DossierApplications => Path.Combine(Base, "applications");

        public static readonly Encoding Utf8 = new UTF8Encoding(false);

        public static string Sha1(byte[] d)
        {
            using (var h = SHA1.Create())
                return BitConverter.ToString(h.ComputeHash(d)).Replace("-", "").ToLowerInvariant();
        }

        public static string Sha1Fichier(string chemin)
        {
            if (!File.Exists(chemin)) return "";
            using (var h = SHA1.Create())
            using (var f = File.OpenRead(chemin))
                return BitConverter.ToString(h.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>Écrit un fichier (crée le dossier, enlève la lecture seule). Passe par un fichier temporaire : un
        /// fichier à moitié écrit ne remplace jamais l'original.</summary>
        public static void Ecrire(string chemin, byte[] d)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(chemin));
            string tmp = chemin + ".pdt-tmp";
            File.WriteAllBytes(tmp, d);
            if (File.Exists(chemin))
            {
                var a = File.GetAttributes(chemin);
                if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(chemin, a & ~FileAttributes.ReadOnly);
                File.Delete(chemin);
            }
            File.Move(tmp, chemin);
        }

        public static void Copier(string source, string dest)
        {
            Ecrire(dest, File.ReadAllBytes(source));
        }

        public static void Supprimer(string chemin)
        {
            if (!File.Exists(chemin)) return;
            var a = File.GetAttributes(chemin);
            if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(chemin, a & ~FileAttributes.ReadOnly);
            File.Delete(chemin);
        }

        /// <summary>Supprime les dossiers vides de <paramref name="dossier"/> (lui compris si demandé).</summary>
        public static void RetirerDossiersVides(string dossier, bool aussiLui)
        {
            if (!Directory.Exists(dossier)) return;
            foreach (var d in Directory.GetDirectories(dossier)) RetirerDossiersVides(d, true);
            if (aussiLui && !Directory.EnumerateFileSystemEntries(dossier).Any())
            {
                try { Directory.Delete(dossier); } catch { }
            }
        }

        public static void CopierDossier(string source, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (var f in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            {
                string rel = f.Substring(source.TrimEnd('\\').Length + 1);
                string cible = Path.Combine(dest, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(cible));
                File.Copy(f, cible, true);
            }
        }

        public static long TailleDossier(string dossier)
        {
            if (!Directory.Exists(dossier)) return 0;
            long t = 0;
            foreach (var f in Directory.EnumerateFiles(dossier, "*", SearchOption.AllDirectories))
            {
                try { t += new FileInfo(f).Length; } catch { }
            }
            return t;
        }

        /// <summary>Taille lisible en français : « 12 Ko », « 3,4 Mo ».</summary>
        public static string Taille(long o)
        {
            if (o < 1024) return o + " octets";
            if (o < 1024 * 1024) return (o / 1024.0).ToString("0") + " Ko";
            if (o < 1024L * 1024 * 1024) return (o / 1048576.0).ToString("0.0") + " Mo";
            return (o / 1073741824.0).ToString("0.00") + " Go";
        }

        /// <summary>Nom utilisable comme nom de fichier ou de dossier.</summary>
        public static string NomSur(string nom)
        {
            var sb = new StringBuilder();
            foreach (char c in nom ?? "")
                sb.Append(Path.GetInvalidFileNameChars().Contains(c) ? '_' : c);
            string r = sb.ToString().Trim().TrimEnd('.');
            return r.Length == 0 ? "application" : r;
        }

        /// <summary>Chemin relatif avec des « / », comme dans un zip.</summary>
        public static string Rel(string racine, string chemin)
        {
            return chemin.Substring(racine.TrimEnd('\\', '/').Length + 1).Replace('\\', '/');
        }

        public static string VersWindows(string rel) => rel.Replace('/', '\\');

        /// <summary>Vrai si un processus de ce nom (sans .exe) tourne.</summary>
        public static bool ProcessusOuvert(IEnumerable<string> noms)
        {
            foreach (var n in noms)
            {
                if (string.IsNullOrEmpty(n)) continue;
                try
                {
                    var p = Process.GetProcessesByName(n);
                    bool ouvert = p.Length > 0;
                    foreach (var x in p) x.Dispose();
                    if (ouvert) return true;
                }
                catch { }
            }
            return false;
        }

        /// <summary>Vrai si on peut écrire dans le dossier (sinon il faudra les droits d'administrateur).</summary>
        public static bool PeutEcrire(string dossier)
        {
            try
            {
                string f = Path.Combine(dossier, ".pdt-essai-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                File.WriteAllText(f, "x");
                File.Delete(f);
                return true;
            }
            catch { return false; }
        }

        /// <summary>Lit un petit fichier « clé=valeur » (une par ligne, # = commentaire).</summary>
        public static Dictionary<string, string> LireCles(string chemin)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(chemin)) return d;
            foreach (var l in File.ReadAllLines(chemin, Utf8))
            {
                string t = l.Trim();
                if (t.Length == 0 || t.StartsWith("#")) continue;
                int i = t.IndexOf('=');
                if (i <= 0) continue;
                d[t.Substring(0, i).Trim()] = t.Substring(i + 1).Trim();
            }
            return d;
        }

        public static void Journal(string message)
        {
            try
            {
                Directory.CreateDirectory(DossierDonnees);
                File.AppendAllText(Path.Combine(DossierDonnees, "journal.txt"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + message + Environment.NewLine, Utf8);
            }
            catch { }
        }
    }
}
