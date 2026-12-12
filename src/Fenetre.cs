using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace FenetresTexturees
{
    public class VuePack
    {
        static readonly Brush[] fonds = new[] { "#FF3C8527", "#FF7A3FC2", "#FF1F7FB8", "#FFB8452E", "#FFB88A1F", "#FF2E9C8A" }
            .Select(c => (Brush)new BrushConverter().ConvertFromString(c)).ToArray();
        public Pack Pack { get; set; }                       // pack de fenêtre (calques)
        public PacksDeTextures.Pack Jeu { get; set; }        // ou pack d'un jeu (remplace des fichiers d'images)
        public PacksDeTextures.Cible Cible { get; set; }
        public string Cle => Jeu != null ? Jeu.Fichier : Pack.Id;
        public string Nom => Jeu != null ? Jeu.Nom : Pack.Nom;
        public string Description => Jeu == null ? Pack.Description
            : !string.IsNullOrWhiteSpace(Jeu.Description) ? Jeu.Description : Jeu.EstZip ? "Pack en fichier .zip" : "Pack en dossier";
        public ImageSource Icone => Jeu != null ? Jeu.Icone : Pack.Icone;
        public string Lettre => Icone == null && Nom.Length > 0 ? Nom.Substring(0, 1).ToUpperInvariant() : "";
        public Brush FondLettre => Icone == null ? fonds[Math.Abs(Cle.GetHashCode()) % fonds.Length] : Brushes.Transparent;
        public BitmapScalingMode Mise => Jeu?.Icone != null && Jeu.Icone.PixelWidth <= 64 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality;
        public string Etiquette
        {
            get
            {
                if (Jeu == null) return Pack.Resume;
                if (Jeu.FormatMinecraft > 0 && Jeu.FormatMinecraft < 15) return "fait pour une ancienne version (format " + Jeu.FormatMinecraft + ")";
                if (Jeu.Origine == "jeu") return Cible is PacksDeTextures.CibleMinecraft ? "déjà dans resourcepacks" : "déjà dans " + Cible?.Nom;
                if (Jeu.NombreFichiers > 0 && Cible is PacksDeTextures.CibleFichiers) return Jeu.NombreFichiers + " fichier(s)" + (Jeu.EstZip ? " · .zip" : "");
                return "";
            }
        }
        public Brush CouleurEtiquette => Jeu == null ? Brushes.LightGreen
            : new SolidColorBrush(Jeu.FormatMinecraft > 0 && Jeu.FormatMinecraft < 15 ? Color.FromRgb(255, 180, 70)
                : Jeu.Origine == "jeu" ? Color.FromRgb(140, 200, 255) : Color.FromRgb(150, 220, 120));
        public Visibility VoirEtiquette => string.IsNullOrEmpty(Etiquette) ? Visibility.Collapsed : Visibility.Visible;
        public Thickness Marque => new Thickness(0);
    }

    public partial class Fenetre
    {
        public readonly Window Window;
        readonly Reglages reglages;
        List<Pack> packs = new List<Pack>();
        Appli courante;
        readonly Moteur moteur = new Moteur();
        readonly ObservableCollection<VuePack> actifs = new ObservableCollection<VuePack>(), dispos = new ObservableCollection<VuePack>();
        readonly Panel cartes; readonly ListBox listeActifs, listeDispos;
        readonly TextBlock texteEtat, texteMethode, texteResultat, videActifs, videDispos, sousTitreApercu;
        readonly Ellipse pastille; readonly Grid scene; readonly Border zoneDepot;
        readonly Button boutonAppliquer, boutonPause;
        readonly CheckBox caseDemarrage;
        readonly Habillage apercu = new Habillage();
        readonly DispatcherTimer animApercu;
        readonly Stopwatch chrono = Stopwatch.StartNew();
        double avant;
        VuePack survol;
        BitmapSource photoApercu; IntPtr photoDe;
        System.Windows.Forms.NotifyIcon plateau;
        bool modifie, bulleMontree, quitter;
        Point depart; VuePack tire;

        public Fenetre(bool cache = false)
        {
            using (var s = typeof(Fenetre).Assembly.GetManifestResourceStream("Fenetre.xaml")) Window = (Window)XamlReader.Load(s);
            T F<T>(string n) where T : class => (T)Window.FindName(n);
            cartes = F<Panel>("Cartes"); listeActifs = F<ListBox>("ListeActifs"); listeDispos = F<ListBox>("ListeDispos");
            texteEtat = F<TextBlock>("TexteEtat"); texteMethode = F<TextBlock>("TexteMethode"); texteResultat = F<TextBlock>("TexteResultat");
            videActifs = F<TextBlock>("VideActifs"); videDispos = F<TextBlock>("VideDispos"); sousTitreApercu = F<TextBlock>("SousTitreApercu");
            pastille = F<Ellipse>("Pastille"); scene = F<Grid>("SceneApercu"); zoneDepot = F<Border>("ZoneDepot");
            boutonAppliquer = F<Button>("BoutonAppliquer"); boutonPause = F<Button>("BoutonPause"); caseDemarrage = F<CheckBox>("CaseDemarrage");
            try { Window.Icon = BitmapFrame.Create(typeof(Fenetre).Assembly.GetManifestResourceStream("icone.ico")); } catch { }

            reglages = Reglages.Charger();
            ChargerPacks();
            if (!reglages.Initialise)
            {
                foreach (var a in Catalogue.Lister().Where(x => Catalogue.Connues.Any(c => string.Equals(c, x.Nom, StringComparison.OrdinalIgnoreCase))))
                    if (!reglages.Applis.Any(x => x.Nom == a.Nom)) reglages.Applis.Add(Catalogue.VersAppli(a));
                reglages.Initialise = true;
                reglages.Sauver();
            }
            foreach (var a in reglages.Applis) a.Icone = Catalogue.Icone(a.SourceIcone, 48);

            listeActifs.ItemsSource = actifs; listeDispos.ItemsSource = dispos;
            listeActifs.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(ClicFleche));
            listeDispos.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(ClicFleche));
            foreach (var l in new[] { listeActifs, listeDispos })
            {
                l.PreviewMouseLeftButtonDown += (s, e) => { depart = e.GetPosition(null); tire = Element(e.OriginalSource as DependencyObject); };
                l.PreviewMouseMove += SourisBouge;
                l.DragOver += (s, e) => { e.Effects = e.Data.GetDataPresent(typeof(VuePack)) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = !e.Data.GetDataPresent(DataFormats.FileDrop); };
                l.Drop += Deposer;
            }
            listeDispos.MouseMove += (s, e) => { var v = Element(e.OriginalSource as DependencyObject); if (v != survol) { survol = v; MettreApercu(); } };
            listeDispos.MouseLeave += (s, e) => { if (survol != null) { survol = null; MettreApercu(); } };

            Window.DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) zoneDepot.Visibility = Visibility.Visible; };
            Window.DragLeave += (s, e) => zoneDepot.Visibility = Visibility.Collapsed;
            Window.Drop += DeposerFichiers;

            boutonAppliquer.Click += (s, e) => Appliquer();
            F<Button>("BoutonDossier").Click += (s, e) => OuvrirDossierPacks();
            F<Button>("BoutonToutRetirer").Click += (s, e) => ToutRetirer();
            F<Button>("BoutonPhoto").Click += (s, e) => Photo();
            boutonPause.Click += (s, e) => { reglages.Pause = !reglages.Pause; reglages.Sauver(); Envoyer(); MajPause(); };
            caseDemarrage.IsChecked = DemarrageActif();
            caseDemarrage.Click += (s, e) => Demarrage(caseDemarrage.IsChecked == true);

            scene.Children.Add(apercu);
            animApercu = new DispatcherTimer(TimeSpan.FromMilliseconds(33), DispatcherPriority.Render, (s, e) =>
            {
                double t = chrono.Elapsed.TotalSeconds; apercu.Avancer(t - avant); avant = t;
            }, Window.Dispatcher);

            Window.Closing += (s, e) =>
            {
                if (quitter) return;
                if (occupe || !QuitterSansPerdreJeu()) { e.Cancel = true; return; }
                if (modifie && MessageBox.Show(Window, "Tu as changé des packs sans cliquer sur « Appliquer ».\n\nLes appliquer maintenant ?", "Fenêtres texturées",
                        MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes) AppliquerFenetres();
                if (reglages.Applis.Any(a => a.Packs.Count > 0) && !reglages.Pause)
                {
                    e.Cancel = true; Window.Hide(); animApercu.Stop();
                    if (!bulleMontree) { bulleMontree = true; plateau.ShowBalloonTip(5000, "Fenêtres texturées", "Les thèmes restent actifs. Clique sur cette icône pour les changer ou tout arrêter.", System.Windows.Forms.ToolTipIcon.Info); }
                }
                else Quitter();
            };

            moteur.Demarrer();
            moteur.Change += () => Window.Dispatcher.BeginInvoke(new Action(MajEtat));
            Envoyer();
            CreerPlateau();
            InitJeux();
            ConstruireCartes();
            Selectionner(reglages.Applis.FirstOrDefault());
            MajPause();
            if (!cache) { Window.Show(); animApercu.Start(); }
        }

        // ---------- packs et cartes
        void ChargerPacks()
        {
            packs = LecteurDePacks.Tous();
            videDispos.Text = packs.Count == 0 ? "Aucun pack dans le dossier « packs ».\n\nDépose un pack (dossier ou .zip) sur cette fenêtre." : "Tous les packs sont déjà actifs.";
        }

        void ConstruireCartes()
        {
            cartes.Children.Clear();
            foreach (var a in reglages.Applis)
            {
                var b = Carte(a.Icone, a.Nom, a.Packs.Count > 0 ? a.Packs.Count + " pack" + (a.Packs.Count > 1 ? "s" : "") : "aucun pack");
                b.Tag = a;
                if (a == courante) { b.BorderBrush = Brushes.White; b.Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x2A, 0x4A, 0x22)); }
                b.Click += (s, e) => Selectionner(a);
                var menu = new ContextMenu();
                var retirer = new MenuItem { Header = "Retirer « " + a.Nom + " » de la liste" };
                retirer.Click += (s, e) => { reglages.Applis.Remove(a); reglages.Sauver(); Envoyer(); ConstruireCartes(); if (courante == a) Selectionner(reglages.Applis.FirstOrDefault()); };
                menu.Items.Add(retirer);
                b.ContextMenu = menu;
                cartes.Children.Add(b);
            }
            AjouterCartesJeux();   // Among Us, Minecraft, Roblox... (FenetreJeux.cs)
            var plus = Carte(null, "+ Ajouter", "une appli ou un jeu");
            plus.Click += (s, e) =>
            {
                var menu = new ContextMenu { PlacementTarget = plus, Placement = PlacementMode.Bottom };
                var fenetre = new MenuItem { Header = "Habiller la fenêtre d'une appli (ouverte ou installée)..." };
                fenetre.Click += (s2, e2) => AjouterAppli();
                var images = new MenuItem { Header = "Changer les images d'un jeu ou d'un programme (.exe)..." };
                images.Click += (s2, e2) => AjouterProgramme();
                menu.Items.Add(fenetre); menu.Items.Add(images);
                menu.IsOpen = true;
            };
            cartes.Children.Add(plus);
        }

        Button Carte(ImageSource icone, string nom, string sous)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            if (icone != null) sp.Children.Add(new Image { Source = icone, Width = 32, Height = 32, Margin = new Thickness(0, 0, 9, 0) });
            var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            t.Children.Add(new TextBlock { Text = nom, FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White });
            t.Children.Add(new TextBlock { Text = sous, FontSize = 11.5, Foreground = new SolidColorBrush(Color.FromRgb(0xB4, 0xB4, 0xB4)) });
            sp.Children.Add(t);
            return new Button { Content = sp, Style = (Style)Window.FindResource("Carte") };
        }

        void Selectionner(Appli a)
        {
            if (jeu != null)
            {
                if (!QuitterSansPerdreJeu()) return;
                jeu = null; ModeJeu(false);
            }
            courante = a;
            ConstruireCartes();
            RemplirListes();
            MajEtat();
            photoApercu = null;
            MettreApercu();
        }

        void RemplirListes()
        {
            if (jeu != null) { RemplirListesJeu(); return; }
            actifs.Clear(); dispos.Clear();
            if (courante == null) { videActifs.Visibility = Visibility.Visible; return; }
            foreach (var id in courante.Packs) { var p = packs.FirstOrDefault(x => x.Id == id); if (p != null) actifs.Add(new VuePack { Pack = p }); }
            foreach (var p in packs.Where(x => !courante.Packs.Contains(x.Id))
                                   .OrderByDescending(x => x.Conseille.Any(c => courante.Nom.IndexOf(c, StringComparison.OrdinalIgnoreCase) >= 0)))
                dispos.Add(new VuePack { Pack = p });
            videActifs.Visibility = actifs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            videDispos.Visibility = dispos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void MajEtat()
        {
            if (jeu != null) { MajEtatJeu(false); return; }
            if (courante == null) { texteEtat.Text = "Ajoute une application avec la carte « + Ajouter une appli »."; texteMethode.Text = ""; return; }
            var h = Fenetres.Trouver(courante);
            bool ouverte = h != IntPtr.Zero;
            pastille.Fill = ouverte ? Brushes.LimeGreen : Brushes.Gray;
            texteEtat.Text = courante.Nom + (ouverte ? " est ouverte" : " n'est pas ouverte : son thème se mettra tout seul quand tu l'ouvriras");
            texteMethode.Text = (reglages.Pause ? "⏸ Thèmes en pause. " : "") +
                (moteur.NombreHabillees > 0 ? moteur.NombreHabillees + " fenêtre(s) habillée(s) en ce moment." : "Aucune fenêtre habillée en ce moment.");
        }

        void MajPause() => boutonPause.Content = reglages.Pause ? "▶ Reprendre les thèmes" : "⏸ Pause";

        void Modifie()
        {
            if (jeu != null) { ModifieJeu(); return; }
            modifie = true;
            RemplirListes();
            ConstruireCartes();
            MettreApercu();
            texteResultat.Text = "Clique sur « Appliquer » pour mettre ces packs sur " + courante.Nom + ".";
            boutonAppliquer.Background = new SolidColorBrush(Color.FromRgb(0x4F, 0xB0, 0x33));
        }

        void Appliquer() { if (jeu != null) AppliquerJeu(); else AppliquerFenetres(); }

        void AppliquerFenetres()
        {
            reglages.Sauver();
            Envoyer();
            modifie = false;
            boutonAppliquer.Background = new SolidColorBrush(Color.FromRgb(0x3C, 0x85, 0x27));
            if (courante != null)
                texteResultat.Text = courante.Packs.Count == 0 ? courante.Nom + " a retrouvé son look d'origine."
                    : Fenetres.Trouver(courante) != IntPtr.Zero ? "C'est fait ! Regarde ta fenêtre " + courante.Nom + "."
                    : "C'est enregistré : ouvre " + courante.Nom + " pour voir son nouveau thème.";
            ConstruireCartes();
        }

        Composition CompositionDe(IEnumerable<string> ids) => Composition.Depuis(ids.Select(id => packs.FirstOrDefault(p => p.Id == id)));

        void Envoyer()
        {
            var compos = reglages.Applis.ToDictionary(a => a.Id, a => CompositionDe(a.Packs));
            moteur.Appliquer(reglages, compos);
        }

        // ---------- glisser-déposer entre les deux listes
        static VuePack Element(DependencyObject d)
        {
            while (d != null && !(d is ListBoxItem)) { if (d is ButtonBase) return null; d = VisualTreeHelper.GetParent(d); }
            return (d as ListBoxItem)?.DataContext as VuePack;
        }

        void SourisBouge(object s, MouseEventArgs e)
        {
            if (tire == null || e.LeftButton != MouseButtonState.Pressed) return;
            var p = e.GetPosition(null);
            if (Math.Abs(p.X - depart.X) < 6 && Math.Abs(p.Y - depart.Y) < 6) return;
            var v = tire; tire = null;
            DragDrop.DoDragDrop((DependencyObject)s, v, DragDropEffects.Move);
        }

        void Deposer(object s, DragEventArgs e)
        {
            var l = ListeCourante;   // ids des packs de l'appli, ou fichiers des packs du jeu
            if (!(e.Data.GetData(typeof(VuePack)) is VuePack v) || l == null || occupe) return;
            e.Handled = true;
            l.Remove(v.Cle);
            if (s == listeActifs)
            {
                int i = actifs.Count;
                for (int k = 0; k < listeActifs.Items.Count; k++)
                {
                    var c = listeActifs.ItemContainerGenerator.ContainerFromIndex(k) as ListBoxItem;
                    if (c != null && e.GetPosition(c).Y < c.ActualHeight / 2) { i = k; break; }
                }
                var ordre = actifs.Select(x => x.Cle).Where(x => x != v.Cle).ToList();
                int avantMoi = actifs.Take(i).Count(x => x.Cle != v.Cle);
                ordre.Insert(Math.Min(avantMoi, ordre.Count), v.Cle);
                l.Clear(); l.AddRange(ordre);
            }
            Modifie();
        }

        void ClicFleche(object s, RoutedEventArgs e)
        {
            var l = ListeCourante;
            if (!(e.OriginalSource is Button b) || !(b.DataContext is VuePack v) || l == null || occupe) return;
            int i = l.IndexOf(v.Cle);
            switch (b.Tag as string)
            {
                case "ajouter": if (i < 0) l.Insert(0, v.Cle); break;
                case "retirer": l.Remove(v.Cle); break;
                case "haut": if (i > 0) { l.RemoveAt(i); l.Insert(i - 1, v.Cle); } break;
                case "bas": if (i >= 0 && i < l.Count - 1) { l.RemoveAt(i); l.Insert(i + 1, v.Cle); } break;
            }
            Modifie();
        }

        void DeposerFichiers(object s, DragEventArgs e)
        {
            zoneDepot.Visibility = Visibility.Collapsed;
            if (!(e.Data.GetData(DataFormats.FileDrop) is string[] f)) return;
            if (jeu != null) { if (!occupe) ImporterJeu(f); return; }
            var ok = new List<string>(); var ko = new List<string>();
            foreach (var x in f) { try { ok.Add(LecteurDePacks.Importer(x)); } catch (Exception ex) { ko.Add(System.IO.Path.GetFileName(x) + " (" + ex.Message + ")"); } }
            ChargerPacks(); RemplirListes();
            texteResultat.Text = (ok.Count > 0 ? "Ajouté : " + string.Join(", ", ok) + ". " : "") + (ko.Count > 0 ? "Pas un pack : " + string.Join(", ", ko) : "");
        }

        // ---------- aperçu
        void MettreApercu()
        {
            if (jeu != null) { MettreApercuJeu(); return; }
            if (courante == null) { apercu.Definir(null, Rect.Empty); return; }
            var ids = courante.Packs.ToList();
            if (survol != null && !ids.Contains(survol.Pack.Id)) ids.Insert(0, survol.Pack.Id);
            var c = CompositionDe(ids);
            var h = Fenetres.Trouver(courante);
            if (photoApercu == null || photoDe != h)
            {
                photoDe = h;
                photoApercu = h != IntPtr.Zero ? CaptureGdi.PhotoFenetre(h) : null;
                if (photoApercu != null && photoApercu.PixelWidth > 1400) photoApercu = Outils.Reduire(photoApercu, 1400, 1400);
                sousTitreApercu.Text = photoApercu != null ? "ta vraie fenêtre " + courante.Nom : "fenêtre d'exemple (ouvre " + courante.Nom + " pour voir la vraie)";
                if (photoApercu == null) photoApercu = Apercu.FenetreExemple(courante, 1100, 700);
            }
            double l = photoApercu.PixelWidth, ht = photoApercu.PixelHeight, m = Habilleur.Marge;
            scene.Width = l + 2 * m; scene.Height = ht + 2 * m;
            apercu.Definir(c, new Rect(m, m, l, ht), c.AFiltre ? new Traitement(c.Filtre).TraiterImage(photoApercu) : (ImageSource)photoApercu);
        }

        void Photo()
        {
            if (courante == null) return;
            var h = Fenetres.Trouver(courante);
            var img = h == IntPtr.Zero ? null : CaptureGdi.PhotoFenetre(h);
            if (img == null) { texteResultat.Text = "Ouvre d'abord " + courante.Nom + " (pas réduite) pour la prendre en photo."; return; }
            var dossier = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Fenêtres texturées");
            var f = System.IO.Path.Combine(dossier, Outils.Slug(courante.Nom) + " " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss") + ".png");
            Outils.EnregistrerPng(Apercu.Rendre(img, CompositionDe(courante.Packs), 4, Natif.GetDpiForWindow(h) / 96.0), f);
            texteResultat.Text = "Photo enregistrée dans Images\\Fenêtres texturées.";
            Process.Start(f);
        }

        // ---------- ajouter une application
        void AjouterAppli()
        {
            var w = new Window
            {
                Title = "Ajouter une appli", Width = 560, Height = 640, Owner = Window, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = new SolidColorBrush(Color.FromRgb(0x1A, 0x14, 0x0F)), FontFamily = new FontFamily("Segoe UI")
            };
            var dp = new DockPanel { Margin = new Thickness(14) };
            var titre = new TextBlock { Text = "Choisis l'application à habiller", Foreground = Brushes.White, FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(titre, Dock.Top); dp.Children.Add(titre);
            var recherche = new TextBox { FontSize = 15, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(recherche, Dock.Top); dp.Children.Add(recherche);
            var liste = new ListBox { Background = new SolidColorBrush(Color.FromArgb(0xB4, 0, 0, 0)), Foreground = Brushes.White, BorderThickness = new Thickness(0) };
            dp.Children.Add(liste);
            w.Content = dp;
            var choix = new List<Tuple<string, ImageSource, Func<Appli>>>();
            foreach (var f in Fenetres.Principales().Where(x => !string.IsNullOrWhiteSpace(x.Titre)))
            {
                var ff = f;
                choix.Add(Tuple.Create("🟢 " + f.Titre + "  (" + f.NomExe + ")", (ImageSource)Catalogue.Icone(f.Aumid != null ? "shell:AppsFolder\\" + f.Aumid : f.Exe, 32), new Func<Appli>(() => Catalogue.VersAppli(ff))));
            }
            foreach (var a in Catalogue.Lister())
            {
                var aa = a;
                choix.Add(Tuple.Create(a.Nom, (ImageSource)null, new Func<Appli>(() => Catalogue.VersAppli(aa))));
            }
            Action remplir = () =>
            {
                liste.Items.Clear();
                foreach (var c in choix.Where(x => recherche.Text.Length == 0 || x.Item1.IndexOf(recherche.Text, StringComparison.CurrentCultureIgnoreCase) >= 0).Take(300))
                {
                    var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 3, 2, 3), Tag = c };
                    sp.Children.Add(new Image { Source = c.Item2, Width = 24, Height = 24, Margin = new Thickness(0, 0, 8, 0) });
                    sp.Children.Add(new TextBlock { Text = c.Item1, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
                    liste.Items.Add(sp);
                }
            };
            recherche.TextChanged += (s, e) => remplir();
            liste.MouseDoubleClick += (s, e) =>
            {
                if (!((liste.SelectedItem as StackPanel)?.Tag is Tuple<string, ImageSource, Func<Appli>> c)) return;
                var a = c.Item3();
                var deja = reglages.Applis.FirstOrDefault(x => (x.Aumid != null && x.Aumid == a.Aumid) || (x.Exe != null && x.Exe == a.Exe));
                if (deja == null)
                {
                    while (reglages.Applis.Any(x => x.Id == a.Id)) a.Id += "-2";
                    a.Icone = Catalogue.Icone(a.SourceIcone, 48);
                    reglages.Applis.Add(a); reglages.Sauver(); Envoyer();
                    deja = a;
                }
                w.Close();
                Selectionner(deja);
            };
            remplir();
            recherche.Focus();
            w.ShowDialog();
        }

        // ---------- icône près de l'horloge, démarrage avec Windows
        // Les captures d'écran de Windows ne voient pas les calques : cette photo-ci, si (enregistrée + copiée pour Ctrl+V)
        void PrendrePhotos()
        {
            if (moteur.NombreHabillees == 0)
            {
                plateau.ShowBalloonTip(4000, "Fenêtres texturées", "Aucune fenêtre n'est habillée en ce moment : applique d'abord un pack, puis refais Ctrl+Alt+P.",
                    System.Windows.Forms.ToolTipIcon.Info);
                return;
            }
            var debut = DateTime.Now.AddSeconds(-1);
            System.Threading.Interlocked.Increment(ref Habilleur.DemandePhotos);
            int essais = 0;
            var minuteur = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            minuteur.Tick += (s, e) =>
            {
                var pretes = new DirectoryInfo(Habilleur.DossierPhotos).GetFiles("*.png")
                    .Where(f => f.LastWriteTime >= debut && !f.Name.Contains("(sans thème)")
                                && File.Exists(System.IO.Path.Combine(f.DirectoryName, System.IO.Path.GetFileNameWithoutExtension(f.Name) + " (sans thème).png")))
                    .OrderBy(f => f.Name).ToList();
                if (pretes.Count == 0 && ++essais < 10) return;
                minuteur.Stop();
                if (pretes.Count == 0)
                {
                    plateau.ShowBalloonTip(4000, "Fenêtres texturées", "La photo n'a pas marché : la fenêtre habillée doit être visible (pas réduite).", System.Windows.Forms.ToolTipIcon.Warning);
                    return;
                }
                try { System.Windows.Clipboard.SetImage(Outils.ChargerImage(pretes[0].FullName)); } catch (Exception ex) { Outils.Journal("Photo vers le presse-papiers : " + ex.Message); }
                plateau.ShowBalloonTip(5000, "Fenêtres texturées", "📷 Photo prise avec les thèmes ! Colle-la où tu veux avec Ctrl+V. Elle est aussi dans le dossier Photos (clic droit sur cette icône).",
                    System.Windows.Forms.ToolTipIcon.Info);
            };
            minuteur.Start();
        }

        void CreerPlateau()
        {
            plateau = new System.Windows.Forms.NotifyIcon { Text = "Fenêtres texturées", Visible = true };
            try { plateau.Icon = new System.Drawing.Icon(typeof(Fenetre).Assembly.GetManifestResourceStream("icone.ico")); } catch { plateau.Icon = System.Drawing.SystemIcons.Application; }
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("Ouvrir Fenêtres texturées", null, (s, e) => Montrer());
            menu.Items.Add("Pause / reprendre les thèmes", null, (s, e) => { reglages.Pause = !reglages.Pause; reglages.Sauver(); Envoyer(); MajPause(); MajEtat(); });
            menu.Items.Add("Prendre une photo des thèmes (Ctrl+Alt+P)", null, (s, e) => PrendrePhotos());
            menu.Items.Add("Ouvrir le dossier des photos", null, (s, e) => System.Diagnostics.Process.Start("explorer.exe", "\"" + Habilleur.DossierPhotos + "\""));
            menu.Items.Add("Quitter (retire les thèmes)", null, (s, e) => Quitter());
            plateau.ContextMenuStrip = menu;
            var disp = System.Windows.Threading.Dispatcher.CurrentDispatcher;
            new System.Threading.Thread(() =>
            {
                if (!Natif.RegisterHotKey(IntPtr.Zero, 1, 0x4003 /* Ctrl+Alt, sans répétition */, 0x50 /* P */)) { Outils.Journal("Raccourci Ctrl+Alt+P déjà pris"); return; }
                while (Natif.GetMessage(out var m, IntPtr.Zero, 0, 0) > 0)
                    if (m.message == 0x0312) disp.BeginInvoke(new Action(PrendrePhotos));
            }) { IsBackground = true, Name = "Raccourci photo" }.Start();
            plateau.MouseClick += (s, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) Montrer(); };
        }

        public void Montrer()
        {
            Window.Show();
            if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal;
            Window.Activate();
            photoApercu = null; MajEtat(); MettreApercu();
            if (jeu == null) animApercu.Start();
        }

        public void Quitter()
        {
            quitter = true;
            moteur.Arreter();
            if (plateau != null) { plateau.Visible = false; plateau.Dispose(); }
            Application.Current.Shutdown();
        }

        const string CleRun = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static bool DemarrageActif() { using (var k = Registry.CurrentUser.OpenSubKey(CleRun)) return k?.GetValue("Fenêtres texturées") != null; }

        void Demarrage(bool oui)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(CleRun))
            {
                if (oui) k.SetValue("Fenêtres texturées", "\"" + Process.GetCurrentProcess().MainModule.FileName + "\" --demarrage");
                else k.DeleteValue("Fenêtres texturées", false);
            }
            texteResultat.Text = oui ? "Les thèmes se remettront tout seuls quand l'ordinateur démarre." : "L'appli ne se lancera plus au démarrage.";
        }

        // ---------- image de la fenêtre sans l'afficher (vérification)
        public int Capturer(string png, string appli, string listePacks)
        {
            Window.Show(); Window.Hide();
            Window.Left = -30000; Window.Width = 1280; Window.Height = 820;
            var a = reglages.Applis.FirstOrDefault(x => x.Id == appli || x.Nom == appli);
            bool unJeu = a == null && appli != null && CapturerJeu(appli, listePacks);   // Among Us, Minecraft, Roblox...
            if (!unJeu)
            {
                if (a != null && listePacks != null)
                    a.Packs = listePacks.Split('|').Select(n => packs.FirstOrDefault(p => p.Id == n || p.Nom == n)?.Id).Where(x => x != null).ToList();
                Selectionner(a ?? courante);
            }
            Window.Show();
            Window.UpdateLayout();
            for (int i = 0; i < 20; i++) apercu.Avancer(0.1);
            var c = (FrameworkElement)Window.Content;
            var rtb = new RenderTargetBitmap((int)c.ActualWidth, (int)c.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            var fond = new DrawingVisual();
            using (var dc = fond.RenderOpen()) dc.DrawRectangle(Window.Background, null, new Rect(0, 0, c.ActualWidth, c.ActualHeight));
            rtb.Render(fond); rtb.Render(c);
            Outils.EnregistrerPng(rtb, png);
            Quitter();
            return 0;
        }
    }

    public static class Apercu
    {
        // Une fausse fenêtre d'application, quand la vraie n'est pas ouverte
        public static BitmapSource FenetreExemple(Appli a, int l, int h)
        {
            var dv = new DrawingVisual();
            var hasard = new Random(a?.Nom?.GetHashCode() ?? 1);
            Brush B(byte r, byte g, byte b) => new SolidColorBrush(Color.FromRgb(r, g, b));
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(B(0x16, 0x17, 0x1A), null, new Rect(0, 0, l, h));
                dc.DrawRectangle(B(0x22, 0x24, 0x28), null, new Rect(0, 0, l, 38));
                if (a?.Icone != null) dc.DrawImage(a.Icone, new Rect(10, 7, 24, 24));
                var tf = new Typeface("Segoe UI");
                dc.DrawText(new FormattedText(a?.Nom ?? "Application", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, tf, 14, Brushes.White, 1.0), new Point(42, 10));
                foreach (var x in new[] { l - 46, l - 92, l - 138 }) dc.DrawRectangle(B(0x3A, 0x3D, 0x42), null, new Rect(x + 16, 18, 12, 2));
                dc.DrawRectangle(B(0x1D, 0x1F, 0x23), null, new Rect(0, 38, 280, h - 38));
                for (int i = 0; i < 9; i++)
                {
                    double y = 56 + i * 68;
                    dc.DrawEllipse(B((byte)hasard.Next(60, 200), (byte)hasard.Next(60, 200), (byte)hasard.Next(60, 200)), null, new Point(36, y + 18), 20, 20);
                    dc.DrawRectangle(B(0xE8, 0xE8, 0xE8), null, new Rect(68, y + 6, 90 + hasard.Next(80), 9));
                    dc.DrawRectangle(B(0x7A, 0x7F, 0x86), null, new Rect(68, y + 24, 120 + hasard.Next(70), 7));
                }
                for (int i = 0; i < 6; i++)
                {
                    bool moi = i % 2 == 1; double lw = 220 + hasard.Next(200), y = 70 + i * 92;
                    var r = new Rect(moi ? l - 40 - lw : 310, y, lw, 64);
                    dc.DrawRoundedRectangle(moi ? B(0x00, 0x5C, 0x4B) : B(0x2A, 0x2F, 0x32), null, r, 10, 10);
                    dc.DrawRectangle(B(0xF0, 0xF0, 0xF0), null, new Rect(r.X + 14, r.Y + 16, lw - 60, 8));
                    dc.DrawRectangle(B(0xC8, 0xC8, 0xC8), null, new Rect(r.X + 14, r.Y + 34, lw - 110, 8));
                }
                dc.DrawRoundedRectangle(B(0x2A, 0x2F, 0x32), null, new Rect(310, h - 58, l - 350, 40), 20, 20);
            }
            var rtb = new RenderTargetBitmap(l, h, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        // Image finale : la fenêtre transformée + l'habillage (avec ce qui dépasse), comme à l'écran
        public static BitmapSource Rendre(BitmapSource fenetre, Composition c, double secondes, double echelle = 1)
        {
            double m = Habilleur.Marge, l = fenetre.PixelWidth / echelle, h = fenetre.PixelHeight / echelle;
            var hab = new Habillage();
            hab.Definir(c, new Rect(m, m, l, h), c.AFiltre ? new Traitement(c.Filtre).TraiterImage(fenetre) : (ImageSource)fenetre);
            for (double t = 0; t < secondes; t += 1 / 30.0) hab.Avancer(1 / 30.0);
            var taille = new Size(l + 2 * m, h + 2 * m);
            hab.Measure(taille); hab.Arrange(new Rect(taille));
            var rtb = new RenderTargetBitmap((int)Math.Ceiling(taille.Width * echelle), (int)Math.Ceiling(taille.Height * echelle), 96 * echelle, 96 * echelle, PixelFormats.Pbgra32);
            rtb.Render(hab);
            rtb.Freeze();
            return rtb;
        }
    }
}
