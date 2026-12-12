using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FenetresTexturees
{
    public static class Outils
    {
        public static readonly Encoding Utf8 = new UTF8Encoding(false);
        public static string DossierApp => AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
        public static string DossierPacks { get { var d = Path.Combine(DossierApp, "packs"); Directory.CreateDirectory(d); return d; } }
        public static string DossierDonnees { get { var d = Path.Combine(DossierApp, "donnees"); Directory.CreateDirectory(d); return d; } }
        static readonly object verrou = new object();

        public static void Journal(string texte)
        {
            try { lock (verrou) File.AppendAllText(Path.Combine(DossierDonnees, "journal.txt"), DateTime.Now.ToString("dd/MM HH:mm:ss ") + texte + "\r\n", Utf8); }
            catch { }
        }

        // ---------- JSON (lecture souple : les packs sont écrits à la main)
        public static object LireJson(string chemin) => new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject(File.ReadAllText(chemin, Utf8));

        public static string EcrireJson(object o)
        {
            string brut = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(o);
            var sb = new StringBuilder();
            int niveau = 0; bool chaine = false;
            for (int i = 0; i < brut.Length; i++)
            {
                char c = brut[i];
                if (chaine) { sb.Append(c); if (c == '\\') { sb.Append(brut[++i]); } else if (c == '"') chaine = false; continue; }
                switch (c)
                {
                    case '"': chaine = true; sb.Append(c); break;
                    case '{': case '[': niveau++; sb.Append(c).Append("\r\n").Append(' ', niveau * 2); break;
                    case '}': case ']': niveau--; sb.Append("\r\n").Append(' ', niveau * 2).Append(c); break;
                    case ',': sb.Append(c).Append("\r\n").Append(' ', niveau * 2); break;
                    case ':': sb.Append(": "); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }

        public static IDictionary<string, object> Objet(IDictionary<string, object> d, string cle) => Valeur(d, cle) as IDictionary<string, object>;
        public static object Valeur(IDictionary<string, object> d, string cle) => d != null && d.TryGetValue(cle, out var v) ? v : null;
        public static string Texte(IDictionary<string, object> d, string cle, string defaut = null) => Valeur(d, cle) is string s ? s : defaut;
        public static bool Oui(IDictionary<string, object> d, string cle, bool defaut) => Valeur(d, cle) is bool b ? b : defaut;

        public static double Nombre(IDictionary<string, object> d, string cle, double defaut)
        {
            var v = Valeur(d, cle);
            if (v == null || v is bool) return defaut;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch { return defaut; }
        }

        public static IList<object> Liste(IDictionary<string, object> d, string cle)
        {
            var v = Valeur(d, cle);
            if (v == null) return new object[0];
            if (v is string) return new object[] { v };
            if (v is IEnumerable e && !(v is IDictionary<string, object>)) { var r = new List<object>(); foreach (var x in e) r.Add(x); return r; }
            return new object[] { v };
        }

        // "taille": [10, 26] ou "taille": 18
        public static void Intervalle(IDictionary<string, object> d, string cle, ref double min, ref double max)
        {
            var l = Liste(d, cle);
            try
            {
                if (l.Count >= 2) { min = Convert.ToDouble(l[0], CultureInfo.InvariantCulture); max = Convert.ToDouble(l[1], CultureInfo.InvariantCulture); }
                else if (l.Count == 1) { min = max = Convert.ToDouble(l[0], CultureInfo.InvariantCulture); }
            }
            catch { }
            if (max < min) { var t = min; min = max; max = t; }
        }

        public static Color Couleur(string texte, Color defaut)
        {
            if (string.IsNullOrWhiteSpace(texte)) return defaut;
            try { return (Color)ColorConverter.ConvertFromString(texte.Trim()); } catch { return defaut; }
        }

        // ---------- images
        public static BitmapSource ChargerImage(string chemin)
        {
            using (var f = new FileStream(chemin, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var b = new BitmapImage();
                b.BeginInit();
                b.CacheOption = BitmapCacheOption.OnLoad;
                b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                b.StreamSource = f;
                b.EndInit();
                b.Freeze();
                return EnPbgra(b);
            }
        }

        public static BitmapSource EnPbgra(BitmapSource b)
        {
            if (b.Format == PixelFormats.Pbgra32 && Math.Abs(b.DpiX - 96) < 0.5) return b;
            var conv = new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0);
            var px = new byte[conv.PixelWidth * conv.PixelHeight * 4];
            conv.CopyPixels(px, conv.PixelWidth * 4, 0);
            var r = BitmapSource.Create(conv.PixelWidth, conv.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, px, conv.PixelWidth * 4);
            r.Freeze();
            return r;
        }

        // Réduit une image en haute qualité (les décorations sont dessinées plus petites que les images de l'IA)
        public static BitmapSource Reduire(BitmapSource b, double largeurMax, double hauteurMax)
        {
            if (b == null) return null;
            double f = Math.Min(largeurMax / b.PixelWidth, hauteurMax / b.PixelHeight);
            if (f >= 0.95) return b;
            int l = Math.Max(1, (int)Math.Round(b.PixelWidth * f)), h = Math.Max(1, (int)Math.Round(b.PixelHeight * f));
            var dv = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
            using (var dc = dv.RenderOpen()) dc.DrawImage(b, new Rect(0, 0, l, h));
            var rtb = new RenderTargetBitmap(l, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        public static byte[] Pixels(BitmapSource b, out int l, out int h)
        {
            var s = b.Format == PixelFormats.Bgra32 ? b : new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
            l = s.PixelWidth; h = s.PixelHeight;
            var px = new byte[l * h * 4];
            s.CopyPixels(px, l * 4, 0);
            return px;
        }

        public static BitmapSource DepuisPixels(byte[] px, int l, int h)
        {
            var b = BitmapSource.Create(l, h, 96, 96, PixelFormats.Bgra32, null, px, l * 4);
            b.Freeze();
            return b;
        }

        public static void EnregistrerPng(BitmapSource b, string chemin)
        {
            var d = Path.GetDirectoryName(Path.GetFullPath(chemin));
            Directory.CreateDirectory(d);
            var e = new PngBitmapEncoder();
            e.Frames.Add(BitmapFrame.Create(b));
            using (var f = File.Create(chemin)) e.Save(f);
        }

        // Petite lueur ronde dessinée par le programme ("lueur:#FFD700" dans un pack)
        public static BitmapSource Lueur(Color c)
        {
            const int t = 64;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var g = new RadialGradientBrush();
                g.GradientStops.Add(new GradientStop(Color.FromArgb(255, 255, 255, 255), 0));
                g.GradientStops.Add(new GradientStop(Color.FromArgb(240, c.R, c.G, c.B), 0.18));
                g.GradientStops.Add(new GradientStop(Color.FromArgb(90, c.R, c.G, c.B), 0.45));
                g.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 1));
                dc.DrawEllipse(g, null, new Point(t / 2.0, t / 2.0), t / 2.0, t / 2.0);
            }
            var rtb = new RenderTargetBitmap(t, t, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        public static string Slug(string nom)
        {
            var sb = new StringBuilder();
            foreach (char c in nom.Normalize(NormalizationForm.FormD))
            {
                var cat = CharUnicodeInfo.GetUnicodeCategory(c);
                if (cat == UnicodeCategory.NonSpacingMark) continue;
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
                else if (sb.Length > 0 && sb[sb.Length - 1] != '-') sb.Append('-');
            }
            return sb.ToString().Trim('-');
        }
    }
}
