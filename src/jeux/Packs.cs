using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;

namespace PacksDeTextures
{
    /// <summary>Un pack de textures : un dossier ou un fichier .zip, avec son icône (pack.png) et sa description
    /// (pack.txt, ou pack.mcmeta pour Minecraft).</summary>
    public sealed class Pack
    {
        public string Nom = "";          // nom affiché (sans .zip)
        public string Fichier = "";      // nom du dossier ou du fichier dans le dossier des packs (avec .zip)
        public string Chemin = "";       // chemin complet
        public bool EstZip;
        public string Description = "";
        public BitmapSource Icone;
        public string Origine = "app";   // « app » = dossier des packs de l'application, « jeu » = déjà dans l'application visée
        public bool AussiDansLeJeu;      // présent dans les deux dossiers
        public long Taille;
        public DateTime Date;
        public int FormatMinecraft = -1; // pack_format de pack.mcmeta (-1 = pas un pack Minecraft)
        public int NombreFichiers;       // fichiers du pack (sans pack.png / pack.txt / pack.mcmeta)

        public override string ToString() => Nom;
    }

    /// <summary>Lecture des fichiers d'un pack, qu'il soit un dossier ou un .zip. Si le pack contient un seul
    /// dossier qui a lui-même pack.png / pack.txt / pack.mcmeta (zip refait à la main), ce dossier sert de racine.</summary>
    public sealed class ContenuPack : IDisposable
    {
        static readonly string[] Meta = { "pack.png", "pack.txt", "pack.mcmeta", "pack.json" };

        readonly ZipArchive _zip;
        readonly string _dossier;
        readonly string _prefixe = ""; // dans le zip, avec « / » final
        readonly Dictionary<string, ZipArchiveEntry> _entrees = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);

        public ContenuPack(string chemin)
        {
            if (Directory.Exists(chemin))
            {
                _dossier = chemin;
                if (!Meta.Any(m => File.Exists(Path.Combine(chemin, m))) && Directory.GetFiles(chemin).Length == 0)
                {
                    var sous = Directory.GetDirectories(chemin);
                    if (sous.Length == 1 && Meta.Any(m => File.Exists(Path.Combine(sous[0], m)))) _dossier = sous[0];
                }
                return;
            }
            _zip = ZipFile.OpenRead(chemin);
            var noms = _zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).Select(e => e.FullName.Replace('\\', '/')).ToList();
            if (!noms.Any(n => Meta.Contains(n.ToLowerInvariant())))
            {
                var tetes = noms.Select(n => n.Contains('/') ? n.Substring(0, n.IndexOf('/') + 1) : "").Distinct().ToList();
                if (tetes.Count == 1 && tetes[0].Length > 0 && noms.Any(n => Meta.Contains(n.Substring(tetes[0].Length).ToLowerInvariant())))
                    _prefixe = tetes[0];
            }
            foreach (var e in _zip.Entries)
            {
                if (string.IsNullOrEmpty(e.Name)) continue;
                string n = e.FullName.Replace('\\', '/');
                if (!n.StartsWith(_prefixe, StringComparison.OrdinalIgnoreCase)) continue;
                _entrees[n.Substring(_prefixe.Length)] = e;
            }
        }

        public string Racine => _dossier;

        /// <summary>Tous les fichiers du pack (chemins relatifs avec « / »), sans pack.png / pack.txt / pack.mcmeta.</summary>
        public IEnumerable<string> Fichiers(bool avecMeta = false)
        {
            IEnumerable<string> tous = _zip != null
                ? _entrees.Keys
                : Directory.EnumerateFiles(_dossier, "*", SearchOption.AllDirectories).Select(f => Outils.Rel(_dossier, f));
            foreach (var r in tous)
            {
                if (!avecMeta && EstMeta(r)) continue;
                yield return r;
            }
        }

        public static bool EstMeta(string rel)
        {
            string n = rel.ToLowerInvariant();
            if (Meta.Contains(n)) return true;
            if (!n.Contains('/') && (n.StartsWith("lisezmoi") || n.StartsWith("readme") || n.EndsWith(".md"))) return true;
            return false;
        }

        public bool Existe(string rel)
        {
            if (_zip != null) return _entrees.ContainsKey(rel);
            return File.Exists(Path.Combine(_dossier, Outils.VersWindows(rel)));
        }

        public byte[] Lire(string rel)
        {
            if (_zip != null)
            {
                if (!_entrees.TryGetValue(rel, out var e)) return null;
                using (var s = e.Open())
                using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
            }
            string f = Path.Combine(_dossier, Outils.VersWindows(rel));
            return File.Exists(f) ? File.ReadAllBytes(f) : null;
        }

        public void Dispose() { _zip?.Dispose(); }
    }

    public static class LecteurDePacks
    {
        /// <summary>Les packs d'un dossier : sous-dossiers (sauf ceux qui commencent par « _ » ou « . ») et .zip.</summary>
        public static List<Pack> Lister(string dossier, string origine)
        {
            var l = new List<Pack>();
            if (!Directory.Exists(dossier)) return l;
            foreach (var d in Directory.GetDirectories(dossier))
            {
                string n = Path.GetFileName(d);
                if (n.StartsWith("_") || n.StartsWith(".")) continue;
                var p = Lire(d, origine);
                if (p != null) l.Add(p);
            }
            foreach (var z in Directory.GetFiles(dossier, "*.zip"))
            {
                var p = Lire(z, origine);
                if (p != null) l.Add(p);
            }
            return l.OrderBy(p => p.Nom, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        public static Pack Lire(string chemin, string origine)
        {
            var p = new Pack { Chemin = chemin, Origine = origine, Fichier = Path.GetFileName(chemin) };
            p.EstZip = File.Exists(chemin);
            p.Nom = p.EstZip ? Path.GetFileNameWithoutExtension(chemin) : p.Fichier;
            try
            {
                if (p.EstZip) { var fi = new FileInfo(chemin); p.Taille = fi.Length; p.Date = fi.LastWriteTime; }
                else { p.Date = Directory.GetLastWriteTime(chemin); }
                using (var c = new ContenuPack(chemin))
                {
                    p.NombreFichiers = c.Fichiers().Count();
                    var icone = c.Lire("pack.png");
                    if (icone != null) p.Icone = Images.Charger(icone, "pack.png", 128);
                    var txt = c.Lire("pack.txt");
                    if (txt != null) p.Description = PremieresLignes(Decoder(txt), 3);
                    var meta = c.Lire("pack.mcmeta");
                    if (meta != null)
                    {
                        LireMcmeta(Decoder(meta), out string desc, out int format);
                        if (string.IsNullOrWhiteSpace(p.Description)) p.Description = desc;
                        p.FormatMinecraft = format;
                    }
                }
            }
            catch (Exception e)
            {
                p.Description = "Pack illisible : " + e.Message;
            }
            return p;
        }

        static string Decoder(byte[] d)
        {
            // UTF-8 (avec ou sans BOM), sinon Windows-1252
            try { return new UTF8Encoding(false, true).GetString(d).TrimStart('﻿'); }
            catch { return Encoding.GetEncoding(1252).GetString(d); }
        }

        static string PremieresLignes(string t, int n)
        {
            var lignes = t.Replace("\r", "").Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0 && !x.StartsWith("#")).Take(n);
            return string.Join(" ", lignes);
        }

        /// <summary>Description et pack_format d'un pack.mcmeta (description en texte ou en composants JSON).</summary>
        public static void LireMcmeta(string json, out string description, out int format)
        {
            description = ""; format = -1;
            try
            {
                var racine = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
                if (racine == null || !racine.TryGetValue("pack", out var po)) return;
                var pack = po as Dictionary<string, object>;
                if (pack == null) return;
                if (pack.TryGetValue("pack_format", out var f) && f != null) format = Convert.ToInt32(f);
                else if (pack.TryGetValue("min_format", out var mf) && mf != null)
                    format = mf is int || mf is decimal || mf is double ? Convert.ToInt32(mf) : (mf is object[] a && a.Length > 0 ? Convert.ToInt32(a[0]) : -1);
                if (pack.TryGetValue("description", out var d)) description = TexteMinecraft(d);
                description = Regex.Replace(description, "§.", "").Trim();
            }
            catch { }
        }

        static string TexteMinecraft(object o)
        {
            if (o == null) return "";
            if (o is string s) return s;
            if (o is Dictionary<string, object> d)
            {
                string t = d.TryGetValue("text", out var x) ? TexteMinecraft(x) : (d.TryGetValue("translate", out var tr) ? TexteMinecraft(tr) : "");
                if (d.TryGetValue("extra", out var ex)) t += TexteMinecraft(ex);
                return t;
            }
            if (o is IEnumerable e) { var sb = new StringBuilder(); foreach (var i in e) sb.Append(TexteMinecraft(i)); return sb.ToString(); }
            return o.ToString();
        }

        /// <summary>Copie un pack (dossier ou zip) dans un dossier de packs ; renvoie le chemin obtenu.</summary>
        public static string Importer(string source, string dossierPacks)
        {
            Directory.CreateDirectory(dossierPacks);
            string dest = Path.Combine(dossierPacks, Path.GetFileName(source.TrimEnd('\\', '/')));
            if (string.Equals(Path.GetFullPath(source).TrimEnd('\\'), Path.GetFullPath(dest).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return dest;
            if (Directory.Exists(source))
            {
                if (Directory.Exists(dest)) Directory.Delete(dest, true);
                Outils.CopierDossier(source, dest);
            }
            else File.Copy(source, dest, true);
            return dest;
        }
    }
}
