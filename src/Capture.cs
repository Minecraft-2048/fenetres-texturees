using System;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace FenetresTexturees
{
    // Image de l'écran ou d'une fenêtre, dans une zone mémoire réutilisée d'une fois sur l'autre
    public sealed class CaptureGdi : IDisposable
    {
        IntPtr dc, dib, ancien;
        public IntPtr Bits;
        public int L, H;
        public int Stride => L * 4;

        void Assurer(int l, int h)
        {
            if (l == L && h == H && dib != IntPtr.Zero) return;
            Liberer();
            var bi = new Natif.BITMAPINFOHEADER { biSize = 40, biWidth = l, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            dc = Natif.CreateCompatibleDC(IntPtr.Zero);
            dib = Natif.CreateDIBSection(dc, ref bi, 0, out Bits, IntPtr.Zero, 0);
            ancien = Natif.SelectObject(dc, dib);
            L = l; H = h;
        }

        // Ce que l'écran montre dans ce rectangle (les calques exclus de la capture n'y sont pas)
        public bool Ecran(int x, int y, int l, int h)
        {
            if (l <= 0 || h <= 0) return false;
            Assurer(l, h);
            var s = Natif.GetDC(IntPtr.Zero);
            bool ok = Natif.BitBlt(dc, 0, 0, l, h, s, x, y, Natif.SRCCOPY);
            Natif.ReleaseDC(IntPtr.Zero, s);
            Natif.GdiFlush();
            return ok;
        }

        // La fenêtre seule, même cachée par d'autres (Windows la redessine pour nous)
        public bool Fenetre(IntPtr hwnd, int l, int h)
        {
            if (l <= 0 || h <= 0) return false;
            Assurer(l, h);
            bool ok = Natif.PrintWindow(hwnd, dc, 2 /* PW_RENDERFULLCONTENT */);
            Natif.GdiFlush();
            return ok;
        }

        public BitmapSource Image(int x, int y, int l, int h)
        {
            x = Math.Max(0, x); y = Math.Max(0, y);
            l = Math.Min(l, L - x); h = Math.Min(h, H - y);
            if (l <= 0 || h <= 0) return null;
            var px = new byte[l * h * 4];
            for (int r = 0; r < h; r++) Marshal.Copy(Bits + (y + r) * Stride + x * 4, px, r * l * 4, l * 4);
            for (int i = 3; i < px.Length; i += 4) px[i] = 255;
            return Outils.DepuisPixels(px, l, h);
        }

        void Liberer()
        {
            if (dc != IntPtr.Zero) { Natif.SelectObject(dc, ancien); Natif.DeleteDC(dc); dc = IntPtr.Zero; }
            if (dib != IntPtr.Zero) { Natif.DeleteObject(dib); dib = IntPtr.Zero; }
            Bits = IntPtr.Zero; L = H = 0;
        }

        public void Dispose() => Liberer();

        // Photo d'une fenêtre ouverte, recadrée sur sa partie visible (sans les bords invisibles de Windows)
        public static BitmapSource PhotoFenetre(IntPtr hwnd)
        {
            if (!Natif.IsWindow(hwnd) || Natif.IsIconic(hwnd) || !Natif.GetWindowRect(hwnd, out var wr)) return null;
            if (!Fenetres.Bords(hwnd, out var vr)) vr = wr;
            using (var c = new CaptureGdi())
            {
                if (!c.Fenetre(hwnd, wr.Largeur, wr.Hauteur)) return null;
                var img = c.Image(vr.Left - wr.Left, vr.Top - wr.Top, vr.Largeur, vr.Hauteur);
                return EstVide(img) ? null : img;
            }
        }

        static bool EstVide(BitmapSource b)
        {
            if (b == null) return true;
            var px = Outils.Pixels(b, out int l, out int h);
            int pas = Math.Max(4, px.Length / 4 / 2000) * 4;
            for (int i = 0; i + 2 < px.Length; i += pas) if (px[i] > 8 || px[i + 1] > 8 || px[i + 2] > 8) return false;
            return true;
        }
    }
}
