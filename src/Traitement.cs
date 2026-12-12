using System;
using System.Linq;
using System.Windows.Media.Imaging;

namespace FenetresTexturees
{
    // Transforme l'image d'une fenêtre : gros pixels, couleurs, palette rétro, fond texturé.
    // Travaille sur des pixels BGRA (4 octets), sans WPF : peut tourner sur un fil à part.
    public unsafe sealed class Traitement
    {
        readonly FiltreDef f;
        readonly byte[] lut;              // couleur sur 15 bits -> numéro dans la palette
        readonly int[] pal;               // palette en 0xRRGGBB
        static readonly int[] bayer = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
        const int Seuil0 = 10, Seuil1 = 36;

        public int FondR = -1, FondG, FondB;   // couleur de fond repérée dans la fenêtre (-1 : aucune)
        int images;
        TextureFond tex, texPrete;
        int[] decal;                       // ce qu'on ajoute au fond, par pixel de texture (r, g, b)
        int pretR = -999, pretG, pretB;

        public readonly Retexture Retexture;   // packs « interface » : chaque élément habillé

        public Traitement(FiltreDef filtre)
        {
            f = filtre;
            if (f.Interface != null) { Retexture = new Retexture(f.Interface); return; }
            if (f.Palette != null && f.Palette.Length > 0)
            {
                pal = f.Palette.Take(256).Select(c => c.R << 16 | c.G << 8 | c.B).ToArray();
                lut = new byte[32768];
                for (int i = 0; i < 32768; i++)
                {
                    int r = ((i >> 10) & 31) * 255 / 31, g = ((i >> 5) & 31) * 255 / 31, b = (i & 31) * 255 / 31;
                    int meilleur = 0; long dMin = long.MaxValue;
                    for (int k = 0; k < pal.Length; k++)
                    {
                        int pr = pal[k] >> 16 & 255, pg = pal[k] >> 8 & 255, pb = pal[k] & 255;
                        int rm = (r + pr) / 2, dr = r - pr, dg = g - pg, db = b - pb;
                        long d = (512 + rm) * dr * dr + 1024 * dg * dg + (767 - rm) * db * db;
                        if (d < dMin) { dMin = d; meilleur = k; }
                    }
                    lut[i] = (byte)meilleur;
                }
            }
        }

        public int Pixels => Retexture != null ? 1 : Math.Max(1, f.Pixels);
        public int TailleSortie(int n) => (n + Pixels - 1) / Pixels;

        // src : image source (BGRA), dst : dl x dh pixels BGRA, dl = TailleSortie(sl)
        public void Traiter(byte* src, int sl, int sh, int sstride, byte[] dst, int dl, int dh)
        {
            if (Retexture != null) { Retexture.Traiter(src, sl, sh, sstride, dst); return; }
            int p = Pixels;
            fixed (byte* d0 = dst)
            {
                if (p == 1)
                {
                    int n = Math.Min(sl, dl) * 4;
                    for (int y = 0; y < Math.Min(sh, dh); y++) Buffer.MemoryCopy(src + (long)y * sstride, d0 + (long)y * dl * 4, (long)dl * 4, n);
                }
                else
                {
                    for (int by = 0; by < dh; by++)
                    {
                        int y0 = by * p, y1 = Math.Min(sh, y0 + p);
                        for (int bx = 0; bx < dl; bx++)
                        {
                            int x0 = bx * p, x1 = Math.Min(sl, x0 + p);
                            int sb = 0, sg = 0, sr = 0, n = 0;
                            for (int y = y0; y < y1; y++)
                            {
                                byte* l = src + (long)y * sstride + x0 * 4;
                                for (int x = x0; x < x1; x++, l += 4) { sb += l[0]; sg += l[1]; sr += l[2]; n++; }
                            }
                            byte* o = d0 + ((long)by * dl + bx) * 4;
                            if (n == 0) n = 1;
                            o[0] = (byte)(sb / n); o[1] = (byte)(sg / n); o[2] = (byte)(sr / n);
                        }
                    }
                }

                if (f.AFond && (images++ % 6 == 0 || FondR < 0)) DetecterFond(d0, dl, dh);
                bool fond = f.AFond && FondR >= 0 && PreparerTexture();
                bool couleurs = f.ACouleurs, palette = pal != null, niv = !palette && f.Niveaux >= 2;
                double sat = f.Saturation, con = f.Contraste, lum = f.Luminosite, ft = f.ForceTeinte;
                int tr = f.Teinte.R, tg = f.Teinte.G, tb = f.Teinte.B;
                int n1 = Math.Max(1, f.Niveaux - 1);
                int tram = (int)(f.Tramage * (palette ? 40 : 255.0 / n1));

                for (int y = 0; y < dh; y++)
                {
                    byte* o = d0 + (long)y * dl * 4;
                    for (int x = 0; x < dl; x++, o += 4)
                    {
                        int b = o[0], g = o[1], r = o[2];
                        if (fond)
                        {
                            int dd = Math.Max(Math.Abs(r - FondR), Math.Max(Math.Abs(g - FondG), Math.Abs(b - FondB)));
                            if (dd < Seuil1)
                            {
                                int w = dd <= Seuil0 ? 256 : (Seuil1 - dd) * 256 / (Seuil1 - Seuil0);
                                int k = (((y * p) % tex.H) * tex.L + (x * p) % tex.L) * 3;
                                r += decal[k] * w >> 8; g += decal[k + 1] * w >> 8; b += decal[k + 2] * w >> 8;
                            }
                        }
                        if (couleurs)
                        {
                            double L = 0.299 * r + 0.587 * g + 0.114 * b;
                            double rr = (L + (r - L) * sat - 128) * con + 128 + lum;
                            double gg = (L + (g - L) * sat - 128) * con + 128 + lum;
                            double bb = (L + (b - L) * sat - 128) * con + 128 + lum;
                            if (ft > 0) { rr += (tr - rr) * ft; gg += (tg - gg) * ft; bb += (tb - bb) * ft; }
                            r = (int)rr; g = (int)gg; b = (int)bb;
                        }
                        if (palette || niv)
                        {
                            if (tram != 0) { int t = (bayer[(y & 3) * 4 + (x & 3)] - 8) * tram / 16; r += t; g += t; b += t; }
                            r = r < 0 ? 0 : r > 255 ? 255 : r; g = g < 0 ? 0 : g > 255 ? 255 : g; b = b < 0 ? 0 : b > 255 ? 255 : b;
                            if (palette)
                            {
                                int c = pal[lut[((r >> 3) << 10) | ((g >> 3) << 5) | (b >> 3)]];
                                r = c >> 16 & 255; g = c >> 8 & 255; b = c & 255;
                            }
                            else
                            {
                                r = (r * n1 + 127) / 255 * 255 / n1; g = (g * n1 + 127) / 255 * 255 / n1; b = (b * n1 + 127) / 255 * 255 / n1;
                            }
                        }
                        o[0] = (byte)(b < 0 ? 0 : b > 255 ? 255 : b);
                        o[1] = (byte)(g < 0 ? 0 : g > 255 ? 255 : g);
                        o[2] = (byte)(r < 0 ? 0 : r > 255 ? 255 : r);
                        o[3] = 255;
                    }
                }
            }
        }

        // La couleur qui couvre le plus de place (au moins 18 %) est le fond de l'application
        void DetecterFond(byte* d0, int l, int h)
        {
            var cnt = new int[4096];
            int pas = Math.Max(1, (int)Math.Sqrt((double)l * h / 20000)), total = 0;
            for (int y = 0; y < h; y += pas)
                for (int x = 0; x < l; x += pas)
                {
                    byte* o = d0 + ((long)y * l + x) * 4;
                    cnt[(o[2] >> 4) << 8 | (o[1] >> 4) << 4 | (o[0] >> 4)]++;
                    total++;
                }
            int best = 0;
            for (int i = 1; i < 4096; i++) if (cnt[i] > cnt[best]) best = i;
            int cr = ((best >> 8) << 4) + 8, cg = (((best >> 4) & 15) << 4) + 8, cb = ((best & 15) << 4) + 8;
            long sr = 0, sg = 0, sb = 0; int n = 0;
            for (int y = 0; y < h; y += pas)
                for (int x = 0; x < l; x += pas)
                {
                    byte* o = d0 + ((long)y * l + x) * 4;
                    if (Math.Abs(o[2] - cr) <= 10 && Math.Abs(o[1] - cg) <= 10 && Math.Abs(o[0] - cb) <= 10) { sr += o[2]; sg += o[1]; sb += o[0]; n++; }
                }
            if (total == 0 || n < total * 0.18) { FondR = -1; return; }
            FondR = (int)(sr / n); FondG = (int)(sg / n); FondB = (int)(sb / n);
        }

        bool PreparerTexture()
        {
            bool sombre = (FondR * 299 + FondG * 587 + FondB * 114) / 1000 < 128;
            var t = sombre ? (f.FondSombre ?? f.FondClair) : (f.FondClair ?? f.FondSombre);
            if (t == null) return false;
            if (t == texPrete && Math.Abs(FondR - pretR) < 6 && Math.Abs(FondG - pretG) < 6 && Math.Abs(FondB - pretB) < 6) return true;
            var d = new int[t.L * t.H * 3];
            double force = f.ForceFond, coul = f.CouleurFond;
            for (int i = 0; i < t.L * t.H; i++)
            {
                int c = t.Px[i];
                d[i * 3] = (int)(coul * (t.MoyR - FondR) + force * ((c >> 16 & 255) - t.MoyR));
                d[i * 3 + 1] = (int)(coul * (t.MoyG - FondG) + force * ((c >> 8 & 255) - t.MoyG));
                d[i * 3 + 2] = (int)(coul * (t.MoyB - FondB) + force * ((c & 255) - t.MoyB));
            }
            decal = d; tex = t; texPrete = t; pretR = FondR; pretG = FondG; pretB = FondB;
            return true;
        }

        // Pour l'aperçu et les photos : traite une image entière, renvoie la petite image (à agrandir sans lissage)
        public BitmapSource TraiterImage(BitmapSource b)
        {
            var px = Outils.Pixels(b, out int l, out int h);
            int dl = TailleSortie(l), dh = TailleSortie(h);
            var dst = new byte[dl * dh * 4];
            FondR = -1;
            fixed (byte* s = px) Traiter(s, l, h, l * 4, dst, dl, dh);
            return Outils.DepuisPixels(dst, dl, dh);
        }
    }
}
