using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;

namespace FenetresTexturees
{
    public static class Programme
    {
        [STAThread]
        public static int Main(string[] args)
        {
            AppContext.SetSwitch("Switch.System.Windows.DoNotScaleForDpiChanges", false);

            // --appliquer <id> : relancé en administrateur pour mettre des packs dans un jeu rangé dans un dossier protégé
            if (args.Length >= 2 && args[0] == "--appliquer") return AdministrateurJeux.Appliquer(args[1]);

            // --apercu <png> <appli|demo> "<Pack1|Pack2>" [secondes] : image d'une fenêtre habillée, sans rien montrer
            if (args.Length >= 3 && args[0] == "--apercu") return Apercevoir(args);
            // --essai <png> "<Pack1|Pack2>" <secondes> : habille pour de vrai une fenêtre de test (PowerShell) et photographie l'écran
            if (args.Length >= 4 && args[0] == "--essai") return Essayer(args[1], args[2], double.Parse(args[3]), args.Length >= 5 ? args[4] : null);
            // --image <entree.png> <sortie.png> "<Pack1|Pack2>" : applique le filtre des packs à une image (réglages, mesure du temps)
            if (args.Length >= 4 && args[0] == "--image") return TraiterUneImage(args[1], args[2], args[3]);
            // --fenetres : les fenêtres ouvertes et leurs identifiants (reconnaissance des applis)
            if (args.Length >= 1 && args[0] == "--fenetres")
            {
                foreach (var w in Fenetres.Principales())
                    Console.WriteLine(w.NomExe + " | " + w.Aumid + " | " + w.AumidProc + " | " + w.Titre);
                return 0;
            }
            // --mesure <carte> : temps d'une photo de fenêtre (PrintWindow) comparé à une capture de l'écran
            if (args.Length >= 2 && args[0] == "--mesure")
            {
                var carte = Reglages.Charger().Applis.FirstOrDefault(x => x.Id == args[1]);
                var hw = carte == null ? IntPtr.Zero : Fenetres.Trouver(carte);
                if (hw == IntPtr.Zero || !Natif.GetWindowRect(hw, out var wr)) { Console.WriteLine("ERREUR fenêtre"); return 1; }
                using (var c = new CaptureGdi())
                {
                    var ch = Stopwatch.StartNew(); int ok = 0;
                    for (int i = 0; i < 20; i++) if (c.Fenetre(hw, wr.Largeur, wr.Hauteur)) ok++;
                    Console.WriteLine("PrintWindow " + wr.Largeur + " x " + wr.Hauteur + " : " + (ch.ElapsedMilliseconds / 20.0) + " ms, réussies " + ok + "/20");
                    ch.Restart();
                    for (int i = 0; i < 20; i++) c.Ecran(wr.Left, wr.Top, wr.Largeur, wr.Hauteur);
                    Console.WriteLine("Écran : " + (ch.ElapsedMilliseconds / 20.0) + " ms");
                }
                return 0;
            }
            // --photo-fenetre <carte> <png> : photo d'une fenêtre d'appli sans son calque (pour essayer les packs avec --image)
            if (args.Length >= 3 && args[0] == "--photo-fenetre")
            {
                var carte = Reglages.Charger().Applis.FirstOrDefault(x => x.Id == args[1]);
                var hw = carte == null ? IntPtr.Zero : Fenetres.Trouver(carte);
                var photo = hw == IntPtr.Zero ? null : CaptureGdi.PhotoFenetre(hw);
                if (photo == null) { Console.WriteLine("ERREUR pas de fenêtre visible pour " + args[1]); return 1; }
                Outils.EnregistrerPng(photo, args[2]);
                Console.WriteLine("OK " + photo.PixelWidth + " x " + photo.PixelHeight + " : " + string.Join("|", carte.Packs));
                return 0;
            }

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.DispatcherUnhandledException += (s, e) =>
            {
                Outils.Journal("Erreur : " + e.Exception);
                MessageBox.Show("Oups, une erreur : " + e.Exception.Message + "\n\nL'application continue ; le détail est dans donnees\\journal.txt.",
                    "Fenêtres texturées", MessageBoxButton.OK, MessageBoxImage.Warning);
                e.Handled = true;
            };

            // --capture <png> [appli] ["<Pack1|Pack2>"] : image de la fenêtre principale (vérification)
            if (args.Length >= 2 && args[0] == "--capture")
                return new Fenetre(true).Capturer(args[1], args.Length >= 3 ? args[2] : null, args.Length >= 4 ? args[3] : null);

            // une seule copie à la fois : la deuxième demande juste à la première de se montrer,
            // sauf si la première est une ANCIENNE version (lancée avant que ce .exe soit construit) : elle laisse alors la place
            var unique = new Mutex(true, "FenetresTexturees.Unique", out bool premiere);
            var signal = new EventWaitHandle(false, EventResetMode.AutoReset, "FenetresTexturees.Montrer");
            var fin = new EventWaitHandle(false, EventResetMode.ManualReset, "FenetresTexturees.Quitter");
            if (!premiere && !RemplacerAncienne(fin, unique)) { signal.Set(); return 0; }

            var f = new Fenetre(args.Contains("--demarrage"));
            new Thread(() => { while (signal.WaitOne()) app.Dispatcher.BeginInvoke(new Action(f.Montrer)); }) { IsBackground = true }.Start();
            new Thread(() => { if (fin.WaitOne()) app.Dispatcher.BeginInvoke(new Action(f.Quitter)); }) { IsBackground = true }.Start();
            int r = app.Run();
            try { unique.ReleaseMutex(); } catch { }
            return r;
        }

        // Vrai si une ancienne version tournait et a laissé la place : ce lancement devient alors l'appli.
        static bool RemplacerAncienne(EventWaitHandle fin, Mutex unique)
        {
            var moi = Process.GetCurrentProcess();
            DateTime construit = System.IO.File.GetLastWriteTime(moi.MainModule.FileName);
            var anciennes = Process.GetProcessesByName(moi.ProcessName).Where(p =>
            {
                try { return p.Id != moi.Id && p.StartTime < construit; } catch { return false; }
            }).ToList();
            if (anciennes.Count == 0) return false;
            Outils.Journal("Ancienne version encore ouverte (lancée avant la construction de celle-ci) : elle laisse la place à la nouvelle");
            fin.Set();   // les versions récentes se ferment proprement...
            foreach (var p in anciennes)
                try { if (!p.WaitForExit(4000)) { p.Kill(); p.WaitForExit(3000); } } catch { }   // ...les plus anciennes ne savent pas : on les arrête
            fin.Reset();
            try { return unique.WaitOne(5000); }
            catch (AbandonedMutexException) { return true; }   // l'ancienne a été arrêtée sans rendre la main : elle est à nous
        }

        static int TraiterUneImage(string entree, string sortie, string listePacks)
        {
            try
            {
                var packs = LecteurDePacks.Tous();
                var c = Composition.Depuis(listePacks.Split('|').Select(n => packs.FirstOrDefault(p => p.Id == n || p.Nom == n)));
                if (c.Filtre == null) { Console.WriteLine("ERREUR aucun filtre dans ces packs"); return 1; }
                var img = Outils.ChargerImage(entree);
                var tr = new Traitement(c.Filtre);
                var res = tr.TraiterImage(img);
                var chrono = Stopwatch.StartNew();
                for (int i = 0; i < 5; i++) tr.TraiterImage(img);
                Outils.EnregistrerPng(res, sortie);
                if (tr.Retexture != null && Environment.GetEnvironmentVariable("FT_ETIQUETTES") == "1")
                {
                    tr.TraiterImage(img);
                    var et = tr.Retexture.Etiquettes(out int el, out int eh);
                    Outils.EnregistrerPng(Outils.DepuisPixels(et, el, eh), System.IO.Path.ChangeExtension(sortie, null) + "-etiquettes.png");
                }
                Console.WriteLine("OK " + img.PixelWidth + " x " + img.PixelHeight + " : " + (chrono.ElapsedMilliseconds / 5.0).ToString("0") + " ms par image");
                return 0;
            }
            catch (Exception e) { Console.WriteLine("ERREUR " + e); return 1; }
        }

        static int Essayer(string png, string listePacks, double secondes, string page)
        {
            if (page != null) return EssayerPage(png, listePacks, secondes, page);
            var script ="Add-Type -AssemblyName System.Windows.Forms; $f = New-Object Windows.Forms.Form; $f.Text = 'Essai Fenetres texturees'; " +
                "$f.StartPosition = 'Manual'; $f.Left = 160; $f.Top = 140; $f.Width = 900; $f.Height = 560; $f.BackColor = [Drawing.Color]::FromArgb(22,23,26); " +
                "foreach ($i in 0..5) { $p = New-Object Windows.Forms.Panel; $p.Left = 40 + ($i % 3) * 270; $p.Top = 40 + [math]::Floor($i / 3) * 220; $p.Width = 240; $p.Height = 180; " +
                "$p.BackColor = [Drawing.Color]::FromArgb(40 + $i * 35, 90, 200 - $i * 30); $f.Controls.Add($p) }; " +
                "$t = New-Object Windows.Forms.Timer; $t.Interval = " + (int)((secondes + 6) * 1000) + "; $t.add_Tick({ $f.Close() }); $t.Start(); [Windows.Forms.Application]::Run($f)";
            var ps = Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -WindowStyle Hidden -Command \"" + script + "\"") { UseShellExecute = false, CreateNoWindow = true });
            IntPtr cible = IntPtr.Zero;
            for (int i = 0; i < 100 && cible == IntPtr.Zero; i++) { Thread.Sleep(100); cible = Fenetres.Principales().FirstOrDefault(f => f.Titre == "Essai Fenetres texturees")?.Hwnd ?? IntPtr.Zero; }
            if (cible == IntPtr.Zero) { Console.WriteLine("ERREUR fenêtre de test introuvable"); return 1; }
            var packs = LecteurDePacks.Tous();
            var ids = listePacks.Split('|').Where(n => packs.Any(p => p.Id == n)).ToList();
            var r = new Reglages();
            r.Applis.Add(new Appli { Id = "essai", Nom = "Essai", Exe = Fenetres.Info(cible).Exe, Packs = ids });
            var moteur = new Moteur();
            moteur.Demarrer();
            moteur.Appliquer(r, new System.Collections.Generic.Dictionary<string, Composition> { ["essai"] = Composition.Depuis(ids.Select(id => packs.First(p => p.Id == id))) });
            Thread.Sleep((int)(secondes * 1000));
            Fenetres.Bords(cible, out var b);
            var z = b.Gonfle(70);
            using (var c = new CaptureGdi())
            {
                c.Ecran(z.Left, z.Top, z.Largeur, z.Hauteur);
                Outils.EnregistrerPng(c.Image(0, 0, z.Largeur, z.Hauteur), png);
            }
            Console.WriteLine("OK habillées : " + moteur.NombreHabillees);
            moteur.Arreter();
            try { ps.Kill(); } catch { }
            return 0;
        }

        // Essai sur une page HTML ouverte dans Edge (profil à part, mode appli) : vrai texte de Windows, vraie fenêtre
        static int EssayerPage(string png, string listePacks, double secondes, string page)
        {
            var edge = new[] { @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", @"C:\Program Files\Microsoft\Edge\Application\msedge.exe" }.FirstOrDefault(System.IO.File.Exists);
            if (edge == null) { Console.WriteLine("ERREUR Edge introuvable"); return 1; }
            var profil = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fenetres-texturees-essai-edge");
            var uri = new Uri(System.IO.Path.GetFullPath(page)).AbsoluteUri;
            var ps = Process.Start(new ProcessStartInfo(edge, "--inprivate --app=\"" + uri + "\" --no-first-run --no-default-browser-check " +
                "--window-position=160,120 --window-size=1280,800") { UseShellExecute = false });
            IntPtr cible = IntPtr.Zero;
            for (int i = 0; i < 150 && cible == IntPtr.Zero; i++)
            {
                Thread.Sleep(100);
                cible = Fenetres.Principales().FirstOrDefault(f => f.Titre != null && f.Titre.StartsWith("Essai FT"))?.Hwnd ?? IntPtr.Zero;
            }
            if (cible == IntPtr.Zero) { Console.WriteLine("ERREUR fenêtre Edge introuvable"); return 1; }
            Thread.Sleep(1500);
            var packs = LecteurDePacks.Tous();
            var ids = listePacks.Split('|').Where(n => packs.Any(p => p.Id == n)).ToList();
            var r = new Reglages();
            var info = Fenetres.Info(cible);
            r.Applis.Add(new Appli { Id = "essai", Nom = "Essai", Aumid = info.Aumid, Exe = info.Exe, Packs = ids, Fenetre = cible });
            var moteur = new Moteur();
            moteur.Demarrer();
            moteur.Appliquer(r, new System.Collections.Generic.Dictionary<string, Composition> { ["essai"] = Composition.Depuis(ids.Select(id => packs.First(p => p.Id == id))) });
            Thread.Sleep((int)(secondes * 1000));
            Habilleur.Photo = png;
            if (Environment.GetEnvironmentVariable("FT_PHOTOS") == "1") Interlocked.Increment(ref Habilleur.DemandePhotos);   // comme Ctrl+Alt+P
            for (int i = 0; i < 40 && Habilleur.Photo != null; i++) Thread.Sleep(100);
            Thread.Sleep(500);
            // ce que voit une capture d'écran de Windows (Win+Maj+S lit l'écran comme ça)
            if (Fenetres.Bords(cible, out var rb))
                using (var ce = new CaptureGdi())
                    if (ce.Ecran(rb.Left, rb.Top, rb.Largeur, rb.Hauteur))
                        Outils.EnregistrerPng(ce.Image(0, 0, rb.Largeur, rb.Hauteur), System.IO.Path.ChangeExtension(png, null) + "-ecran.png");
            Console.WriteLine((Habilleur.Photo == null ? "OK" : "ERREUR pas d'image traitée") + " habillées : " + moteur.NombreHabillees);
            moteur.Arreter();
            try { Natif.PostMessage(cible, 0x0010, IntPtr.Zero, IntPtr.Zero); ps.WaitForExit(3000); } catch { }
            return 0;
        }

        static int Apercevoir(string[] a)
        {
            try
            {
                var packs = LecteurDePacks.Tous();
                var choisis = a[3 < a.Length ? 3 : 2].Split('|').Select(n => packs.FirstOrDefault(p => p.Id == n || p.Nom == n)).Where(p => p != null).ToList();
                double secondes = a.Length >= 5 ? double.Parse(a[4], System.Globalization.CultureInfo.InvariantCulture) : 3;
                var reglages = Reglages.Charger();
                var appli = reglages.Applis.FirstOrDefault(x => x.Id == a[2] || x.Nom == a[2]);
                System.Windows.Media.Imaging.BitmapSource img = null;
                double echelle = 1;
                if (appli != null)
                {
                    appli.Icone = Catalogue.Icone(appli.SourceIcone, 48);
                    var h = Fenetres.Trouver(appli);
                    if (h != IntPtr.Zero) { img = CaptureGdi.PhotoFenetre(h); echelle = Natif.GetDpiForWindow(h) / 96.0; }
                }
                if (img == null) { img = Apercu.FenetreExemple(appli ?? new Appli { Nom = a[2] }, 1100, 700); echelle = 1; }
                Outils.EnregistrerPng(Apercu.Rendre(img, Composition.Depuis(choisis), secondes, echelle), a[1]);
                Console.WriteLine("OK " + string.Join(", ", choisis.Select(p => p.Nom)) + (appli != null ? " sur " + appli.Nom : " (exemple)"));
                return 0;
            }
            catch (Exception e) { Console.WriteLine("ERREUR " + e); return 1; }
        }
    }
}
