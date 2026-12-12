using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace FenetresTexturees
{
    // Calque transparent posé au-dessus d'une application : on voit l'habillage, les clics passent au travers
    public sealed class CalqueDeco : Window
    {
        public readonly Habillage Habillage = new Habillage();
        public readonly IntPtr Hwnd;
        public readonly bool AffiniteOk = true;

        public CalqueDeco(IntPtr proprietaire, bool exclureDesCaptures)
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ShowInTaskbar = false; ShowActivated = false; ResizeMode = ResizeMode.NoResize; Focusable = false; IsHitTestVisible = false;
            Title = "Fenêtres texturées (calque)";
            Left = -32000; Top = -32000; Width = 16; Height = 16;
            Content = Habillage;
            var aide = new WindowInteropHelper(this) { Owner = proprietaire };
            Hwnd = aide.EnsureHandle();
            long ex = Natif.LireStyle(Hwnd, Natif.GWL_EXSTYLE);
            Natif.EcrireStyle(Hwnd, Natif.GWL_EXSTYLE, ex | Natif.WS_EX_TRANSPARENT | Natif.WS_EX_TOOLWINDOW | Natif.WS_EX_NOACTIVATE | Natif.WS_EX_LAYERED);
            if (exclureDesCaptures) AffiniteOk = Natif.SetWindowDisplayAffinity(Hwnd, Natif.WDA_EXCLUDEFROMCAPTURE);
        }

        // le calque disparaît des captures d'écran (il le faut quand le filtre lit l'écran)
        public bool Exclure() => Natif.SetWindowDisplayAffinity(Hwnd, Natif.WDA_EXCLUDEFROMCAPTURE);

        public double Echelle()
        {
            var s = PresentationSource.FromVisual(this);
            return s?.CompositionTarget != null ? s.CompositionTarget.TransformToDevice.M11 : Natif.GetDpiForWindow(Hwnd) / 96.0;
        }
    }

    // Calque opaque qui montre l'application transformée (gros pixels, couleurs, fond) ; dessiné en GDI, très rapide
    public sealed unsafe class CalqueEcran : System.Windows.Forms.NativeWindow, IDisposable
    {
        readonly object verrou = new object();
        byte[] image; int il, ih, bloc = 1;
        Natif.BITMAPINFOHEADER bi = new Natif.BITMAPINFOHEADER { biSize = 40, biPlanes = 1, biBitCount = 32 };

        public CalqueEcran(IntPtr proprietaire)
        {
            CreateHandle(new System.Windows.Forms.CreateParams
            {
                Caption = "Fenêtres texturées (écran)", X = -32000, Y = -32000, Width = 16, Height = 16,
                Style = unchecked((int)Natif.WS_POPUP),
                ExStyle = Natif.WS_EX_LAYERED | Natif.WS_EX_TRANSPARENT | Natif.WS_EX_TOOLWINDOW | Natif.WS_EX_NOACTIVATE,
                Parent = proprietaire
            });
            Natif.SetLayeredWindowAttributes(Handle, 0, 255, 2);
            // pas exclu des captures : le filtre photographie la fenêtre elle-même, donc les thèmes restent sur les captures d'écran
        }

        public bool Exclure() => Natif.SetWindowDisplayAffinity(Handle, Natif.WDA_EXCLUDEFROMCAPTURE);

        protected override void WndProc(ref System.Windows.Forms.Message m)
        {
            switch (m.Msg)
            {
                case 0x0014: m.Result = (IntPtr)1; return;                       // pas d'effacement (pas de clignotement)
                case 0x0084: m.Result = (IntPtr)(-1); return;                    // les clics traversent
                case 0x0021: m.Result = (IntPtr)3; return;                       // jamais activé
                case 0x000F:
                    var dc = Natif.BeginPaint(Handle, out var ps);
                    Peindre(dc);
                    Natif.EndPaint(Handle, ref ps);
                    return;
            }
            base.WndProc(ref m);
        }

        // Appelé par le fil du filtre : garde la nouvelle image et rend l'ancienne pour la réutiliser
        public byte[] Montrer(byte[] img, int l, int h, int taillePixel)
        {
            byte[] ancien;
            lock (verrou) { ancien = image; image = img; il = l; ih = h; bloc = taillePixel; }
            var dc = Natif.GetDC(Handle);
            if (dc != IntPtr.Zero) { Peindre(dc); Natif.ReleaseDC(Handle, dc); }
            return ancien != null && ancien.Length == img.Length ? ancien : null;
        }

        void Peindre(IntPtr dc)
        {
            lock (verrou)
            {
                if (image == null) return;
                bi.biWidth = il; bi.biHeight = -ih;
                Natif.SetStretchBltMode(dc, 3 /* COLORONCOLOR : sans lissage */);
                fixed (byte* p = image)
                    Natif.StretchDIBits(dc, 0, 0, il * bloc, ih * bloc, 0, 0, il, ih, (IntPtr)p, ref bi, 0, Natif.SRCCOPY);
            }
        }

        public void Dispose() { try { DestroyHandle(); } catch { } }
    }

    // Tout ce qui habille UNE fenêtre d'application
    sealed class Habilleur : IDisposable
    {
        public const double Marge = 70;   // place autour de la fenêtre pour ce qui dépasse (bonnet...)
        public readonly IntPtr Cible;
        public readonly Composition Compo;
        readonly Reglages reglages;
        readonly CalqueDeco deco;
        readonly CalqueEcran ecran;
        readonly Thread travail;
        volatile bool modeEcran;   // false : photo de la fenêtre ; true : lecture de l'écran
        volatile bool fini, montre;
        public bool Mort;
        Natif.RECT dernier;
        public bool Montre => montre;
        public bool Anime => deco != null && Compo.Particules.Count > 0;

        public Habilleur(IntPtr cible, Composition c, Reglages r)
        {
            Cible = cible; Compo = c; reglages = r;
            // le filtre photographie la fenêtre (PrintWindow) : les calques restent visibles sur les captures d'écran de Windows ;
            // si une appli ne se laisse pas photographier, retour à la lecture de l'écran (calques alors exclus des captures)
            if (c.AFiltre) ecran = new CalqueEcran(cible);
            if (c.ADeco)
            {
                deco = new CalqueDeco(ecran != null ? ecran.Handle : cible, false);
                deco.Closed += (s, e) => Mort = true;   // Windows ferme le calque quand l'application se ferme
            }
            Placer();
            if (ecran != null) { travail = new Thread(Travailler) { IsBackground = true, Name = "Filtre" }; travail.Start(); }
        }

        public void Placer()
        {
            if (Mort) return;
            if (!Natif.IsWindow(Cible)) { Mort = true; return; }
            bool visible = Natif.IsWindowVisible(Cible) && !Natif.IsIconic(Cible) && !Fenetres.Masquee(Cible) && !reglages.Pause
                           && Fenetres.Bords(Cible, out dernier);
            var r = dernier;
            var mon = Fenetres.EcranDe(Cible);
            if (visible && reglages.CacherPleinEcran && r.Left <= mon.Left && r.Top <= mon.Top && r.Right >= mon.Right && r.Bottom >= mon.Bottom) visible = false;
            if (!visible) { Cacher(); return; }
            const uint f = Natif.SWP_NOZORDER | Natif.SWP_NOACTIVATE | Natif.SWP_NOOWNERZORDER;
            if (ecran != null)
            {
                var re = r.Inter(mon);
                Natif.SetWindowPos(ecran.Handle, IntPtr.Zero, re.Left, re.Top, re.Largeur, re.Hauteur, f | Natif.SWP_SHOWWINDOW);
            }
            if (deco != null)
            {
                double s = deco.Echelle();
                var rd = r.Gonfle((int)(Marge * s)).Inter(mon);
                Natif.SetWindowPos(deco.Hwnd, IntPtr.Zero, rd.Left, rd.Top, rd.Largeur, rd.Hauteur, f);
                if (!deco.IsVisible) deco.Show();
                deco.Habillage.Definir(Compo, new Rect((r.Left - rd.Left) / s, (r.Top - rd.Top) / s, r.Largeur / s, r.Hauteur / s));
            }
            montre = true;
        }

        void Cacher()
        {
            montre = false;
            if (ecran != null) Natif.ShowWindow(ecran.Handle, Natif.SW_HIDE);
            if (deco != null && deco.IsVisible) deco.Hide();
        }

        public void Animer(double dt) { if (montre && Anime) deco.Habillage.Avancer(dt); }

        public static volatile string Photo;   // --essai : la prochaine image traitée est enregistrée ici

        // Ctrl+Alt+P : chaque fenêtre habillée enregistre sa prochaine image (les captures d'écran de Windows ne voient pas les calques)
        public static int DemandePhotos;
        public static string DossierPhotos { get { var d = System.IO.Path.Combine(Outils.DossierApp, "Photos"); System.IO.Directory.CreateDirectory(d); return d; } }

        // photo de fenêtre toute noire ou ratée : l'appli ne se laisse pas photographier
        static unsafe bool Noire(CaptureGdi c, int sx, int sy, int l, int h)
        {
            if (l <= 0 || h <= 0 || sx < 0 || sy < 0) return true;
            int pasX = Math.Max(1, l / 48), pasY = Math.Max(1, h / 36);
            for (int y = 0; y < h; y += pasY)
            {
                byte* p = (byte*)c.Bits + (long)(sy + y) * c.Stride + sx * 4;
                for (int x = 0; x < l; x += pasX) { byte* q = p + x * 4; if (q[0] > 8 || q[1] > 8 || q[2] > 8) return false; }
            }
            return true;
        }

        void PasserEnModeEcran()
        {
            if (!ecran.Exclure()) { Outils.Journal("Photo de fenêtre impossible et exclusion des captures refusée"); return; }
            if (deco != null) deco.Dispatcher.BeginInvoke(new Action(() => deco.Exclure()));
            modeEcran = true;
            Outils.Journal("Cette appli ne se laisse pas photographier : lecture de l'écran (thèmes absents des captures d'écran de Windows)");
        }

        unsafe void EnregistrerPhotos(byte* src, int l, int h, int stride, byte[] buf, int dl, int dh)
        {
            try
            {
                string nom = "Fenêtre";
                try { var a = reglages.Applis.FirstOrDefault(x => x.Packs.Count > 0 && x.Correspond(Fenetres.Info(Cible))); if (a != null) nom = a.Nom; } catch { }
                foreach (var c in System.IO.Path.GetInvalidFileNameChars()) nom = nom.Replace(c, '_');
                string bas = System.IO.Path.Combine(DossierPhotos, nom + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss"));
                Outils.EnregistrerPng(Outils.DepuisPixels((byte[])buf.Clone(), dl, dh), bas + ".png");
                var px = new byte[l * h * 4];
                for (int y = 0; y < h; y++)
                {
                    byte* p = src + (long)y * stride;
                    for (int x = 0, o = y * l * 4; x < l * 4; x += 4) { px[o + x] = p[x]; px[o + x + 1] = p[x + 1]; px[o + x + 2] = p[x + 2]; px[o + x + 3] = 255; }
                }
                Outils.EnregistrerPng(Outils.DepuisPixels(px, l, h), bas + " (sans thème).png");
            }
            catch (Exception e) { Outils.Journal("Photo : " + e.Message); }
        }

        unsafe void Travailler()
        {
            var cap = new CaptureGdi();
            var tr = new Traitement(Compo.Filtre);
            byte[] buf = null;
            var chrono = Stopwatch.StartNew();
            int periode = 1000 / Math.Max(5, Compo.Filtre.Ips);
            long tTotal = 0; int nImages = 0, derL = 0, derH = 0, photosVues = Volatile.Read(ref DemandePhotos), echecs = 0;
            try
            {
                while (!fini)
                {
                    long t0 = chrono.ElapsedMilliseconds;
                    if (montre && Natif.GetWindowRect(ecran.Handle, out var r) && !r.Vide)
                    {
                        int sx = 0, sy = 0; bool ok;
                        if (modeEcran) ok = cap.Ecran(r.Left, r.Top, r.Largeur, r.Hauteur);
                        else
                        {
                            Natif.GetWindowRect(Cible, out var wr);
                            ok = cap.Fenetre(Cible, wr.Largeur, wr.Hauteur);
                            sx = r.Left - wr.Left; sy = r.Top - wr.Top;
                            if (ok && Noire(cap, sx, sy, Math.Min(r.Largeur, cap.L - sx), Math.Min(r.Hauteur, cap.H - sy))) ok = false;
                            echecs = ok ? 0 : echecs + 1;
                            if (echecs >= 10) { echecs = int.MinValue; PasserEnModeEcran(); }
                        }
                        int l = Math.Min(r.Largeur, cap.L - sx), h = Math.Min(r.Hauteur, cap.H - sy);
                        if (ok && l > 0 && h > 0 && sx >= 0 && sy >= 0)
                        {
                            int dl = tr.TailleSortie(l), dh = tr.TailleSortie(h);
                            if (buf == null || buf.Length != dl * dh * 4) buf = new byte[dl * dh * 4];
                            long t1 = chrono.ElapsedMilliseconds;
                            tr.Traiter((byte*)cap.Bits + (long)sy * cap.Stride + sx * 4, l, h, cap.Stride, buf, dl, dh);
                            tTotal += chrono.ElapsedMilliseconds - t1; nImages++; derL = l; derH = h;
                            var photo = Photo;
                            if (photo != null)
                            {
                                Photo = null;
                                try { Outils.EnregistrerPng(Outils.DepuisPixels((byte[])buf.Clone(), dl, dh), photo); }
                                catch (Exception e) { Outils.Journal("Photo du filtre : " + e.Message); }
                            }
                            int demande = Volatile.Read(ref DemandePhotos);
                            if (demande != photosVues)
                            {
                                photosVues = demande;
                                EnregistrerPhotos((byte*)cap.Bits + (long)sy * cap.Stride + sx * 4, l, h, cap.Stride, buf, dl, dh);
                            }
                            buf = ecran.Montrer(buf, dl, dh, tr.Pixels);
                        }
                    }
                    Thread.Sleep(Math.Max(4, periode - (int)(chrono.ElapsedMilliseconds - t0)));
                }
            }
            catch (Exception e) { Outils.Journal("Filtre : " + e); }
            finally
            {
                cap.Dispose();
                if (nImages > 0) Outils.Journal("Filtre : " + (tTotal / (double)nImages).ToString("0.0") + " ms par image (" + derL + " x " + derH + ", " + nImages + " images)");
            }
        }

        public void Dispose()
        {
            fini = true; Mort = true;
            travail?.Join(600);
            try { deco?.Close(); } catch { }
            ecran?.Dispose();
        }
    }

    // Le moteur : surveille les fenêtres ouvertes et pose les habillages, sur un fil à lui
    public sealed class Moteur
    {
        public Dispatcher Disp { get; private set; }
        readonly Dictionary<IntPtr, Habilleur> habs = new Dictionary<IntPtr, Habilleur>();
        readonly Dictionary<uint, IntPtr> crochets = new Dictionary<uint, IntPtr>();
        Natif.WinEventProc rappel;
        Reglages reglages = new Reglages();
        Dictionary<string, Composition> compos = new Dictionary<string, Composition>();
        DispatcherTimer anim;
        readonly Stopwatch chrono = Stopwatch.StartNew();
        double avant;
        public int NombreHabillees { get; private set; }
        public event Action Change;

        public void Demarrer()
        {
            var pret = new ManualResetEventSlim();
            var fil = new Thread(() =>
            {
                Disp = Dispatcher.CurrentDispatcher;
                rappel = SurEvenement;
                new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (s, e) => Balayer(), Disp);
                anim = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (s, e) => Animer(), Disp) { IsEnabled = false };
                Disp.UnhandledException += (s, e) => { Outils.Journal("Moteur : " + e.Exception); e.Handled = true; };
                pret.Set();
                Dispatcher.Run();
            }) { IsBackground = true, Name = "Moteur" };
            fil.SetApartmentState(ApartmentState.STA);
            fil.Start();
            pret.Wait();
        }

        public void Appliquer(Reglages r, Dictionary<string, Composition> c)
        {
            var copie = r.Copie();
            Disp.BeginInvoke(new Action(() => { reglages = copie; compos = c; ToutFermer(); Balayer(); }));
        }

        public void Arreter()
        {
            if (Disp == null) return;
            try { Disp.Invoke(new Action(ToutFermer)); Disp.InvokeShutdown(); } catch { }
        }

        void ToutFermer()
        {
            foreach (var h in habs.Values) h.Dispose();
            habs.Clear();
            foreach (var c in crochets.Values) Natif.UnhookWinEvent(c);
            crochets.Clear();
        }

        void Balayer()
        {
            try
            {
                var voulues = new Dictionary<IntPtr, Composition>();
                if (!reglages.Pause)
                    foreach (var f in Fenetres.Principales())
                    {
                        var a = reglages.Applis.FirstOrDefault(x => x.Packs.Count > 0 && x.Correspond(f));
                        if (a != null && compos.TryGetValue(a.Id, out var c) && c != null && !c.Vide) voulues[f.Hwnd] = c;
                    }
                foreach (var k in habs.Keys.ToList())
                    if (!voulues.TryGetValue(k, out var c) || habs[k].Mort || habs[k].Compo != c) { habs[k].Dispose(); habs.Remove(k); }
                foreach (var kv in voulues)
                    if (!habs.ContainsKey(kv.Key))
                    {
                        try { habs[kv.Key] = new Habilleur(kv.Key, kv.Value, reglages); Crocheter(kv.Key); }
                        catch (Exception e) { Outils.Journal("Habillage impossible : " + e.Message); }
                    }
                foreach (var h in habs.Values) h.Placer();
                var pids = new HashSet<uint>(habs.Keys.Select(h => { Natif.GetWindowThreadProcessId(h, out uint p); return p; }));
                foreach (var p in crochets.Keys.Where(p => !pids.Contains(p)).ToList()) { Natif.UnhookWinEvent(crochets[p]); crochets.Remove(p); }
                int n = habs.Values.Count(h => h.Montre);
                if (n != NombreHabillees) { NombreHabillees = n; Change?.Invoke(); }
                anim.IsEnabled = reglages.Animations && habs.Values.Any(h => h.Anime && h.Montre);
            }
            catch (Exception e) { Outils.Journal("Balayage : " + e); }
        }

        void Crocheter(IntPtr h)
        {
            Natif.GetWindowThreadProcessId(h, out uint pid);
            if (pid == 0 || crochets.ContainsKey(pid)) return;
            var c = Natif.SetWinEventHook(Natif.EVENT_OBJECT_LOCATIONCHANGE, Natif.EVENT_OBJECT_LOCATIONCHANGE, IntPtr.Zero, rappel, pid, 0, Natif.WINEVENT_OUTOFCONTEXT);
            if (c != IntPtr.Zero) crochets[pid] = c;
        }

        // La fenêtre bouge ou change de taille : le calque suit tout de suite
        void SurEvenement(IntPtr crochet, uint ev, IntPtr h, int idObjet, int idEnfant, uint fil, uint t)
        {
            if (idObjet != 0 || idEnfant != 0) return;
            if (habs.TryGetValue(h, out var hab)) { try { hab.Placer(); } catch (Exception e) { Outils.Journal("Placer : " + e.Message); } }
        }

        void Animer()
        {
            double t = chrono.Elapsed.TotalSeconds, dt = t - avant;
            avant = t;
            foreach (var h in habs.Values) h.Animer(dt);
        }
    }
}
