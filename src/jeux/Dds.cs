using System;
using System.IO;

namespace PacksDeTextures
{
    /// <summary>
    /// Fichiers DDS (textures de jeux, aussi en « .tex » chez Roblox) : lecture et écriture des formats courants
    /// (BC1/DXT1, BC2/DXT3, BC3/DXT5, BC4, BC5, non compressé 24/32 bits, en-tête DX10 pour ceux-là).
    /// Pour remplacer une texture, on garde l'en-tête de l'original octet pour octet (taille, format, mipmaps) et on
    /// recalcule seulement les pixels : le jeu reçoit un fichier de la même forme que le sien.
    /// </summary>
    public static class Dds
    {
        public sealed class Entete
        {
            public int Largeur, Hauteur, Mips, TailleEntete;
            public string Format = "";      // DXT1, DXT3, DXT5, BC4, BC5, RGB (non compressé)
            public bool Cube, Volume;
            public int Bits;
            public uint MasqueR, MasqueG, MasqueB, MasqueA;
            public bool Bloc => Format == "DXT1" || Format == "DXT3" || Format == "DXT5" || Format == "BC4" || Format == "BC5";
            public int OctetsBloc => (Format == "DXT1" || Format == "BC4") ? 8 : 16;
        }

        static uint U32(byte[] d, int i) => BitConverter.ToUInt32(d, i);

        public static Entete LireEntete(byte[] d)
        {
            if (d.Length < 128 || d[0] != 'D' || d[1] != 'D' || d[2] != 'S' || d[3] != ' ') throw new InvalidDataException("pas un fichier DDS");
            var e = new Entete();
            uint flags = U32(d, 8);
            e.Hauteur = (int)U32(d, 12);
            e.Largeur = (int)U32(d, 16);
            e.Mips = (flags & 0x20000) != 0 ? Math.Max(1, (int)U32(d, 28)) : 1;
            uint pfFlags = U32(d, 80);
            uint fourcc = U32(d, 84);
            e.Bits = (int)U32(d, 88);
            e.MasqueR = U32(d, 92); e.MasqueG = U32(d, 96); e.MasqueB = U32(d, 100); e.MasqueA = U32(d, 104);
            uint caps2 = U32(d, 112);
            e.Cube = (caps2 & 0x200) != 0;
            e.Volume = (caps2 & 0x200000) != 0;
            e.TailleEntete = 128;
            if ((pfFlags & 0x4) != 0)
            {
                string cc = new string(new[] { (char)(fourcc & 0xFF), (char)((fourcc >> 8) & 0xFF), (char)((fourcc >> 16) & 0xFF), (char)(fourcc >> 24) });
                switch (cc)
                {
                    case "DXT1": e.Format = "DXT1"; break;
                    case "DXT2": case "DXT3": e.Format = "DXT3"; break;
                    case "DXT4": case "DXT5": e.Format = "DXT5"; break;
                    case "ATI1": case "BC4U": e.Format = "BC4"; break;
                    case "ATI2": case "BC5U": e.Format = "BC5"; break;
                    case "DX10":
                        e.TailleEntete = 148;
                        uint dxgi = U32(d, 128);
                        uint dim = U32(d, 132);
                        uint misc = U32(d, 136);
                        if ((misc & 0x4) != 0) e.Cube = true;
                        if (dim == 4) e.Volume = true;
                        switch (dxgi)
                        {
                            case 71: case 72: e.Format = "DXT1"; break;
                            case 74: case 75: e.Format = "DXT3"; break;
                            case 77: case 78: e.Format = "DXT5"; break;
                            case 80: e.Format = "BC4"; break;
                            case 83: e.Format = "BC5"; break;
                            case 28: case 29: e.Format = "RGB"; e.Bits = 32; e.MasqueR = 0xFF; e.MasqueG = 0xFF00; e.MasqueB = 0xFF0000; e.MasqueA = 0xFF000000; break;
                            case 87: case 91: e.Format = "RGB"; e.Bits = 32; e.MasqueR = 0xFF0000; e.MasqueG = 0xFF00; e.MasqueB = 0xFF; e.MasqueA = 0xFF000000; break;
                            default: e.Format = "DXGI " + dxgi; break;
                        }
                        break;
                    default: e.Format = cc; break;
                }
            }
            else if ((pfFlags & 0x40) != 0 || (pfFlags & 0x20000) != 0 || (pfFlags & 0x2) != 0)
            {
                e.Format = "RGB"; // RGB, luminance ou alpha seul : décrits par des masques
                if ((pfFlags & 0x20000) != 0) { e.MasqueG = e.MasqueB = e.MasqueR; } // luminance
                if ((pfFlags & 0x1) == 0 && (pfFlags & 0x2) == 0) e.MasqueA = 0;
            }
            if (e.Format == "RGB" && e.Bits != 8 && e.Bits != 16 && e.Bits != 24 && e.Bits != 32) e.Format = "RGB" + e.Bits;
            return e;
        }

        public static bool PrisEnCharge(Entete e) =>
            !e.Cube && !e.Volume && (e.Bloc || e.Format == "RGB");

        static int TailleNiveau(Entete e, int l, int h)
        {
            if (e.Bloc) return Math.Max(1, (l + 3) / 4) * Math.Max(1, (h + 3) / 4) * e.OctetsBloc;
            return l * h * (e.Bits / 8);
        }

        // ---------------------------------------------------------------- lecture

        public static Bgra Decoder(byte[] d)
        {
            var e = LireEntete(d);
            if (!PrisEnCharge(e)) throw new NotSupportedException("DDS " + e.Format + (e.Cube ? " (cubemap)" : "") + " non pris en charge");
            var img = new Bgra(e.Largeur, e.Hauteur);
            int pos = e.TailleEntete;
            if (e.Bloc)
            {
                int bl = (e.Largeur + 3) / 4, bh = (e.Hauteur + 3) / 4;
                var px = new byte[64];
                for (int by = 0; by < bh; by++)
                    for (int bx = 0; bx < bl; bx++)
                    {
                        DecoderBloc(e.Format, d, pos, px);
                        pos += e.OctetsBloc;
                        for (int k = 0; k < 16; k++)
                        {
                            int x = bx * 4 + (k & 3), y = by * 4 + (k >> 2);
                            if (x >= e.Largeur || y >= e.Hauteur) continue;
                            Array.Copy(px, k * 4, img.P, (y * e.Largeur + x) * 4, 4);
                        }
                    }
            }
            else
            {
                int oct = e.Bits / 8;
                for (int i = 0; i < e.Largeur * e.Hauteur; i++, pos += oct)
                {
                    uint v = 0;
                    for (int k = 0; k < oct; k++) v |= (uint)d[pos + k] << (8 * k);
                    img.P[i * 4 + 2] = Canal(v, e.MasqueR);
                    img.P[i * 4 + 1] = Canal(v, e.MasqueG);
                    img.P[i * 4] = Canal(v, e.MasqueB);
                    img.P[i * 4 + 3] = e.MasqueA == 0 ? (byte)255 : Canal(v, e.MasqueA);
                }
            }
            return img;
        }

        static byte Canal(uint v, uint masque)
        {
            if (masque == 0) return 0;
            int dec = 0; while (((masque >> dec) & 1) == 0) dec++;
            uint max = masque >> dec;
            return (byte)(((v & masque) >> dec) * 255 / max);
        }

        static uint Placer(byte c, uint masque)
        {
            if (masque == 0) return 0;
            int dec = 0; while (((masque >> dec) & 1) == 0) dec++;
            uint max = masque >> dec;
            return ((uint)((c * max + 127) / 255) << dec) & masque;
        }

        static void Couleur565(ushort c, out int r, out int g, out int b)
        {
            r = (c >> 11) & 31; g = (c >> 5) & 63; b = c & 31;
            r = (r << 3) | (r >> 2); g = (g << 2) | (g >> 4); b = (b << 3) | (b >> 2);
        }

        static void DecoderCouleurs(byte[] d, int p, byte[] px, bool quatreToujours)
        {
            ushort c0 = BitConverter.ToUInt16(d, p), c1 = BitConverter.ToUInt16(d, p + 2);
            Couleur565(c0, out int r0, out int g0, out int b0);
            Couleur565(c1, out int r1, out int g1, out int b1);
            var pal = new int[4, 4];
            pal[0, 0] = r0; pal[0, 1] = g0; pal[0, 2] = b0; pal[0, 3] = 255;
            pal[1, 0] = r1; pal[1, 1] = g1; pal[1, 2] = b1; pal[1, 3] = 255;
            if (c0 > c1 || quatreToujours)
            {
                pal[2, 0] = (2 * r0 + r1) / 3; pal[2, 1] = (2 * g0 + g1) / 3; pal[2, 2] = (2 * b0 + b1) / 3; pal[2, 3] = 255;
                pal[3, 0] = (r0 + 2 * r1) / 3; pal[3, 1] = (g0 + 2 * g1) / 3; pal[3, 2] = (b0 + 2 * b1) / 3; pal[3, 3] = 255;
            }
            else
            {
                pal[2, 0] = (r0 + r1) / 2; pal[2, 1] = (g0 + g1) / 2; pal[2, 2] = (b0 + b1) / 2; pal[2, 3] = 255;
                pal[3, 0] = 0; pal[3, 1] = 0; pal[3, 2] = 0; pal[3, 3] = 0;
            }
            uint idx = BitConverter.ToUInt32(d, p + 4);
            for (int k = 0; k < 16; k++)
            {
                int i = (int)((idx >> (2 * k)) & 3);
                px[k * 4 + 2] = (byte)pal[i, 0]; px[k * 4 + 1] = (byte)pal[i, 1]; px[k * 4] = (byte)pal[i, 2]; px[k * 4 + 3] = (byte)pal[i, 3];
            }
        }

        static void DecoderAlpha8(byte[] d, int p, byte[] dest, int canal)
        {
            int a0 = d[p], a1 = d[p + 1];
            var pal = new int[8];
            pal[0] = a0; pal[1] = a1;
            if (a0 > a1) for (int i = 1; i < 7; i++) pal[i + 1] = ((7 - i) * a0 + i * a1) / 7;
            else { for (int i = 1; i < 5; i++) pal[i + 1] = ((5 - i) * a0 + i * a1) / 5; pal[6] = 0; pal[7] = 255; }
            ulong bits = 0;
            for (int i = 0; i < 6; i++) bits |= (ulong)d[p + 2 + i] << (8 * i);
            for (int k = 0; k < 16; k++) dest[k * 4 + canal] = (byte)pal[(int)((bits >> (3 * k)) & 7)];
        }

        static void DecoderBloc(string f, byte[] d, int p, byte[] px)
        {
            switch (f)
            {
                case "DXT1": DecoderCouleurs(d, p, px, false); break;
                case "DXT3":
                    DecoderCouleurs(d, p + 8, px, true);
                    for (int k = 0; k < 16; k++) { int a = (d[p + k / 2] >> (4 * (k & 1))) & 15; px[k * 4 + 3] = (byte)(a * 17); }
                    break;
                case "DXT5":
                    DecoderCouleurs(d, p + 8, px, true);
                    DecoderAlpha8(d, p, px, 3);
                    break;
                case "BC4":
                    DecoderAlpha8(d, p, px, 2);
                    for (int k = 0; k < 16; k++) { px[k * 4] = px[k * 4 + 1] = px[k * 4 + 2]; px[k * 4 + 3] = 255; }
                    break;
                case "BC5":
                    DecoderAlpha8(d, p, px, 2);
                    DecoderAlpha8(d, p + 8, px, 1);
                    for (int k = 0; k < 16; k++) { px[k * 4] = 0; px[k * 4 + 3] = 255; }
                    break;
            }
        }

        // ---------------------------------------------------------------- écriture

        /// <summary>Encode <paramref name="img"/> (déjà à la taille de l'original) avec l'en-tête, le format et le nombre
        /// de mipmaps de <paramref name="original"/>.</summary>
        public static byte[] Encoder(Bgra img, byte[] original)
        {
            var e = LireEntete(original);
            if (!PrisEnCharge(e)) throw new NotSupportedException("DDS " + e.Format + (e.Cube ? " (cubemap)" : "") + " non pris en charge");
            if (img.L != e.Largeur || img.H != e.Hauteur) img = img.Redimensionner(e.Largeur, e.Hauteur);
            // DXT1 sans transparence dans l'original : on garde les blocs opaques (sinon le jeu verrait des trous)
            bool alpha1bit = e.Format == "DXT1" && OriginalAvecTrous(original, e);
            using (var m = new MemoryStream())
            {
                m.Write(original, 0, e.TailleEntete);
                var niveau = img;
                for (int mip = 0; mip < e.Mips; mip++)
                {
                    if (mip > 0) niveau = Reduire(niveau);
                    byte[] donnees = EncoderNiveau(e, niveau, alpha1bit);
                    m.Write(donnees, 0, donnees.Length);
                }
                return m.ToArray();
            }
        }

        static bool OriginalAvecTrous(byte[] d, Entete e)
        {
            // un bloc DXT1 en mode 3 couleurs avec un index 3 = pixel transparent
            int n = TailleNiveau(e, e.Largeur, e.Hauteur) / 8;
            for (int i = 0; i < n; i++)
            {
                int p = e.TailleEntete + i * 8;
                if (p + 8 > d.Length) break;
                ushort c0 = BitConverter.ToUInt16(d, p), c1 = BitConverter.ToUInt16(d, p + 2);
                if (c0 > c1) continue;
                uint idx = BitConverter.ToUInt32(d, p + 4);
                for (int k = 0; k < 16; k++) if (((idx >> (2 * k)) & 3) == 3) return true;
            }
            return false;
        }

        static Bgra Reduire(Bgra s)
        {
            int l = Math.Max(1, s.L / 2), h = Math.Max(1, s.H / 2);
            return s.Redimensionner(l, h);
        }

        static byte[] EncoderNiveau(Entete e, Bgra img, bool alpha1bit)
        {
            var o = new byte[TailleNiveau(e, img.L, img.H)];
            if (!e.Bloc)
            {
                int oct = e.Bits / 8, p = 0;
                for (int i = 0; i < img.L * img.H; i++)
                {
                    byte b = img.P[i * 4], g = img.P[i * 4 + 1], r = img.P[i * 4 + 2], a = img.P[i * 4 + 3];
                    uint v = Placer(r, e.MasqueR) | Placer(g, e.MasqueG) | Placer(b, e.MasqueB) | Placer(a, e.MasqueA);
                    if (e.MasqueR == e.MasqueG && e.MasqueG == e.MasqueB) v = Placer((byte)((r * 77 + g * 151 + b * 28) >> 8), e.MasqueR) | Placer(a, e.MasqueA);
                    for (int k = 0; k < oct; k++) o[p++] = (byte)(v >> (8 * k));
                }
                return o;
            }
            int bl = Math.Max(1, (img.L + 3) / 4), bh = Math.Max(1, (img.H + 3) / 4);
            var px = new byte[64];
            int pos = 0;
            for (int by = 0; by < bh; by++)
                for (int bx = 0; bx < bl; bx++)
                {
                    for (int k = 0; k < 16; k++)
                    {
                        int x = Math.Min(img.L - 1, bx * 4 + (k & 3)), y = Math.Min(img.H - 1, by * 4 + (k >> 2));
                        Array.Copy(img.P, (y * img.L + x) * 4, px, k * 4, 4);
                    }
                    switch (e.Format)
                    {
                        case "DXT1": EncoderCouleurs(px, o, pos, alpha1bit, false); break;
                        case "DXT3":
                            for (int k = 0; k < 16; k += 2)
                                o[pos + k / 2] = (byte)(((px[k * 4 + 3] + 8) / 17) | (((px[(k + 1) * 4 + 3] + 8) / 17) << 4));
                            EncoderCouleurs(px, o, pos + 8, false, true);
                            break;
                        case "DXT5":
                            EncoderAlpha8(px, 3, o, pos);
                            EncoderCouleurs(px, o, pos + 8, false, true);
                            break;
                        case "BC4": EncoderAlpha8(px, 2, o, pos); break;
                        case "BC5": EncoderAlpha8(px, 2, o, pos); EncoderAlpha8(px, 1, o, pos + 8); break;
                    }
                    pos += e.OctetsBloc;
                }
            return o;
        }

        static ushort Vers565(double r, double g, double b)
        {
            int r5 = Math.Max(0, Math.Min(31, (int)Math.Round(r * 31 / 255)));
            int g6 = Math.Max(0, Math.Min(63, (int)Math.Round(g * 63 / 255)));
            int b5 = Math.Max(0, Math.Min(31, (int)Math.Round(b * 31 / 255)));
            return (ushort)((r5 << 11) | (g6 << 5) | b5);
        }

        /// <summary>Bloc de couleurs BC1 : axe principal des couleurs (analyse en composantes), extrémités ramenées un
        /// peu vers l'intérieur, puis pour chaque pixel la couleur la plus proche de la palette.</summary>
        static void EncoderCouleurs(byte[] px, byte[] o, int pos, bool trous, bool quatreToujours)
        {
            bool[] transparent = new bool[16];
            int nOpaques = 0;
            double mr = 0, mg = 0, mb = 0;
            for (int k = 0; k < 16; k++)
            {
                transparent[k] = trous && px[k * 4 + 3] < 128;
                if (transparent[k]) continue;
                mr += px[k * 4 + 2]; mg += px[k * 4 + 1]; mb += px[k * 4]; nOpaques++;
            }
            if (nOpaques == 0)
            {
                // bloc entièrement transparent : mode 3 couleurs, tout à l'index 3
                o[pos] = 0; o[pos + 1] = 0; o[pos + 2] = 0; o[pos + 3] = 0;
                o[pos + 4] = o[pos + 5] = o[pos + 6] = o[pos + 7] = 0xFF;
                return;
            }
            mr /= nOpaques; mg /= nOpaques; mb /= nOpaques;
            double crr = 0, cgg = 0, cbb = 0, crg = 0, crb = 0, cgb = 0;
            for (int k = 0; k < 16; k++)
            {
                if (transparent[k]) continue;
                double r = px[k * 4 + 2] - mr, g = px[k * 4 + 1] - mg, b = px[k * 4] - mb;
                crr += r * r; cgg += g * g; cbb += b * b; crg += r * g; crb += r * b; cgb += g * b;
            }
            double ar = 1, ag = 1, ab = 1;
            for (int it = 0; it < 8; it++)
            {
                double nr = crr * ar + crg * ag + crb * ab, ng = crg * ar + cgg * ag + cgb * ab, nb = crb * ar + cgb * ag + cbb * ab;
                double n = Math.Sqrt(nr * nr + ng * ng + nb * nb);
                if (n < 1e-9) break;
                ar = nr / n; ag = ng / n; ab = nb / n;
            }
            double tmin = double.MaxValue, tmax = double.MinValue;
            for (int k = 0; k < 16; k++)
            {
                if (transparent[k]) continue;
                double t = (px[k * 4 + 2] - mr) * ar + (px[k * 4 + 1] - mg) * ag + (px[k * 4] - mb) * ab;
                tmin = Math.Min(tmin, t); tmax = Math.Max(tmax, t);
            }
            double rentre = (tmax - tmin) / 32.0;
            tmin += rentre; tmax -= rentre;
            ushort c0 = Vers565(mr + ar * tmax, mg + ag * tmax, mb + ab * tmax);
            ushort c1 = Vers565(mr + ar * tmin, mg + ag * tmin, mb + ab * tmin);
            bool modeTrois = trous && nOpaques < 16;
            if (modeTrois) { if (c0 > c1) { var t = c0; c0 = c1; c1 = t; } }
            else
            {
                if (c0 < c1) { var t = c0; c0 = c1; c1 = t; }
                if (c0 == c1 && !quatreToujours)
                {
                    // une seule couleur : en mode 4 couleurs il faut c0 > c1 ; on écarte c1 d'un cran
                    if (c1 > 0) c1--; else c0++;
                }
            }
            Couleur565(c0, out int r0, out int g0, out int b0);
            Couleur565(c1, out int r1, out int g1, out int b1);
            int nCouleurs = modeTrois ? 3 : 4;
            var pal = new int[4, 3];
            pal[0, 0] = r0; pal[0, 1] = g0; pal[0, 2] = b0;
            pal[1, 0] = r1; pal[1, 1] = g1; pal[1, 2] = b1;
            if (nCouleurs == 4)
            {
                pal[2, 0] = (2 * r0 + r1) / 3; pal[2, 1] = (2 * g0 + g1) / 3; pal[2, 2] = (2 * b0 + b1) / 3;
                pal[3, 0] = (r0 + 2 * r1) / 3; pal[3, 1] = (g0 + 2 * g1) / 3; pal[3, 2] = (b0 + 2 * b1) / 3;
            }
            else { pal[2, 0] = (r0 + r1) / 2; pal[2, 1] = (g0 + g1) / 2; pal[2, 2] = (b0 + b1) / 2; }
            uint idx = 0;
            for (int k = 0; k < 16; k++)
            {
                int choix = 0;
                if (transparent[k]) choix = 3;
                else
                {
                    int meilleur = int.MaxValue;
                    for (int i = 0; i < nCouleurs; i++)
                    {
                        int dr = px[k * 4 + 2] - pal[i, 0], dg = px[k * 4 + 1] - pal[i, 1], db = px[k * 4] - pal[i, 2];
                        int dist = dr * dr * 3 + dg * dg * 4 + db * db * 2;
                        if (dist < meilleur) { meilleur = dist; choix = i; }
                    }
                }
                idx |= (uint)choix << (2 * k);
            }
            BitConverter.GetBytes(c0).CopyTo(o, pos);
            BitConverter.GetBytes(c1).CopyTo(o, pos + 2);
            BitConverter.GetBytes(idx).CopyTo(o, pos + 4);
        }

        /// <summary>Bloc de 8 octets d'un canal (alpha de BC3, BC4, BC5) : mode 8 valeurs entre le min et le max.</summary>
        static void EncoderAlpha8(byte[] px, int canal, byte[] o, int pos)
        {
            int amin = 255, amax = 0;
            for (int k = 0; k < 16; k++) { int a = px[k * 4 + canal]; amin = Math.Min(amin, a); amax = Math.Max(amax, a); }
            o[pos] = (byte)amax; o[pos + 1] = (byte)amin;
            ulong bits = 0;
            if (amax != amin)
            {
                var pal = new int[8];
                pal[0] = amax; pal[1] = amin;
                for (int i = 1; i < 7; i++) pal[i + 1] = ((7 - i) * amax + i * amin) / 7;
                for (int k = 0; k < 16; k++)
                {
                    int a = px[k * 4 + canal], choix = 0, meilleur = int.MaxValue;
                    for (int i = 0; i < 8; i++) { int dist = Math.Abs(a - pal[i]); if (dist < meilleur) { meilleur = dist; choix = i; } }
                    bits |= (ulong)choix << (3 * k);
                }
            }
            for (int i = 0; i < 6; i++) o[pos + 2 + i] = (byte)(bits >> (8 * i));
        }
    }
}
