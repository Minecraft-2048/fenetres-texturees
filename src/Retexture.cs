using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Media;

namespace FenetresTexturees
{
    // Habille l'interface élément par élément (comme le néon calculé du pack Among Us), au lieu de la fenêtre entière :
    //  1. blocs de 8 x 8 pixels : unis (une surface : fond, barre, bouton, champ, bulle...) ou non (texte, icône, image) ;
    //     chaque bloc connaît les surfaces voisines (propagées dans les zones de texte)
    //  2. chaque pixel : surface, « encre » (texte, icône, trait fin posé sur une surface) ou image (photo, vidéo)
    //  3. rendu : surfaces sombres teintées, contours lumineux entre surfaces et autour des images, encre recolorée,
    //     images gardées, halo autour des contours et des textes, neige sur le haut des éléments (option)
    public unsafe sealed class Retexture
    {
        const int B = 8, Img = 255, MaxSurf = 250;
        const int TolUni = 10, TolSurf = 8, TolPix = 14, TolMelange = 12;

        readonly InterfaceDef d;
        readonly int ac1, ac2, texte;
        readonly float nuitR, nuitG, nuitB;
        int W, H, BW, BH, NB, W2, H2, W4, H4, W8, H8;
        int[] bMoy, bEncre, bNeutre, pile;
        byte[] bInk, bDeg, bArete; int[] bExt;   // bInk : 0 pas d'encre, 1 encre neutre, 2 encre colorée ; bDeg : bloc de dégradé
        short[] bSurf, bProche, bTmp;
        byte[] bType, bRemplir, bVu, bPart, bNet, lab, enc;
        readonly int[] memo = new int[32768], memoGen = new int[32768];
        int gen, nS;
        readonly int[] sCompte = new int[MaxSurf], sTexte = new int[MaxSurf], sAncre = new int[MaxSurf], sCoul = new int[MaxSurf], sNb = new int[MaxSurf], sRendu = new int[MaxSurf], sTrait = new int[MaxSurf];
        readonly long[] sSom = new long[MaxSurf * 3];
        readonly float[] sPoids = new float[MaxSurf];
        float[] e2, t2, e4, t4, e8, t8;
        public int FondPrincipal = -1;
        public readonly List<Natif.RECT> Trous = new List<Natif.RECT>();   // grandes images (vidéos)

        public Retexture(InterfaceDef def)
        {
            d = def;
            ac1 = Paquet(d.Accent1); ac2 = Paquet(d.Accent2); texte = Paquet(d.Texte);
            nuitR = d.Nuit.R; nuitG = d.Nuit.G; nuitB = d.Nuit.B;
        }

        static int Paquet(Color c) => c.R << 16 | c.G << 8 | c.B;
        static int Paquet(float r, float g, float b) => Oct(r) << 16 | Oct(g) << 8 | Oct(b);
        static int Oct(float v) => v <= 0 ? 0 : v >= 255 ? 255 : (int)(v + 0.5f);
        static float Rampe(float x, float a, float b) => x <= a ? 0 : x >= b ? 1 : (x - a) / (b - a);
        static int MaxAbs(int a, int b) => Math.Max(Math.Abs((a >> 16 & 255) - (b >> 16 & 255)), Math.Max(Math.Abs((a >> 8 & 255) - (b >> 8 & 255)), Math.Abs((a & 255) - (b & 255))));

        static void Hsv(float r, float g, float b, out float h, out float s, out float v)
        {
            float mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b)), dd = mx - mn;
            v = mx / 255f; s = mx > 0.5f ? dd / mx : 0;
            if (dd < 1e-3f) { h = 0; return; }
            if (mx == r) h = ((g - b) / dd) % 6; else if (mx == g) h = (b - r) / dd + 2; else h = (r - g) / dd + 4;
            h /= 6; if (h < 0) h += 1;
        }

        static void Rgb(float h, float s, float v, out float r, out float g, out float b)
        {
            float h6 = (h - (float)Math.Floor(h)) * 6; int i = (int)h6 % 6; float f = h6 - (int)h6;
            float p = v * (1 - s), q = v * (1 - f * s), t = v * (1 - (1 - f) * s);
            switch (i) { case 0: r = v; g = t; b = p; break; case 1: r = q; g = v; b = p; break; case 2: r = p; g = v; b = t; break;
                         case 3: r = p; g = q; b = v; break; case 4: r = t; g = p; b = v; break; default: r = v; g = p; b = q; break; }
            r *= 255; g *= 255; b *= 255;
        }

        // couleur néon d'une teinte : très saturée, et les bleus/violets un peu blanchis pour briller autant que les autres
        static int Vif(float h, float s)
        {
            Rgb(h, s, 1, out float r, out float g, out float b);
            float m = Rampe(118 - (0.3f * r + 0.59f * g + 0.11f * b), 0, 110) * 0.42f;
            return Paquet(r + (255 - r) * m, g + (255 - g) * m, b + (255 - b) * m);
        }

        static int Melange(int c, int a, int b, int ia, int ib)
        {
            int ar = a >> 16 & 255, ag = a >> 8 & 255, ab = a & 255;
            int vr = (b >> 16 & 255) - ar, vg = (b >> 8 & 255) - ag, vb = (b & 255) - ab;
            int n2 = vr * vr + vg * vg + vb * vb;
            if (n2 < 400) return -1;
            int pr = (c >> 16 & 255) - ar, pg = (c >> 8 & 255) - ag, pb = (c & 255) - ab;
            float t = (pr * vr + pg * vg + pb * vb) / (float)n2;
            if (t < -0.1f || t > 1.1f) return -1;
            if (Math.Abs(pr - t * vr) > TolMelange || Math.Abs(pg - t * vg) > TolMelange || Math.Abs(pb - t * vb) > TolMelange) return -1;
            return t < 0.5f ? ia : ib;
        }

        int Trouver(int c)
        {
            int meilleur = -1, dm = int.MaxValue;
            for (int i = 0; i < nS; i++) { int dd = MaxAbs(sCoul[i], c); if (dd < dm) { dm = dd; meilleur = i; } }
            if (meilleur >= 0 && (dm <= TolSurf || nS >= MaxSurf)) return meilleur;
            sCoul[nS] = c; sAncre[nS] = c;
            return nS++;
        }

        int CouleurEncre(int I, int S, bool neutre = false)
        {
            float r = I >> 16 & 255, g = I >> 8 & 255, b = I & 255;
            Hsv(r, g, b, out float h, out float s, out float v);
            if (!neutre && d.Couleurs && s > 0.35f && v > 0.3f && Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b)) >= 60) return Vif(h, 0.85f);
            float li = (0.3f * r + 0.59f * g + 0.11f * b) / 255f;
            float ls = (0.3f * (S >> 16 & 255) + 0.59f * (S >> 8 & 255) + 0.11f * (S & 255)) / 255f;
            float k = 0.40f + 0.60f * Rampe(Math.Abs(li - ls), 0.12f, 0.67f);
            return Paquet((texte >> 16 & 255) * k, (texte >> 8 & 255) * k, (texte & 255) * k);
        }

        void Taille(int w, int h)
        {
            if (w == W && h == H && lab != null) return;
            W = w; H = h; BW = (w + B - 1) / B; BH = (h + B - 1) / B; NB = BW * BH;
            bMoy = new int[NB]; bEncre = new int[NB]; bNeutre = new int[NB]; pile = new int[NB]; bInk = new byte[NB]; bDeg = new byte[NB]; bArete = new byte[NB]; bExt = new int[NB];
            bSurf = new short[NB]; bProche = new short[NB]; bTmp = new short[NB];
            bType = new byte[NB]; bRemplir = new byte[NB]; bVu = new byte[NB]; bPart = new byte[NB]; bNet = new byte[NB];
            lab = new byte[w * h]; enc = new byte[w * h];
            W2 = (w + 1) / 2; H2 = (h + 1) / 2; W4 = (W2 + 1) / 2; H4 = (H2 + 1) / 2; W8 = (W4 + 1) / 2; H8 = (H4 + 1) / 2;
            e2 = new float[W2 * H2 * 3]; t2 = new float[e2.Length];
            e4 = new float[W4 * H4 * 3]; t4 = new float[e4.Length];
            e8 = new float[W8 * H8 * 3]; t8 = new float[e8.Length];
        }

        // src : image de la fenêtre (BGRA), dst : l x h x 4 octets
        public void Traiter(byte* src, int l, int h, int stride, byte[] dst)
        {
            if (l < 16 || h < 16)
            {
                fixed (byte* d0 = dst) for (int y = 0; y < h; y++) Buffer.MemoryCopy(src + (long)y * stride, d0 + (long)y * l * 4, (long)l * 4, l * 4);
                return;
            }
            Taille(l, h);
            IntPtr sp = (IntPtr)src;

            // 1. blocs : couleur moyenne, uni ou non
            Parallel.For(0, BH, by =>
            {
                byte* s0 = (byte*)sp;
                int y0 = by * B, y1 = Math.Min(H, y0 + B);
                for (int bx = 0; bx < BW; bx++)
                {
                    int x0 = bx * B, x1 = Math.Min(W, x0 + B);
                    int mnr = 255, mng = 255, mnb = 255, mxr = 0, mxg = 0, mxb = 0, sr = 0, sg = 0, sb = 0, n = 0, arete = 0;
                    for (int y = y0; y < y1; y++)
                    {
                        byte* p = s0 + (long)y * stride + x0 * 4;
                        for (int x = x0; x < x1; x++, p += 4, n++)
                        {
                            int b = p[0], g = p[1], r = p[2];
                            if (r < mnr) mnr = r; if (r > mxr) mxr = r;
                            if (g < mng) mng = g; if (g > mxg) mxg = g;
                            if (b < mnb) mnb = b; if (b > mxb) mxb = b;
                            sr += r; sg += g; sb += b;
                            // plus grand saut entre deux pixels voisins : le texte est net, un dégradé est doux
                            if (x > x0) arete = Math.Max(arete, Math.Max(Math.Abs(r - p[-2]), Math.Max(Math.Abs(g - p[-3]), Math.Abs(b - p[-4]))));
                            if (y > y0) { byte* q = p - stride; arete = Math.Max(arete, Math.Max(Math.Abs(r - q[2]), Math.Max(Math.Abs(g - q[1]), Math.Abs(b - q[0])))); }
                        }
                    }
                    int k = by * BW + bx;
                    bArete[k] = (byte)arete;
                    bMoy[k] = (sr / n) << 16 | (sg / n) << 8 | (sb / n);
                    bType[k] = (byte)(mxr - mnr <= TolUni && mxg - mng <= TolUni && mxb - mnb <= TolUni ? 0 : 1);
                    bNet[k] = (byte)(mxr - mnr <= 3 && mxg - mng <= 3 && mxb - mnb <= 3 ? 1 : 0);   // vraiment uni (interface, pas photo)
                }
            });

            // 1 bis. dégradés (fond d'une photo, lueur, vidéo) : blocs unis dont plusieurs voisins changent un peu.
            //        Une interface est faite d'aplats égaux ; un dégradé plein d'au moins 3 x 3 blocs devient de l'image.
            for (int by = 0; by < BH; by++)
                for (int bx = 0; bx < BW; bx++)
                {
                    int k = by * BW + bx;
                    bDeg[k] = 0;
                    if (bType[k] != 0) { if (bArete[k] <= 8) bDeg[k] = 1; continue; }   // pas uni mais tout doux : dégradé
                    int c = bMoy[k], pentes = 0;
                    if (by > 0 && Pente(c, k - BW)) pentes++;
                    if (by < BH - 1 && Pente(c, k + BW)) pentes++;
                    if (bx > 0 && Pente(c, k - 1)) pentes++;
                    if (bx < BW - 1 && Pente(c, k + 1)) pentes++;
                    if (pentes >= 2) bDeg[k] = 1;
                }
            for (int k0 = 0; k0 < NB; k0++)
            {
                if (bDeg[k0] != 1) continue;
                int lus = 0, fin = 0, gx = BW, dx = -1, hy = BH, by1 = -1;
                pile[fin++] = k0; bDeg[k0] = 2;
                while (lus < fin)
                {
                    int k = pile[lus++], bx = k % BW, by = k / BW;
                    if (bx < gx) gx = bx; if (bx > dx) dx = bx; if (by < hy) hy = by; if (by > by1) by1 = by;
                    if (by > 0 && bDeg[k - BW] == 1) { bDeg[k - BW] = 2; pile[fin++] = k - BW; }
                    if (by < BH - 1 && bDeg[k + BW] == 1) { bDeg[k + BW] = 2; pile[fin++] = k + BW; }
                    if (bx > 0 && bDeg[k - 1] == 1) { bDeg[k - 1] = 2; pile[fin++] = k - 1; }
                    if (bx < BW - 1 && bDeg[k + 1] == 1) { bDeg[k + 1] = 2; pile[fin++] = k + 1; }
                }
                // plein (pas une ombre fine le long d'une carte) et assez grand dans les deux sens
                if (dx - gx >= 2 && by1 - hy >= 2 && fin * 10 >= (dx - gx + 1) * (by1 - hy + 1) * 4)
                    for (int i = 0; i < fin; i++) bType[pile[i]] = 3;
            }

            // 2. surfaces : couleurs des blocs unis, regroupées
            gen++; nS = 0;
            Array.Clear(sNb, 0, MaxSurf); Array.Clear(sSom, 0, sSom.Length);
            for (int k = 0; k < NB; k++)
            {
                if (bType[k] != 0) { bSurf[k] = -1; continue; }
                int c = bMoy[k];
                int cle = (c >> 19 & 31) << 10 | (c >> 11 & 31) << 5 | (c >> 3 & 31);
                int s;
                if (memoGen[cle] == gen) s = memo[cle];
                else { s = Trouver(c); memo[cle] = s; memoGen[cle] = gen; }
                bSurf[k] = (short)s;
                sNb[s]++; sSom[s * 3] += c >> 16 & 255; sSom[s * 3 + 1] += c >> 8 & 255; sSom[s * 3 + 2] += c & 255;
            }
            if (nS == 0)
            {
                fixed (byte* d0 = dst) for (int y = 0; y < h; y++) Buffer.MemoryCopy(src + (long)y * stride, d0 + (long)y * l * 4, (long)l * 4, l * 4);
                return;
            }
            int plusGrande = 0;
            for (int i = 0; i < nS; i++)
            {
                if (sNb[i] > sNb[plusGrande]) plusGrande = i;
                sCoul[i] = (int)(sSom[i * 3] / sNb[i]) << 16 | (int)(sSom[i * 3 + 1] / sNb[i]) << 8 | (int)(sSom[i * 3 + 2] / sNb[i]);
                CouleursSurface(i);
            }
            FondPrincipal = sNb[plusGrande] >= NB / 10 ? plusGrande : -1;

            // 3. surface la plus proche de chaque bloc non uni (propagée de proche en proche)
            Array.Copy(bSurf, bProche, NB);
            for (int it = 0; it < 12; it++)
            {
                bool change = false;
                Array.Copy(bProche, bTmp, NB);
                for (int by = 0; by < BH; by++)
                    for (int bx = 0; bx < BW; bx++)
                    {
                        int k = by * BW + bx;
                        if (bTmp[k] >= 0) continue;
                        short v = -1;
                        if (by > 0 && bTmp[k - BW] >= 0) v = bTmp[k - BW];
                        else if (bx > 0 && bTmp[k - 1] >= 0) v = bTmp[k - 1];
                        else if (by < BH - 1 && bTmp[k + BW] >= 0) v = bTmp[k + BW];
                        else if (bx < BW - 1 && bTmp[k + 1] >= 0) v = bTmp[k + 1];
                        if (v >= 0) { bProche[k] = v; change = true; }
                    }
                if (!change) break;
            }
            for (int k = 0; k < NB; k++) if (bProche[k] < 0) bProche[k] = (short)plusGrande;

            // 4. chaque pixel des blocs non unis : surface, encre ou image
            Parallel.For(0, BH, by =>
            {
                byte* s0 = (byte*)sp;
                int* cand = stackalloc int[9]; int* cc = stackalloc int[9]; int* nb = stackalloc int[9]; int* t = stackalloc int[B * B];
                fixed (byte* L = lab, E = enc)
                {
                    int y0 = by * B, y1 = Math.Min(H, y0 + B);
                    for (int bx = 0; bx < BW; bx++)
                    {
                        int k = by * BW + bx, x0 = bx * B, x1 = Math.Min(W, x0 + B);
                        if (bType[k] == 0)
                        {
                            byte v = (byte)bSurf[k];
                            for (int y = y0; y < y1; y++)
                            {
                                byte* l2 = L + (long)y * W + x0, e = E + (long)y * W + x0;
                                for (int x = x0; x < x1; x++) { *l2++ = v; *e++ = 0; }
                            }
                            continue;
                        }
                        if (bType[k] == 3)   // dégradé : tout en image
                        {
                            for (int y = y0; y < y1; y++)
                            {
                                byte* l2 = L + (long)y * W + x0, e = E + (long)y * W + x0;
                                for (int x = x0; x < x1; x++) { *l2++ = Img; *e++ = 0; }
                            }
                            bType[k] = 2; bPart[k] = 0; bEncre[k] = 0; bInk[k] = 0;
                            continue;
                        }
                        int nc = 0;
                        for (int dy = -1; dy <= 1; dy++)
                            for (int dx = -1; dx <= 1; dx++)
                            {
                                int ax = bx + dx, ay = by + dy;
                                if (ax < 0 || ay < 0 || ax >= BW || ay >= BH) continue;
                                int sv = bProche[ay * BW + ax];
                                bool deja = false;
                                for (int i = 0; i < nc; i++) if (cand[i] == sv) { deja = true; break; }
                                if (!deja) { cand[nc] = sv; cc[nc] = sCoul[sv]; nb[nc] = 0; nc++; }
                            }
                        int nEnc = 0, nSurf = 0, n = 0;
                        for (int y = y0; y < y1; y++)
                        {
                            byte* p = s0 + (long)y * stride + x0 * 4;
                            for (int x = x0; x < x1; x++, p += 4, n++)
                            {
                                int c = p[2] << 16 | p[1] << 8 | p[0];
                                int b1 = -1, d1 = 999, b2 = -1, d2 = 999;
                                for (int i = 0; i < nc; i++)
                                {
                                    int dd = MaxAbs(c, cc[i]);
                                    if (dd < d1) { b2 = b1; d2 = d1; b1 = i; d1 = dd; }
                                    else if (dd < d2) { b2 = i; d2 = dd; }
                                }
                                int w = d1 <= TolPix ? b1 : b2 >= 0 ? Melange(c, cc[b1], cc[b2], b1, b2) : -1;
                                t[n] = w >= 0 && d1 > TolPix ? w | 32 : w;   // 32 : pixel de lissage entre deux surfaces
                                if (w >= 0) { nb[w]++; nSurf++; } else nEnc++;
                            }
                        }
                        int si = -1, sm = 0;
                        for (int i = 0; i < nc; i++) if (nb[i] > sm) { sm = nb[i]; si = i; }
                        if (si < 0) { si = 0; for (int i = 0; i < nc; i++) if (cand[i] == bProche[k]) si = i; }
                        int S = cc[si], sR = S >> 16 & 255, sG = S >> 8 & 255, sB = S & 255;
                        // une autre surface que la principale du bloc doit être exacte (sinon : motifs, ombres, lissage)
                        n = 0;
                        for (int y = y0; y < y1; y++)
                        {
                            byte* p = s0 + (long)y * stride + x0 * 4;
                            for (int x = x0; x < x1; x++, p += 4, n++)
                            {
                                int w = t[n];
                                if (w < 0 || (w & 32) != 0 || w == si) continue;
                                int c = p[2] << 16 | p[1] << 8 | p[0];
                                if (MaxAbs(c, cc[w]) <= 5) continue;
                                nb[w]--;
                                if (MaxAbs(c, S) <= TolPix) { t[n] = si; nb[si]++; }
                                else { t[n] = -1; nSurf--; nEnc++; }
                            }
                        }
                        int dI = 0, I = S, mnr = 255, mng = 255, mnb = 255, mxr = 0, mxg = 0, mxb = 0;
                        if (nEnc > 0)
                        {
                            n = 0;
                            for (int y = y0; y < y1; y++)
                            {
                                byte* p = s0 + (long)y * stride + x0 * 4;
                                for (int x = x0; x < x1; x++, p += 4, n++)
                                {
                                    if (t[n] >= 0) continue;
                                    int r = p[2], g = p[1], b = p[0];
                                    int dd = Math.Max(Math.Abs(r - sR), Math.Max(Math.Abs(g - sG), Math.Abs(b - sB)));
                                    if (dd > dI) { dI = dd; I = r << 16 | g << 8 | b; }
                                    if (r < mnr) mnr = r; if (r > mxr) mxr = r;
                                    if (g < mng) mng = g; if (g > mxg) mxg = g;
                                    if (b < mnb) mnb = b; if (b > mxb) mxb = b;
                                }
                            }
                        }
                        int total = n, etendue = nEnc > 0 ? Math.Max(mxr - mnr, Math.Max(mxg - mng, mxb - mnb)) : 0;
                        int vr = (I >> 16 & 255) - sR, vg = (I >> 8 & 255) - sG, vb = (I & 255) - sB;
                        float inv = 1f / Math.Max(1, vr * vr + vg * vg + vb * vb);
                        // pixels de lissage du texte pris pour une autre surface grise voisine : ce sont de l'encre
                        if (nEnc > 0 && dI > 40)
                        {
                            float tolm = Math.Max(10f, 0.15f * dI);
                            n = 0;
                            for (int y = y0; y < y1; y++)
                            {
                                byte* p = s0 + (long)y * stride + x0 * 4;
                                for (int x = x0; x < x1; x++, p += 4, n++)
                                {
                                    int w = t[n];
                                    if (w < 0) continue;
                                    w &= 31;
                                    if (w == si || nb[w] * 4 >= total) continue;
                                    float pr = p[2] - sR, pg = p[1] - sG, pb = p[0] - sB;
                                    float a = (pr * vr + pg * vg + pb * vb) * inv;
                                    if (a <= 0.05f || a >= 0.95f) continue;
                                    if (Math.Abs(pr - a * vr) > tolm || Math.Abs(pg - a * vg) > tolm || Math.Abs(pb - a * vb) > tolm) continue;
                                    t[n] = -1; nb[w]--; nSurf--; nEnc++;
                                }
                            }
                        }
                        // le texte va de la surface à sa couleur (lissage compris) ; une photo part dans tous les sens
                        int inexpl = 0;
                        if (nEnc > 0)
                        {
                            float tol = 0.3f * dI + 16;
                            // texte ClearType (franges colorées) : chaque canal reste entre la surface et l'encre
                            bool clearType = nSurf * 100 >= total * 15;
                            int Ir = I >> 16 & 255, Ig = I >> 8 & 255, Ib = I & 255;
                            int r0 = Math.Min(sR, Ir) - 12, r1 = Math.Max(sR, Ir) + 12, g0 = Math.Min(sG, Ig) - 12, g1 = Math.Max(sG, Ig) + 12, c0 = Math.Min(sB, Ib) - 12, c1 = Math.Max(sB, Ib) + 12;
                            n = 0;
                            for (int y = y0; y < y1; y++)
                            {
                                byte* p = s0 + (long)y * stride + x0 * 4;
                                for (int x = x0; x < x1; x++, p += 4, n++)
                                {
                                    if (t[n] >= 0) continue;
                                    float pr = p[2] - sR, pg = p[1] - sG, pb = p[0] - sB;
                                    float a = (pr * vr + pg * vg + pb * vb) * inv;
                                    a = a < 0 ? 0 : a > 1 ? 1 : a;
                                    if (Math.Abs(pr - a * vr) > tol || Math.Abs(pg - a * vg) > tol || Math.Abs(pb - a * vb) > tol)
                                    {
                                        if (clearType && p[2] >= r0 && p[2] <= r1 && p[1] >= g0 && p[1] <= g1 && p[0] >= c0 && p[0] <= c1) continue;
                                        inexpl++;
                                    }
                                }
                            }
                        }
                        bool image = inexpl * 100 >= total * 30 || (nSurf * 10 < total && nEnc * 10 >= total * 8 && etendue > 48);
                        bType[k] = (byte)(image ? 2 : 1);
                        bPart[k] = (byte)nSurf;
                        float force = Rampe(dI, 16, 76) * 255;
                        if (!image)
                        {
                            // couleur de l'encre, canal par canal : la valeur la plus loin de la surface
                            // (ClearType colore les bords des lettres, mais chaque canal finit par atteindre la vraie couleur)
                            int er = sR, eg = sG, eb = sB;
                            n = 0;
                            for (int y = y0; y < y1; y++)
                            {
                                byte* p = s0 + (long)y * stride + x0 * 4;
                                for (int x = x0; x < x1; x++, p += 4, n++)
                                {
                                    if (t[n] >= 0) continue;
                                    if (Math.Abs(p[2] - sR) > Math.Abs(er - sR)) er = p[2];
                                    if (Math.Abs(p[1] - sG) > Math.Abs(eg - sG)) eg = p[1];
                                    if (Math.Abs(p[0] - sB) > Math.Abs(eb - sB)) eb = p[0];
                                }
                            }
                            int ie = er << 16 | eg << 8 | eb, neutre = CouleurEncre(ie, S, true);
                            bEncre[k] = CouleurEncre(ie, S);
                            bNeutre[k] = neutre;
                            bInk[k] = (byte)(nEnc == 0 ? 0 : bEncre[k] != neutre ? 2 : 1);
                        }
                        else { bEncre[k] = 0; bInk[k] = 0; }
                        byte sidx = (byte)cand[si];
                        n = 0;
                        for (int y = y0; y < y1; y++)
                        {
                            byte* p = s0 + (long)y * stride + x0 * 4;
                            byte* l2 = L + (long)y * W + x0, e = E + (long)y * W + x0;
                            for (int x = x0; x < x1; x++, p += 4, n++, l2++, e++)
                            {
                                int w = t[n];
                                if (w >= 0) { *l2 = (byte)cand[w & 31]; *e = 0; }
                                else if (image) { *l2 = Img; *e = 0; }
                                else
                                {
                                    float a = ((p[2] - sR) * vr + (p[1] - sG) * vg + (p[0] - sB) * vb) * inv;
                                    a = a < 0 ? 0 : a > 1 ? 1 : a;
                                    *l2 = sidx; *e = (byte)(a * force);
                                }
                            }
                        }
                    }
                }
            });

            // 4 bis. une lettre colorée au milieu d'un texte neutre vient du lissage ClearType : elle reprend la couleur de ses voisines
            //        (et on compte le texte posé sur chaque surface : le noir d'une vidéo n'en porte pas)
            Array.Clear(sTexte, 0, MaxSurf);
            for (int k = 0; k < NB; k++)
            {
                if (bInk[k] != 0 && bType[k] == 1 && bProche[k] >= 0 && bArete[k] >= 40) sTexte[bProche[k]]++;
                if (bInk[k] != 2 || bType[k] != 1) continue;
                int bx = k % BW, by = k / BW, vifs = 0, neutres = 0;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int x = bx + dx, y = by + dy;
                        if ((dx | dy) == 0 || x < 0 || y < 0 || x >= BW || y >= BH) continue;
                        int j = y * BW + x;
                        if (bType[j] != 1) continue;
                        if (bInk[j] == 2) vifs++; else if (bInk[j] == 1) neutres++;
                    }
                if (neutres > 2 * vifs) bEncre[k] = bNeutre[k];
            }

            // 5. images (photos, miniatures, vidéos) : rectangles remplis d'après les blocs d'image voisins
            Trous.Clear();
            Array.Clear(bVu, 0, NB); Array.Clear(bRemplir, 0, NB);
            bool remplir = false;
            for (int k0 = 0; k0 < NB; k0++)
            {
                if (bType[k0] != 2 || bVu[k0] != 0) continue;
                int haut = 0, nbc = 0, gx = BW, dx1 = -1, hy = BH, by1 = -1;
                pile[haut++] = k0; bVu[k0] = 1;
                while (haut > 0)
                {
                    int k = pile[--haut]; nbc++;
                    int bx = k % BW, by = k / BW;
                    if (bx < gx) gx = bx; if (bx > dx1) dx1 = bx; if (by < hy) hy = by; if (by > by1) by1 = by;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int ax = bx + dx, ay = by + dy;
                            if (ax < 0 || ay < 0 || ax >= BW || ay >= BH) continue;
                            int kk = ay * BW + ax;
                            if (bType[kk] == 2 && bVu[kk] == 0) { bVu[kk] = 1; pile[haut++] = kk; }
                        }
                }
                if (nbc < 3) continue;
                // la photo continue tant que la rangée voisine n'est pas faite d'interface (fond, surfaces courantes, texte)
                for (int pas = 0; pas < 40; pas++)
                {
                    bool grandit = false;
                    if (gx > 0 && !RangeeUI(gx - 1, hy, gx - 1, by1)) { gx--; grandit = true; }
                    if (dx1 < BW - 1 && !RangeeUI(dx1 + 1, hy, dx1 + 1, by1)) { dx1++; grandit = true; }
                    if (hy > 0 && !RangeeUI(gx, hy - 1, dx1, hy - 1)) { hy--; grandit = true; }
                    if (by1 < BH - 1 && !RangeeUI(gx, by1 + 1, dx1, by1 + 1)) { by1++; grandit = true; }
                    if (!grandit) break;
                }
                int aire = (dx1 - gx + 1) * (by1 - hy + 1);
                if (nbc * 100 < aire * 12) continue;
                remplir = true;
                for (int by = hy; by <= by1; by++)
                    for (int bx = gx; bx <= dx1; bx++)
                    {
                        int k = by * BW + bx;
                        bool bord = by == hy || by == by1 || bx == gx || bx == dx1;
                        if (!bord) bRemplir[k] = 1;
                        else if (bRemplir[k] == 0)   // bloc juste à l'extérieur : sa surface reste surface (coins arrondis, marges)
                        {
                            bRemplir[k] = 2;
                            int ex = bx == gx ? bx - 1 : bx == dx1 ? bx + 1 : bx, ey = by == hy ? by - 1 : by == by1 ? by + 1 : by;
                            if (by == hy || by == by1) ex = bx;
                            bExt[k] = ex >= 0 && ey >= 0 && ex < BW && ey < BH ? ey * BW + ex : -1;
                        }
                    }
                if ((long)aire * B * B >= (long)W * H * 6 / 100 && (dx1 - gx + 1) * B >= 160)
                    Trous.Add(new Natif.RECT { Left = gx * B, Top = hy * B, Right = Math.Min(W, (dx1 + 1) * B), Bottom = Math.Min(H, (by1 + 1) * B) });
            }
            // 5 bis. vignettes et vidéos : objets pleins posés sur le fond principal, au format d'une image (16:9, portrait,
            //        carré), faits de plusieurs couleurs ou de blocs d'image → entièrement en image, même un dessin à grands
            //        aplats (échiquier, dessin animé) que le reste du calcul prendrait pour des boutons
            if (FondPrincipal >= 0)
            {
                Array.Clear(bDeg, 0, NB);
                for (int k0 = 0; k0 < NB; k0++)
                {
                    if (bDeg[k0] != 0 || EstFond(k0)) continue;
                    int lus = 0, fin = 0, gx = BW, dx = -1, hy = BH, by1 = -1, nImg = 0, nVif = 0, nUni = 0;
                    pile[fin++] = k0; bDeg[k0] = 1;
                    while (lus < fin)
                    {
                        int k = pile[lus++], bx = k % BW, by = k / BW;
                        if (bx < gx) gx = bx; if (bx > dx) dx = bx; if (by < hy) hy = by; if (by > by1) by1 = by;
                        if (bType[k] == 2) nImg++;
                        else if (bType[k] == 0) { nUni++; sCompte[bSurf[k]]++; }
                        else if (bInk[k] == 2) nVif++;
                        if (by > 0 && bDeg[k - BW] == 0 && !EstFond(k - BW)) { bDeg[k - BW] = 1; pile[fin++] = k - BW; }
                        if (by < BH - 1 && bDeg[k + BW] == 0 && !EstFond(k + BW)) { bDeg[k + BW] = 1; pile[fin++] = k + BW; }
                        if (bx > 0 && bDeg[k - 1] == 0 && !EstFond(k - 1)) { bDeg[k - 1] = 1; pile[fin++] = k - 1; }
                        if (bx < BW - 1 && bDeg[k + 1] == 0 && !EstFond(k + 1)) { bDeg[k + 1] = 1; pile[fin++] = k + 1; }
                    }
                    int dom = 0;
                    for (int i = 0; i < fin; i++)
                    {
                        int k = pile[i];
                        if (bType[k] == 0) { int s = bSurf[k]; if (sCompte[s] > dom) dom = sCompte[s]; sCompte[s] = 0; }
                    }
                    int lc = dx - gx + 1, hc = by1 - hy + 1, aireC = lc * hc;
                    if (lc < 6 || hc < 5 || lc * 10 < hc * 4 || lc * 10 > hc * 26) continue;   // format d'image (0,4 à 2,6)
                    if (fin * 100 < aireC * 85 || aireC * 2 > NB) continue;                    // plein, pas un grand panneau
                    if ((nImg + nVif + nUni - dom) * 100 < aireC * 15) continue;               // plusieurs couleurs ou de l'image
                    remplir = true;
                    // le tour de la vignette garde les pixels du fond (coins arrondis) ; pas plus loin : le titre est juste dessous
                    int ga = gx, da = dx, ha = hy, ba = by1;
                    for (int by = ha; by <= ba; by++)
                        for (int bx = ga; bx <= da; bx++)
                        {
                            int k = by * BW + bx;
                            bool bord = by == ha || by == ba || bx == ga || bx == da;
                            if (!bord) bRemplir[k] = 1;
                            else if (bRemplir[k] == 0)
                            {
                                bRemplir[k] = 2;
                                int ex = bx == ga ? bx - 1 : bx == da ? bx + 1 : bx, ey = by == ha ? by - 1 : by == ba ? by + 1 : by;
                                if (by == ha || by == ba) ex = bx;
                                bExt[k] = ex >= 0 && ey >= 0 && ex < BW && ey < BH ? ey * BW + ex : -1;
                            }
                        }
                }
            }

            if (remplir)   // trous entre deux rectangles d'une même photo
                for (int it = 0; it < 2; it++)
                    for (int by = 1; by < BH - 1; by++)
                        for (int bx = 1; bx < BW - 1; bx++)
                        {
                            int k = by * BW + bx;
                            if (bRemplir[k] != 1 && bRemplir[k - 1] != 0 && bRemplir[k + 1] != 0 && bRemplir[k - BW] != 0 && bRemplir[k + BW] != 0) bRemplir[k] = 1;
                        }
            if (remplir)
                Parallel.For(0, BH, by =>
                {
                    fixed (byte* L = lab, E = enc)
                    {
                        int y0 = by * B, y1 = Math.Min(H, y0 + B);
                        for (int bx = 0; bx < BW; bx++)
                        {
                            int k = by * BW + bx, r = bRemplir[k];
                            if (r == 0) continue;
                            int ke = r == 2 ? bExt[k] : -1;
                            int ext = ke >= 0 && bRemplir[ke] == 0 ? bProche[ke] : -1;   // l'extérieur fait-il partie d'une autre photo ?
                            int x0 = bx * B, x1 = Math.Min(W, x0 + B);
                            for (int y = y0; y < y1; y++)
                            {
                                byte* l2 = L + (long)y * W + x0, e = E + (long)y * W + x0;
                                for (int x = x0; x < x1; x++, l2++, e++)
                                {
                                    if (ext >= 0 && *l2 == ext && *e == 0) continue;
                                    *l2 = Img; *e = 0;
                                }
                            }
                        }
                    }
                });

            // 6. rendu : surfaces, encre, contours ; lumière émise accumulée à demi-taille pour le halo
            Array.Clear(e2, 0, e2.Length);
            var motif = d.Motif;
            float fm = (float)d.ForceMotif, im = (float)d.Images, lt = (float)d.LueurTexte * 0.25f, tr = (float)d.Traits;
            bool bordure = d.Bordure;
            // les parties sombres des images prennent le même bleu nuit que le fond (pas de marches entre image et fond)
            int fo = FondPrincipal >= 0 ? FondPrincipal : plusGrande, foC = sCoul[fo], foR = sRendu[fo];
            float shR = (foR >> 16 & 255) - (foC >> 16 & 255), shG = (foR >> 8 & 255) - (foC >> 8 & 255), shB = (foR & 255) - (foC & 255);
            Parallel.For(0, H2, y2 =>
            {
                byte* s0 = (byte*)sp;
                fixed (byte* L = lab, E = enc, D = dst)
                fixed (float* em = e2)
                {
                    for (int y = y2 * 2; y < Math.Min(H, y2 * 2 + 2); y++)
                    {
                        byte* p = s0 + (long)y * stride;
                        byte* o = D + (long)y * W * 4;
                        byte* l2 = L + (long)y * W, e = E + (long)y * W;
                        float* er = em + (long)y2 * W2 * 3;
                        for (int x = 0; x < W; x++, p += 4, o += 4, l2++, e++)
                        {
                            int La = *l2;
                            float r, g, b, ar = 0, ag = 0, ab = 0;
                            if (La == Img)
                            {
                                r = p[2] * im; g = p[1] * im; b = p[0] * im;
                                int ec = Math.Max(Math.Abs(p[2] - (foC >> 16 & 255)), Math.Max(Math.Abs(p[1] - (foC >> 8 & 255)), Math.Abs(p[0] - (foC & 255))));
                                if (ec < 48) { float w = 1 - ec / 48f; r += shR * w; g += shG * w; b += shB * w; }
                            }
                            else
                            {
                                int sc = sRendu[La];
                                r = sc >> 16 & 255; g = sc >> 8 & 255; b = sc & 255;
                                if (*e < 255)   // petites variations gardées (dégradés, ombres, lissage) : pas de marches avec les images
                                {
                                    int so = sCoul[La]; float kd = 1 - *e / 255f;
                                    r += (p[2] - (so >> 16 & 255)) * kd; g += (p[1] - (so >> 8 & 255)) * kd; b += (p[0] - (so & 255)) * kd;
                                }
                                if (motif != null && La == FondPrincipal)
                                {
                                    int m = motif.Px[(y % motif.H) * motif.L + x % motif.L];
                                    r += (m >> 16 & 255) * fm; g += (m >> 8 & 255) * fm; b += (m & 255) * fm;
                                }
                                int ev = *e;
                                if (ev > 0)
                                {
                                    int nc = bEncre[(y >> 3) * BW + (x >> 3)];
                                    float a = ev / 255f, nr = nc >> 16 & 255, ng = nc >> 8 & 255, nb2 = nc & 255;
                                    r += (nr - r) * a; g += (ng - g) * a; b += (nb2 - b) * a;
                                    ar = nr * a * lt; ag = ng * a * lt; ab = nb2 * a * lt;
                                }
                            }
                            // contour : étiquette différente d'un voisin, et vrai saut de couleur dans l'image
                            int ov = -1; long dec = 0;
                            if (x + 1 < W && l2[1] != La) { ov = l2[1]; dec = 4; }
                            else if (x > 0 && l2[-1] != La) { ov = l2[-1]; dec = -4; }
                            else if (y + 1 < H && l2[W] != La) { ov = l2[W]; dec = stride; }
                            else if (y > 0 && l2[-W] != La) { ov = l2[-W]; dec = -stride; }
                            if (ov >= 0)
                            {
                                byte* q = p + dec;
                                int saut = Math.Max(Math.Abs(p[0] - q[0]), Math.Max(Math.Abs(p[1] - q[1]), Math.Abs(p[2] - q[2])));
                                float s;
                                int lc;
                                if (La != Img && ov != Img)
                                {
                                    int ecart = MaxAbs(sCoul[La], sCoul[ov]);
                                    s = saut * 3 >= ecart ? Rampe(ecart, 6, 24) : 0;
                                    lc = sPoids[La] >= sPoids[ov] ? sTrait[La] : sTrait[ov];
                                }
                                else
                                {
                                    // cadre seulement autour des vraies images (rectangles remplis), pas dans les bouts de photo
                                    int vx = dec == 4 ? x + 1 : dec == -4 ? x - 1 : x, vy = dec == stride ? y + 1 : dec == -stride ? y - 1 : y;
                                    bool rect = bRemplir[(y >> 3) * BW + (x >> 3)] != 0 || bRemplir[(vy >> 3) * BW + (vx >> 3)] != 0;
                                    s = rect && saut >= 10 ? 0.85f : 0; lc = ac1;
                                }
                                s *= tr;
                                if (s > 0)
                                {
                                    float cr = lc >> 16 & 255, cg = lc >> 8 & 255, cb = lc & 255;
                                    r += (cr + (255 - cr) * 0.3f - r) * s; g += (cg + (255 - cg) * 0.3f - g) * s; b += (cb + (255 - cb) * 0.3f - b) * s;
                                    ar += cr * s * 0.25f; ag += cg * s * 0.25f; ab += cb * s * 0.25f;
                                }
                            }
                            if (bordure && (x < 2 || y < 2 || x >= W - 2 || y >= H - 2))
                            {
                                float cr = ac1 >> 16 & 255, cg = ac1 >> 8 & 255, cb = ac1 & 255;
                                r = cr; g = cg; b = cb; ar += cr * 0.25f; ag += cg * 0.25f; ab += cb * 0.25f;
                            }
                            o[0] = (byte)Oct(b); o[1] = (byte)Oct(g); o[2] = (byte)Oct(r); o[3] = 255;
                            if (ar + ag + ab > 0) { float* c = er + (x >> 1) * 3; c[0] += ar; c[1] += ag; c[2] += ab; }
                        }
                    }
                }
            });

            // 7. halo : flou à trois échelles, ajouté à l'image
            if (d.Lueur > 0.01)
            {
                Reduire(e2, W2, H2, e4, W4, H4);
                Reduire(e4, W4, H4, e8, W8, H8);
                Flou(e2, t2, W2, H2, 1, 2);
                Flou(e4, t4, W4, H4, 2, 2);
                Flou(e8, t8, W8, H8, 2, 3);
                Echelle(e4, 0.5f); AjouterAgrandi(e8, W8, H8, e4, W4, H4, 0.28f);
                Echelle(e2, 0.75f); AjouterAgrandi(e4, W4, H4, e2, W2, H2, 1f);
                float k = (float)d.Lueur;
                Parallel.For(0, H, y =>
                {
                    fixed (byte* D = dst) fixed (float* em = e2)
                    {
                        float fy = (y + 0.5f) * 0.5f - 0.5f; int ya = (int)Math.Floor(fy); float ty = fy - ya;
                        int yb = Math.Min(H2 - 1, ya + 1); ya = Math.Max(0, ya);
                        float* ra = em + (long)ya * W2 * 3, rb = em + (long)yb * W2 * 3;
                        byte* o = D + (long)y * W * 4;
                        for (int x = 0; x < W; x++, o += 4)
                        {
                            float fx = (x + 0.5f) * 0.5f - 0.5f; int xa = (int)Math.Floor(fx); float tx = fx - xa;
                            int xb = Math.Min(W2 - 1, xa + 1); xa = Math.Max(0, xa);
                            float* a0 = ra + xa * 3, a1 = ra + xb * 3, b0 = rb + xa * 3, b1 = rb + xb * 3;
                            float vr = (a0[0] + (a1[0] - a0[0]) * tx) * (1 - ty) + (b0[0] + (b1[0] - b0[0]) * tx) * ty;
                            float vg = (a0[1] + (a1[1] - a0[1]) * tx) * (1 - ty) + (b0[1] + (b1[1] - b0[1]) * tx) * ty;
                            float vb = (a0[2] + (a1[2] - a0[2]) * tx) * (1 - ty) + (b0[2] + (b1[2] - b0[2]) * tx) * ty;
                            if (vr + vg + vb < 0.5f) continue;
                            o[2] = (byte)Oct(o[2] + vr * k); o[1] = (byte)Oct(o[1] + vg * k); o[0] = (byte)Oct(o[0] + vb * k);
                        }
                    }
                });
            }

            // 8. neige posée sur le haut des éléments (barres, boutons, images)
            if (d.Neige) Neige(dst);
        }

        // fond principal : ses aplats, et le texte neutre posé dessus
        bool EstFond(int k) => bProche[k] == FondPrincipal && (bType[k] == 0 || bType[k] == 1 && bInk[k] == 1 && bPart[k] >= 32);

        bool Pente(int c, int j)
        {
            if (bType[j] != 0) return false;
            int d = MaxAbs(c, bMoy[j]);
            return d >= 2 && d <= 12;
        }

        bool RangeeUI(int x0, int y0, int x1, int y1)
        {
            int ui = 0, n = 0, courant = Math.Max(16, NB / 40);
            for (int by = y0; by <= y1; by++)
                for (int bx = x0; bx <= x1; bx++, n++)
                {
                    int k = by * BW + bx;
                    if (bType[k] == 0) { int s = bSurf[k]; if (bNet[k] != 0 && MaxAbs(bMoy[k], sAncre[s]) <= 3 && (s == FondPrincipal || sNb[s] >= courant && sTexte[s] >= 2)) ui++; }
                    else if (bType[k] == 1 && bPart[k] >= 10 && bArete[k] >= 40) ui++;   // du vrai texte (net), pas des reflets doux
                }
            return ui * 2 >= n;
        }

        // Pour régler : couleur au hasard par surface, encre en blanc, images en rouge, blocs « image » marqués d'un point jaune
        public byte[] Etiquettes(out int l, out int h)
        {
            l = W; h = H;
            var r = new byte[W * H * 4];
            for (int i = 0; i < W * H; i++)
            {
                int La = lab[i], c;
                if (La == Img) c = 0xD02020;
                else { uint x = (uint)(La * 2654435761u); c = (int)(x >> 8) & 0x7F7F7F | 0x202020; }
                if (enc[i] > 0 && La != Img) c = enc[i] << 16 | enc[i] << 8 | enc[i];
                r[i * 4] = (byte)c; r[i * 4 + 1] = (byte)(c >> 8); r[i * 4 + 2] = (byte)(c >> 16); r[i * 4 + 3] = 255;
            }
            for (int k = 0; k < NB; k++)
                if (bType[k] == 2) { int i = ((k / BW) * B + 3) * W + (k % BW) * B + 3; if (i < W * H) { r[i * 4] = 0; r[i * 4 + 1] = 255; r[i * 4 + 2] = 255; } }
            return r;
        }

        void CouleursSurface(int i)
        {
            int c = sCoul[i];
            float r = c >> 16 & 255, g = c >> 8 & 255, b = c & 255;
            float lum = (0.3f * r + 0.59f * g + 0.11f * b) / 255f;
            Hsv(r, g, b, out float h, out float s, out float v);
            float k = 0.55f + 0.75f * lum, te = (float)d.Teinte;
            float fr = nuitR * k + r * te, fg = nuitG * k + g * te, fb = nuitB * k + b * te;
            float vif = d.Couleurs ? Rampe(s, 0.35f, 0.6f) * Rampe(v, 0.25f, 0.5f) : 0;
            if (vif > 0)
            {
                Rgb(h, Math.Min(1, s * 1.05f), 0.30f, out float dr, out float dg, out float db);
                fr += (dr - fr) * 0.65f * vif; fg += (dg - fg) * 0.65f * vif; fb += (db - fb) * 0.65f * vif;
            }
            sRendu[i] = Paquet(fr, fg, fb);
            if (d.Couleurs && s > 0.3f && v > 0.25f) sTrait[i] = Vif(h, 0.9f);
            else
            {
                float t = Rampe(lum, 0.1f, 0.6f);
                sTrait[i] = Paquet((ac1 >> 16 & 255) * t + (ac2 >> 16 & 255) * (1 - t), (ac1 >> 8 & 255) * t + (ac2 >> 8 & 255) * (1 - t), (ac1 & 255) * t + (ac2 & 255) * (1 - t));
            }
            sPoids[i] = lum + s * 0.8f;
        }

        void Neige(byte[] dst)
        {
            int cn = Paquet(d.CouleurNeige);
            float nr = cn >> 16 & 255, ng = cn >> 8 & 255, nb = cn & 255;
            Parallel.For(0, (W + 63) / 64, bande =>
            {
                int xa = bande * 64, xb = Math.Min(W, xa + 64);
                int* cpt = stackalloc int[64]; int* tot = stackalloc int[64];
                for (int i = 0; i < 64; i++) cpt[i] = 0;
                fixed (byte* L = lab, E = enc, D = dst)
                {
                    for (int y = H - 2; y >= 1; y--)
                    {
                        byte* l2 = L + (long)y * W, e = E + (long)y * W;
                        for (int x = xa; x < xb; x++)
                        {
                            int j = x - xa, dessous = l2[x + W];
                            if (cpt[j] == 0 && x >= 4 && x < W - 4 && dessous != l2[x] && dessous != FondPrincipal && e[x + W] == 0
                                && bRemplir[(y >> 3) * BW + (x >> 3)] == 0 && (dessous != Img || bRemplir[((y + 1) >> 3) * BW + (x >> 3)] != 0)
                                && l2[x + W - 4] == dessous && l2[x + W + 4] == dessous && l2[x - 4] == l2[x] && l2[x + 4] == l2[x])
                            {
                                double hh = 4.5 + 1.8 * Math.Sin(x * 0.19) + 1.2 * Math.Sin(x * 0.071 + 1.7);
                                cpt[j] = tot[j] = Math.Max(2, Math.Min(8, (int)Math.Round(hh)));
                            }
                            if (cpt[j] > 0)
                            {
                                float a = cpt[j] == tot[j] ? 0.55f : cpt[j] == 1 ? 0.7f : 1f;
                                float ombre = 1 - 0.12f * (tot[j] - cpt[j]) / tot[j];
                                byte* o = D + ((long)y * W + x) * 4;
                                o[2] = (byte)Oct(o[2] + (nr * ombre - o[2]) * a);
                                o[1] = (byte)Oct(o[1] + (ng * ombre - o[1]) * a);
                                o[0] = (byte)Oct(o[0] + (nb - o[0]) * a);
                                cpt[j]--;
                            }
                        }
                    }
                }
            });
        }

        static void Echelle(float[] a, float k) { for (int i = 0; i < a.Length; i++) a[i] *= k; }

        static void Reduire(float[] s, int w, int h, float[] dd, int w2, int h2)
        {
            Parallel.For(0, h2, y =>
            {
                int ya = Math.Min(h - 1, 2 * y) * w, yb = Math.Min(h - 1, 2 * y + 1) * w;
                for (int x = 0; x < w2; x++)
                {
                    int xa = Math.Min(w - 1, 2 * x), xb = Math.Min(w - 1, 2 * x + 1);
                    for (int c = 0; c < 3; c++)
                        dd[(y * w2 + x) * 3 + c] = 0.25f * (s[(ya + xa) * 3 + c] + s[(ya + xb) * 3 + c] + s[(yb + xa) * 3 + c] + s[(yb + xb) * 3 + c]);
                }
            });
        }

        // moyenne glissante de rayon r, horizontale puis verticale, « passes » fois (presque un flou gaussien)
        static void Flou(float[] a, float[] tmp, int w, int h, int r, int passes)
        {
            float inv = 1f / (2 * r + 1);
            for (int ps = 0; ps < passes; ps++)
            {
                Parallel.For(0, h, y =>
                {
                    int ligne = y * w * 3;
                    for (int c = 0; c < 3; c++)
                    {
                        float s = 0;
                        for (int xx = -r; xx <= r; xx++) s += a[ligne + Math.Max(0, Math.Min(w - 1, xx)) * 3 + c];
                        for (int x = 0; x < w; x++)
                        {
                            tmp[ligne + x * 3 + c] = s * inv;
                            s += a[ligne + Math.Min(w - 1, x + r + 1) * 3 + c] - a[ligne + Math.Max(0, x - r) * 3 + c];
                        }
                    }
                });
                Parallel.For(0, w, x =>
                {
                    for (int c = 0; c < 3; c++)
                    {
                        float s = 0;
                        for (int yy = -r; yy <= r; yy++) s += tmp[(Math.Max(0, Math.Min(h - 1, yy)) * w + x) * 3 + c];
                        for (int y = 0; y < h; y++)
                        {
                            a[(y * w + x) * 3 + c] = s * inv;
                            s += tmp[(Math.Min(h - 1, y + r + 1) * w + x) * 3 + c] - tmp[(Math.Max(0, y - r) * w + x) * 3 + c];
                        }
                    }
                });
            }
        }

        // ajoute k fois l'image « petit » agrandie deux fois (bilinéaire) à « grand »
        static void AjouterAgrandi(float[] petit, int ws, int hs, float[] grand, int wb, int hb, float k)
        {
            Parallel.For(0, hb, y =>
            {
                float fy = (y + 0.5f) * 0.5f - 0.5f; int ya = (int)Math.Floor(fy); float ty = fy - ya;
                int yb = Math.Min(hs - 1, ya + 1); ya = Math.Max(0, ya);
                for (int x = 0; x < wb; x++)
                {
                    float fx = (x + 0.5f) * 0.5f - 0.5f; int xa = (int)Math.Floor(fx); float tx = fx - xa;
                    int xb = Math.Min(ws - 1, xa + 1); xa = Math.Max(0, xa);
                    for (int c = 0; c < 3; c++)
                    {
                        float a0 = petit[(ya * ws + xa) * 3 + c], a1 = petit[(ya * ws + xb) * 3 + c];
                        float b0 = petit[(yb * ws + xa) * 3 + c], b1 = petit[(yb * ws + xb) * 3 + c];
                        grand[(y * wb + x) * 3 + c] += k * ((a0 + (a1 - a0) * tx) * (1 - ty) + (b0 + (b1 - b0) * tx) * ty);
                    }
                }
            });
        }
    }
}
