using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace PacksDeTextures
{
    /// <summary>Image en mémoire : pixels BGRA (alpha droit, non prémultiplié), ligne par ligne depuis le haut.</summary>
    public sealed class Bgra
    {
        public readonly int L, H;
        public readonly byte[] P;

        public Bgra(int l, int h) { L = l; H = h; P = new byte[l * h * 4]; }
        public Bgra(int l, int h, byte[] p) { L = l; H = h; P = p; }

        public bool AUneTransparence()
        {
            for (int i = 3; i < P.Length; i += 4) if (P[i] < 250) return true;
            return false;
        }

        /// <summary>Redimensionne : moyenne de surface pour réduire (pas de crénelage), bilinéaire pour agrandir. Les
        /// couleurs sont moyennées en alpha prémultiplié, pour que le fond transparent ne déborde pas en halo.</summary>
        public Bgra Redimensionner(int l, int h)
        {
            if (l == L && h == H) return this;
            var r = new Bgra(l, h);
            double sx = (double)L / l, sy = (double)H / h;
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < l; x++)
                {
                    double b = 0, g = 0, rr = 0, a = 0, poids = 0;
                    if (sx >= 1 && sy >= 1)
                    {
                        double x0 = x * sx, x1 = (x + 1) * sx, y0 = y * sy, y1 = (y + 1) * sy;
                        for (int yy = (int)y0; yy < Math.Min(H, (int)Math.Ceiling(y1)); yy++)
                        {
                            double wy = Math.Min(y1, yy + 1) - Math.Max(y0, yy);
                            if (wy <= 0) continue;
                            for (int xx = (int)x0; xx < Math.Min(L, (int)Math.Ceiling(x1)); xx++)
                            {
                                double wx = Math.Min(x1, xx + 1) - Math.Max(x0, xx);
                                if (wx <= 0) continue;
                                double w = wx * wy;
                                int i = (yy * L + xx) * 4;
                                double al = P[i + 3] / 255.0;
                                b += P[i] * al * w; g += P[i + 1] * al * w; rr += P[i + 2] * al * w; a += al * w; poids += w;
                            }
                        }
                    }
                    else
                    {
                        // bilinéaire (agrandissement, ou mélange agrandir/réduire)
                        double fx = (x + 0.5) * sx - 0.5, fy = (y + 0.5) * sy - 0.5;
                        int ix = (int)Math.Floor(fx), iy = (int)Math.Floor(fy);
                        double tx = fx - ix, ty = fy - iy;
                        for (int k = 0; k < 4; k++)
                        {
                            int xx = Math.Max(0, Math.Min(L - 1, ix + (k & 1)));
                            int yy = Math.Max(0, Math.Min(H - 1, iy + (k >> 1)));
                            double w = ((k & 1) == 1 ? tx : 1 - tx) * ((k >> 1) == 1 ? ty : 1 - ty);
                            int i = (yy * L + xx) * 4;
                            double al = P[i + 3] / 255.0;
                            b += P[i] * al * w; g += P[i + 1] * al * w; rr += P[i + 2] * al * w; a += al * w; poids += w;
                        }
                    }
                    int o = (y * l + x) * 4;
                    if (poids <= 0 || a <= 1e-6) { r.P[o] = r.P[o + 1] = r.P[o + 2] = r.P[o + 3] = 0; continue; }
                    r.P[o] = Octet(b / a); r.P[o + 1] = Octet(g / a); r.P[o + 2] = Octet(rr / a); r.P[o + 3] = Octet(a / poids * 255);
                }
            }
            return r;
        }

        /// <summary>Pose l'image sur un fond uni (pour les formats sans transparence, comme le JPEG).</summary>
        public Bgra SurFond(byte b, byte g, byte r)
        {
            var o = new Bgra(L, H);
            for (int i = 0; i < P.Length; i += 4)
            {
                int a = P[i + 3];
                o.P[i] = (byte)((P[i] * a + b * (255 - a)) / 255);
                o.P[i + 1] = (byte)((P[i + 1] * a + g * (255 - a)) / 255);
                o.P[i + 2] = (byte)((P[i + 2] * a + r * (255 - a)) / 255);
                o.P[i + 3] = 255;
            }
            return o;
        }

        public static byte Octet(double v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : (int)(v + 0.5));

        public BitmapSource VersWpf()
        {
            var s = BitmapSource.Create(L, H, 96, 96, PixelFormats.Bgra32, null, P, L * 4);
            s.Freeze();
            return s;
        }

        public static Bgra DepuisWpf(BitmapSource s)
        {
            if (s.Format != PixelFormats.Bgra32) s = new FormatConvertedBitmap(s, PixelFormats.Bgra32, null, 0);
            var b = new Bgra(s.PixelWidth, s.PixelHeight);
            s.CopyPixels(b.P, b.L * 4, 0);
            return b;
        }
    }

    public enum FormatImage { Inconnu, Png, Jpeg, Bmp, Gif, Tiff, Ico, Dds, Webp, Tga }

    /// <summary>Lecture, conversion et écriture des images, pour qu'une image d'un pack prenne exactement le format, la
    /// taille et la forme du fichier qu'elle remplace (PNG, JPEG, BMP, GIF, TIFF, ICO, TGA, DDS).</summary>
    public static class Images
    {
        public static readonly string[] ExtensionsImages =
            { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".ico", ".dds", ".tex", ".webp", ".tga" };

        public static readonly string[] ExtensionsSons = { ".ogg", ".mp3", ".wav", ".flac" };
        public static readonly string[] ExtensionsPolices = { ".ttf", ".otf" };

        public static bool EstImage(string chemin) => ExtensionsImages.Contains(Path.GetExtension(chemin).ToLowerInvariant());

        /// <summary>Fichiers qu'un pack a le droit de remplacer : images, sons, polices. Jamais de programme ni de script.</summary>
        public static bool Autorise(string chemin)
        {
            string e = Path.GetExtension(chemin).ToLowerInvariant();
            return ExtensionsImages.Contains(e) || ExtensionsSons.Contains(e) || ExtensionsPolices.Contains(e);
        }

        public static FormatImage Detecter(byte[] d)
        {
            if (d == null || d.Length < 12) return FormatImage.Inconnu;
            if (d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G') return FormatImage.Png;
            if (d[0] == 0xFF && d[1] == 0xD8) return FormatImage.Jpeg;
            if (d[0] == 'B' && d[1] == 'M') return FormatImage.Bmp;
            if (d[0] == 'G' && d[1] == 'I' && d[2] == 'F') return FormatImage.Gif;
            if ((d[0] == 'I' && d[1] == 'I' && d[2] == 42 && d[3] == 0) || (d[0] == 'M' && d[1] == 'M' && d[2] == 0 && d[3] == 42)) return FormatImage.Tiff;
            if (d[0] == 0 && d[1] == 0 && d[2] == 1 && d[3] == 0) return FormatImage.Ico;
            if (d[0] == 'D' && d[1] == 'D' && d[2] == 'S' && d[3] == ' ') return FormatImage.Dds;
            if (d[0] == 'R' && d[1] == 'I' && d[2] == 'F' && d[3] == 'F' && d[8] == 'W' && d[9] == 'E' && d[10] == 'B' && d[11] == 'P') return FormatImage.Webp;
            return FormatImage.Inconnu;
        }

        public static FormatImage DepuisExtension(string chemin)
        {
            switch (Path.GetExtension(chemin).ToLowerInvariant())
            {
                case ".png": return FormatImage.Png;
                case ".jpg": case ".jpeg": return FormatImage.Jpeg;
                case ".bmp": return FormatImage.Bmp;
                case ".gif": return FormatImage.Gif;
                case ".tif": case ".tiff": return FormatImage.Tiff;
                case ".ico": return FormatImage.Ico;
                case ".dds": case ".tex": return FormatImage.Dds;
                case ".webp": return FormatImage.Webp;
                case ".tga": return FormatImage.Tga;
                default: return FormatImage.Inconnu;
            }
        }

        static FormatImage FormatDe(byte[] d, string chemin)
        {
            var f = Detecter(d);
            if (f != FormatImage.Inconnu) return f;
            return DepuisExtension(chemin); // TGA n'a pas de signature au début
        }

        /// <summary>Décode n'importe quelle image prise en charge (première image, plus grande taille pour un ICO).</summary>
        public static Bgra Decoder(byte[] d, string chemin)
        {
            switch (FormatDe(d, chemin))
            {
                case FormatImage.Dds: return Dds.Decoder(d);
                case FormatImage.Tga: return Tga.Decoder(d);
                case FormatImage.Ico: return DecoderIco(d);
                default:
                    using (var m = new MemoryStream(d))
                    {
                        var dec = BitmapDecoder.Create(m, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                        return Bgra.DepuisWpf(dec.Frames[0]);
                    }
            }
        }

        static Bgra DecoderIco(byte[] d)
        {
            // la plus grande image de l'icône
            int n = BitConverter.ToUInt16(d, 4);
            int meilleur = -1, taille = -1;
            for (int i = 0; i < n; i++)
            {
                int l = d[6 + i * 16]; if (l == 0) l = 256;
                if (l > taille) { taille = l; meilleur = i; }
            }
            int lg = BitConverter.ToInt32(d, 6 + meilleur * 16 + 8), pos = BitConverter.ToInt32(d, 6 + meilleur * 16 + 12);
            var bloc = new byte[lg];
            Array.Copy(d, pos, bloc, 0, lg);
            if (Detecter(bloc) == FormatImage.Png) return Decoder(bloc, "x.png");
            using (var m = new MemoryStream(d))
            {
                var dec = new IconBitmapDecoder(m, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                var f = dec.Frames.OrderByDescending(x => x.PixelWidth).First();
                return Bgra.DepuisWpf(f);
            }
        }

        /// <summary>Taille (largeur, hauteur) sans décoder toute l'image quand c'est possible.</summary>
        public static Tuple<int, int> Taille(byte[] d, string chemin)
        {
            var f = FormatDe(d, chemin);
            if (f == FormatImage.Dds) { var e = Dds.LireEntete(d); return Tuple.Create(e.Largeur, e.Hauteur); }
            if (f == FormatImage.Png && d.Length > 24)
                return Tuple.Create((d[16] << 24) | (d[17] << 16) | (d[18] << 8) | d[19], (d[20] << 24) | (d[21] << 16) | (d[22] << 8) | d[23]);
            var b = Decoder(d, chemin);
            return Tuple.Create(b.L, b.H);
        }

        /// <summary>
        /// Fabrique le fichier qui remplacera <paramref name="cheminOriginal"/> à partir de l'image d'un pack :
        ///  - même extension, même taille (ou taille libre permise) : le fichier du pack tel quel ;
        ///  - sinon l'image est convertie dans le format de l'original (PNG, JPEG, BMP, GIF, TIFF, ICO, TGA, DDS) et, si
        ///    <paramref name="memeTaille"/>, mise à la taille de l'original. Un DDS garde toujours sa taille, son format
        ///    de compression et son nombre de mipmaps : seul le dessin change.
        /// Renvoie null (et une raison) si c'est impossible.
        /// </summary>
        public static byte[] Preparer(byte[] source, string cheminSource, byte[] original, string cheminOriginal,
            bool memeTaille, out string remarque)
        {
            remarque = null;
            var fo = FormatDe(original, cheminOriginal);
            var fs = FormatDe(source, cheminSource);
            if (fo == FormatImage.Inconnu) { remarque = "format de l'original inconnu"; return null; }
            if (fs == FormatImage.Inconnu) { remarque = "image du pack illisible"; return null; }

            bool memeFormat = fo == fs;
            if (memeFormat && fo == FormatImage.Dds)
            {
                // un DDS fourni tel quel par le pack : seulement s'il a la même taille (sinon le jeu peut le refuser)
                var es = Dds.LireEntete(source); var eo = Dds.LireEntete(original);
                if (es.Largeur == eo.Largeur && es.Hauteur == eo.Hauteur) return source;
            }
            else if (memeFormat && !memeTaille) return source;

            Bgra img;
            try { img = Decoder(source, cheminSource); }
            catch (Exception e) { remarque = "image du pack illisible (" + e.Message + ")"; return null; }

            Tuple<int, int> to;
            try { to = Taille(original, cheminOriginal); }
            catch (Exception e) { remarque = "original illisible (" + e.Message + ")"; return null; }

            if (memeFormat && img.L == to.Item1 && img.H == to.Item2 && fo != FormatImage.Ico) return source;

            bool forcerTaille = memeTaille || fo == FormatImage.Dds || fo == FormatImage.Ico;
            if (forcerTaille && (img.L != to.Item1 || img.H != to.Item2))
            {
                double ro = (double)to.Item1 / to.Item2, rs = (double)img.L / img.H;
                if (Math.Abs(ro - rs) / ro > 0.02)
                    remarque = $"proportions différentes ({img.L} x {img.H} pour {to.Item1} x {to.Item2}) : image étirée";
                if (fo != FormatImage.Ico) img = img.Redimensionner(to.Item1, to.Item2);
            }

            try
            {
                switch (fo)
                {
                    case FormatImage.Png: return Encoder(new PngBitmapEncoder(), img);
                    case FormatImage.Jpeg:
                        return Encoder(new JpegBitmapEncoder { QualityLevel = 95 }, img.SurFond(0, 0, 0), PixelFormats.Bgr24);
                    case FormatImage.Bmp:
                        {
                            bool alpha = OriginalAvecAlpha(original, cheminOriginal);
                            return alpha ? Encoder(new BmpBitmapEncoder(), img) : Encoder(new BmpBitmapEncoder(), img.SurFond(0, 0, 0), PixelFormats.Bgr24);
                        }
                    case FormatImage.Gif: return Encoder(new GifBitmapEncoder(), img.SurFond(0, 0, 0), PixelFormats.Bgr24);
                    case FormatImage.Tiff: return Encoder(new TiffBitmapEncoder(), img);
                    case FormatImage.Ico: return EncoderIco(img, original);
                    case FormatImage.Tga: return Tga.Encoder(img, original);
                    case FormatImage.Dds: return Dds.Encoder(img, original);
                    case FormatImage.Webp:
                        remarque = "Windows ne sait pas écrire le WebP : fournir l'image en .webp dans le pack"; return null;
                }
            }
            catch (Exception e) { remarque = "conversion impossible (" + e.Message + ")"; return null; }
            remarque = "format non pris en charge"; return null;
        }

        static bool OriginalAvecAlpha(byte[] d, string chemin)
        {
            try { return Decoder(d, chemin).AUneTransparence(); } catch { return false; }
        }

        public static byte[] Encoder(BitmapEncoder enc, Bgra img, PixelFormat? format = null)
        {
            BitmapSource s = img.VersWpf();
            if (format.HasValue && format.Value != PixelFormats.Bgra32) s = new FormatConvertedBitmap(s, format.Value, null, 0);
            enc.Frames.Add(BitmapFrame.Create(s));
            using (var m = new MemoryStream()) { enc.Save(m); return m.ToArray(); }
        }

        public static byte[] Png(Bgra img) => Encoder(new PngBitmapEncoder(), img);

        /// <summary>Icône : mêmes tailles que l'original, chaque taille en PNG (Windows Vista et plus).</summary>
        static byte[] EncoderIco(Bgra img, byte[] original)
        {
            var tailles = new List<Tuple<int, int>>();
            int n = BitConverter.ToUInt16(original, 4);
            for (int i = 0; i < n; i++)
            {
                int l = original[6 + i * 16], h = original[7 + i * 16];
                tailles.Add(Tuple.Create(l == 0 ? 256 : l, h == 0 ? 256 : h));
            }
            if (tailles.Count == 0) tailles.Add(Tuple.Create(32, 32));
            var blocs = tailles.Select(t => Png(img.Redimensionner(t.Item1, t.Item2))).ToList();
            using (var m = new MemoryStream())
            using (var w = new BinaryWriter(m))
            {
                w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)tailles.Count);
                int pos = 6 + 16 * tailles.Count;
                for (int i = 0; i < tailles.Count; i++)
                {
                    w.Write((byte)(tailles[i].Item1 >= 256 ? 0 : tailles[i].Item1));
                    w.Write((byte)(tailles[i].Item2 >= 256 ? 0 : tailles[i].Item2));
                    w.Write((byte)0); w.Write((byte)0); w.Write((ushort)1); w.Write((ushort)32);
                    w.Write(blocs[i].Length); w.Write(pos);
                    pos += blocs[i].Length;
                }
                foreach (var b in blocs) w.Write(b);
                return m.ToArray();
            }
        }

        /// <summary>Image WPF (gelée) depuis des octets, réduite si elle est grande : pour les icônes des packs.</summary>
        public static BitmapSource Charger(byte[] d, string chemin, int max = 128)
        {
            try
            {
                var f = FormatDe(d, chemin);
                if (f == FormatImage.Dds || f == FormatImage.Tga) return Decoder(d, chemin).VersWpf();
                var bi = new BitmapImage();
                bi.BeginInit();
                bi.CacheOption = BitmapCacheOption.OnLoad;
                bi.StreamSource = new MemoryStream(d);
                bi.EndInit();
                bi.Freeze();
                if (bi.PixelWidth > max)
                {
                    var b = Bgra.DepuisWpf(bi);
                    return b.Redimensionner(max, Math.Max(1, (int)Math.Round((double)max * b.H / b.L))).VersWpf();
                }
                return bi;
            }
            catch { return null; }
        }
    }

    /// <summary>Images TGA (non compressées ou RLE, 24 et 32 bits), courantes dans les jeux.</summary>
    public static class Tga
    {
        public static Bgra Decoder(byte[] d)
        {
            int idLen = d[0], cmap = d[1], type = d[2];
            int l = BitConverter.ToUInt16(d, 12), h = BitConverter.ToUInt16(d, 14), bpp = d[16], desc = d[17];
            if (cmap != 0 || (type != 2 && type != 10 && type != 3 && type != 11)) throw new NotSupportedException("TGA de ce type");
            int oct = bpp / 8;
            var img = new Bgra(l, h);
            int pos = 18 + idLen, n = l * h, k = 0;
            var px = new byte[4];
            Action<int> lire = (p) =>
            {
                if (oct == 1) { px[0] = px[1] = px[2] = d[p]; px[3] = 255; }
                else { px[0] = d[p]; px[1] = d[p + 1]; px[2] = d[p + 2]; px[3] = oct == 4 ? d[p + 3] : (byte)255; }
            };
            var tmp = new byte[n * 4];
            bool rle = type == 10 || type == 11;
            while (k < n)
            {
                if (rle)
                {
                    int c = d[pos++];
                    int cnt = (c & 0x7F) + 1;
                    if ((c & 0x80) != 0) { lire(pos); pos += oct; for (int i = 0; i < cnt && k < n; i++, k++) Array.Copy(px, 0, tmp, k * 4, 4); }
                    else for (int i = 0; i < cnt && k < n; i++, k++) { lire(pos); pos += oct; Array.Copy(px, 0, tmp, k * 4, 4); }
                }
                else { lire(pos); pos += oct; Array.Copy(px, 0, tmp, k * 4, 4); k++; }
            }
            bool hautEnBas = (desc & 0x20) != 0;
            for (int y = 0; y < h; y++)
                Array.Copy(tmp, (hautEnBas ? y : h - 1 - y) * l * 4, img.P, y * l * 4, l * 4);
            return img;
        }

        public static byte[] Encoder(Bgra img, byte[] original)
        {
            int bpp = original != null && original.Length > 16 ? original[16] : 32;
            if (bpp != 24) bpp = 32;
            int oct = bpp / 8;
            var o = new byte[18 + img.L * img.H * oct];
            o[2] = 2; // non compressé
            BitConverter.GetBytes((ushort)img.L).CopyTo(o, 12);
            BitConverter.GetBytes((ushort)img.H).CopyTo(o, 14);
            o[16] = (byte)bpp; o[17] = (byte)(0x20 | (bpp == 32 ? 8 : 0)); // de haut en bas
            int p = 18;
            for (int i = 0; i < img.P.Length; i += 4)
            {
                o[p++] = img.P[i]; o[p++] = img.P[i + 1]; o[p++] = img.P[i + 2];
                if (oct == 4) o[p++] = img.P[i + 3];
            }
            return o;
        }
    }
}
