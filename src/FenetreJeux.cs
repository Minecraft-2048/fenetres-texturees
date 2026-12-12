using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using J = PacksDeTextures;

namespace FenetresTexturees
{
    // Cartes des jeux et des programmes dont les packs REMPLACENT des fichiers d'images (Among Us, Minecraft, Roblox...) :
    // le moteur de l'ancienne appli « Packs de textures » (src\jeux), dans la fenêtre de Fenêtres texturées.
    public partial class Fenetre
    {
        List<J.Cible> jeux = new List<J.Cible>();
        J.Cible jeu;                                              // carte de jeu choisie (null : une appli à habiller)
        readonly List<string> jeuVoulus = new List<string>();     // packs actifs (nom de fichier), celui du haut passe avant
        List<string> jeuAppliques = new List<string>();
        List<J.Pack> jeuPacks = new List<J.Pack>();
        readonly Dictionary<string, string> instanceChoisie = new Dictionary<string, string>();
        readonly Dictionary<string, int> nbAppliques = new Dictionary<string, int>();
        readonly Dictionary<string, Tuple<int, List<Tuple<string, BitmapSource>>>> vignettes = new Dictionary<string, Tuple<int, List<Tuple<string, BitmapSource>>>>();
        J.EtatCible etatJeu; DateTime etatJeuLu;
        bool occupe;
        Button boutonInstance, boutonModele, boutonPhoto;
        TextBlock aideApercu;
        FrameworkElement vueScene; ScrollViewer apercuJeu; WrapPanel mosaique;
        string videActifsFenetres;
        static readonly Brush TexteNormal = Gele(new SolidColorBrush(Color.FromRgb(0xD8, 0xD8, 0xD8)));

        static Brush Gele(Brush b) { b.Freeze(); return b; }

        List<string> ListeCourante => jeu != null ? jeuVoulus : courante?.Packs;
        bool EnAttenteJeu => jeu != null && !jeuVoulus.SequenceEqual(jeuAppliques, StringComparer.OrdinalIgnoreCase);

        void InitJeux()
        {
            T F<T>(string n) where T : class => (T)Window.FindName(n);
            boutonInstance = F<Button>("BoutonInstance"); boutonModele = F<Button>("BoutonModele"); boutonPhoto = F<Button>("BoutonPhoto");
            vueScene = F<FrameworkElement>("VueScene"); apercuJeu = F<ScrollViewer>("ApercuJeu"); mosaique = F<WrapPanel>("MosaiqueJeu");
            videActifsFenetres = videActifs.Text;
            aideApercu = F<TextBlock>("AideApercu");
            boutonInstance.Click += (s, e) => MenuInstances();
            boutonModele.Click += (s, e) => CreerModele();
            // retour dans la fenêtre (après l'Explorateur, le jeu...) : packs ajoutés à la main et état du jeu à jour
            Window.Activated += (s, e) =>
            {
                if (jeu == null || occupe) return;
                string avant = Signature();
                RafraichirJeu(jeuVoulus.ToList());
                if (Signature() != avant) { RemplirListes(); MettreApercu(); MajBoutonAppliquer(); }
                MajEtatJeu(true);
            };
            ChargerJeux();
        }

        string Signature() => string.Join("|", jeuPacks.Select(p => p.Fichier + "/" + p.Origine + "/" + p.Date.Ticks)) + "#" +
                              string.Join("|", jeuAppliques) + "#" + string.Join("|", jeuVoulus);

        void ChargerJeux()
        {
            try { jeux = J.Detecteur.Toutes(); }
            catch (Exception e) { Outils.Journal("Jeux introuvables : " + e.Message); jeux = new List<J.Cible>(); }
            var herbe = BlocHerbe();
            foreach (var c in jeux)
            {
                if (c.Groupe == "Minecraft") c.Icone = herbe;
                else if (c.Icone == null) c.Icone = IconeJeu(c);
                if (c.Groupe == null)
                    try { nbAppliques[c.Id] = c.ActifsEnregistres().Count; } catch { nbAppliques[c.Id] = 0; }
            }
        }

        // ---------- cartes
        void AjouterCartesJeux()
        {
            var groupes = new HashSet<string>();
            foreach (var c in jeux)
            {
                Button b;
                if (c.Groupe != null)
                {
                    if (!groupes.Add(c.Groupe)) continue;
                    string g = c.Groupe;
                    int n = jeux.Count(x => x.Groupe == g);
                    b = Carte(c.Icone, g, n + " instance" + (n > 1 ? "s" : ""));
                    RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.NearestNeighbor);
                    if (jeu != null && jeu.Groupe == g) Choisie(b);
                    b.Click += (s, e) =>
                    {
                        var liste = jeux.Where(x => x.Groupe == g).ToList();
                        J.Cible choix = instanceChoisie.TryGetValue(g, out var id) ? liste.FirstOrDefault(x => x.Id == id) : null;
                        if (liste.Count > 0) ChoisirJeu(choix ?? liste[0]);
                    };
                }
                else
                {
                    var cc = c;
                    nbAppliques.TryGetValue(c.Id, out int n);
                    b = Carte(c.Icone, c.Nom, n > 0 ? n + " pack" + (n > 1 ? "s" : "") : "aucun pack");
                    if (jeu == c) Choisie(b);
                    b.Click += (s, e) => ChoisirJeu(cc);
                    if (c.Personnalisee)
                    {
                        var menu = new ContextMenu();
                        var retirer = new MenuItem { Header = "Retirer « " + c.Nom + " » de la liste" };
                        retirer.Click += (s, e) => RetirerJeu(cc);
                        menu.Items.Add(retirer);
                        b.ContextMenu = menu;
                    }
                }
                cartes.Children.Add(b);
            }
        }

        static void Choisie(Button b) { b.BorderBrush = Brushes.White; b.Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x2A, 0x4A, 0x22)); }

        void ChoisirJeu(J.Cible c)
        {
            if (c == null || c == jeu || occupe) return;
            if (!QuitterSansPerdreJeu()) return;
            jeu = c; courante = null;
            if (c.Groupe != null) instanceChoisie[c.Groupe] = c.Id;
            ModeJeu(true);
            RafraichirJeu(null);
            ConstruireCartes();
            RemplirListes();
            MajEtatJeu(true);
            MettreApercu();
            MajBoutonAppliquer();
        }

        // bascule l'écran entre « appli à habiller » et « jeu dont on remplace les images »
        void ModeJeu(bool oui)
        {
            survol = null;
            boutonPhoto.Visibility = oui ? Visibility.Collapsed : Visibility.Visible;
            boutonInstance.Visibility = oui && jeu is J.CibleMinecraft ? Visibility.Visible : Visibility.Collapsed;
            if (oui && jeu is J.CibleMinecraft m) boutonInstance.Content = "Instance : " + m.Nom + "  ▾";
            boutonModele.Visibility = oui && jeu.PeutCreerModele ? Visibility.Visible : Visibility.Collapsed;
            aideApercu.Text = oui ? "Passe la souris sur un pack pour voir ses images" : "Passe la souris sur un pack à droite pour l'essayer";
            vueScene.Visibility = oui ? Visibility.Collapsed : Visibility.Visible;
            apercuJeu.Visibility = oui ? Visibility.Visible : Visibility.Collapsed;
            if (oui) { animApercu.Stop(); mosaique.Children.Clear(); }
            else if (Window.IsVisible) animApercu.Start();
            videActifs.Text = oui ? "Aucun pack actif : " + jeu.Nom + " garde ses images d'origine.\n\nGlisse un pack ici depuis la droite." : videActifsFenetres;
            if (!oui) videDispos.Text = packs.Count == 0 ? "Aucun pack dans le dossier « packs ».\n\nDépose un pack (dossier ou .zip) sur cette fenêtre." : "Tous les packs sont déjà actifs.";
            texteResultat.Text = ""; texteResultat.ToolTip = null; texteResultat.Foreground = TexteNormal;
        }

        // ---------- listes
        void RafraichirJeu(List<string> voulus)
        {
            if (jeu == null) return;
            try { Directory.CreateDirectory(jeu.DossierPacks); } catch { }
            var nos = J.LecteurDePacks.Lister(jeu.DossierPacks, "app");
            var tous = new List<J.Pack>(nos);
            List<J.Pack> duJeu;
            try { duJeu = jeu.PacksDeLApplication(); } catch (Exception e) { Outils.Journal("Packs de " + jeu.Nom + " : " + e.Message); duJeu = new List<J.Pack>(); }
            foreach (var p in duJeu)
            {
                var meme = nos.FirstOrDefault(n => string.Equals(n.Fichier, p.Fichier, StringComparison.OrdinalIgnoreCase));
                if (meme != null) meme.AussiDansLeJeu = true; else tous.Add(p);
            }
            jeuPacks = tous;
            try { jeuAppliques = jeu.ActifsEnregistres(); } catch { jeuAppliques = new List<string>(); }
            nbAppliques[jeu.Id] = jeuAppliques.Count;
            jeuVoulus.Clear();
            foreach (var n in voulus ?? jeuAppliques)
            {
                var p = tous.FirstOrDefault(x => string.Equals(x.Fichier, n, StringComparison.OrdinalIgnoreCase));
                if (p != null && !jeuVoulus.Contains(p.Fichier)) jeuVoulus.Add(p.Fichier);
            }
            // l'ordre enregistré peut citer un pack disparu : on compare avec ce qui existe encore
            jeuAppliques = jeuAppliques.Where(n => tous.Any(x => string.Equals(x.Fichier, n, StringComparison.OrdinalIgnoreCase))).ToList();
        }

        void RemplirListesJeu()
        {
            actifs.Clear(); dispos.Clear();
            foreach (var n in jeuVoulus) { var p = jeuPacks.FirstOrDefault(x => x.Fichier == n); if (p != null) actifs.Add(new VuePack { Jeu = p, Cible = jeu }); }
            foreach (var p in jeuPacks.Where(x => !jeuVoulus.Contains(x.Fichier)).OrderBy(x => x.Nom, StringComparer.CurrentCultureIgnoreCase))
                dispos.Add(new VuePack { Jeu = p, Cible = jeu });
            videActifs.Visibility = actifs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            videDispos.Visibility = dispos.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            videDispos.Text = (jeuPacks.Count == 0 ? "Aucun pack dans « packs\\" + jeu.DossierPacksNom + " ».\n\n" : "Tous les packs sont actifs.\n\n") +
                              "Dépose un pack (dossier ou .zip) sur cette fenêtre, ou clique sur « Dossier des packs ».\n\n" + jeu.AideFormat;
        }

        List<J.Pack> PacksVoulus() => jeuVoulus.Select(n => jeuPacks.FirstOrDefault(p => p.Fichier == n)).Where(p => p != null).ToList();

        void ModifieJeu()
        {
            RemplirListesJeu();
            MettreApercu();
            MajBoutonAppliquer();
            texteResultat.ToolTip = null; texteResultat.Foreground = TexteNormal;
            texteResultat.Text = EnAttenteJeu ? "Clique sur « Appliquer » pour mettre ces packs sur " + jeu.Nom + "." : "";
        }

        void MajBoutonAppliquer() =>
            boutonAppliquer.Background = new SolidColorBrush(modifie || EnAttenteJeu ? Color.FromRgb(0x4F, 0xB0, 0x33) : Color.FromRgb(0x3C, 0x85, 0x27));

        void MajEtatJeu(bool force)
        {
            if (jeu == null) return;
            if (force || etatJeu == null || (DateTime.Now - etatJeuLu).TotalSeconds > 5)
            {
                try { etatJeu = jeu.Verifier(); }
                catch (Exception ex) { etatJeu = new J.EtatCible { Niveau = J.Niveau.Attention, Message = ex.Message }; }
                etatJeuLu = DateTime.Now;
            }
            texteEtat.Text = etatJeu.Message;
            texteMethode.Text = jeu.Explication;
            pastille.Fill = new SolidColorBrush(etatJeu.Niveau == J.Niveau.Bien ? Color.FromRgb(92, 214, 92)
                : etatJeu.Niveau == J.Niveau.Info ? Color.FromRgb(111, 183, 255)
                : etatJeu.Niveau == J.Niveau.Attention ? Color.FromRgb(255, 179, 71) : Color.FromRgb(255, 95, 95));
        }

        void ToutRetirer()
        {
            if (jeu != null) { jeuVoulus.Clear(); Modifie(); return; }
            if (courante == null) return;
            courante.Packs.Clear(); Modifie();
        }

        void OuvrirDossierPacks()
        {
            string d = jeu != null ? jeu.DossierPacks : Outils.DossierPacks;
            Directory.CreateDirectory(d);
            Process.Start("explorer.exe", "\"" + d + "\"");
        }

        // ---------- aperçu : les images du pack survolé (ou du pack du haut)
        void MettreApercuJeu()
        {
            mosaique.Children.Clear();
            var v = survol != null && survol.Jeu != null ? survol : actifs.FirstOrDefault();
            if (v == null) { sousTitreApercu.Text = "les images d'un pack s'affichent ici"; return; }
            var t = Vignettes(v.Jeu);
            sousTitreApercu.Text = t.Item1 == 0 ? "le pack « " + v.Nom + " » n'a pas d'image"
                : "les images du pack « " + v.Nom + " »" + (t.Item1 > t.Item2.Count ? " (" + t.Item2.Count + " sur " + t.Item1 + ")" : " (" + t.Item1 + ")");
            foreach (var x in t.Item2)
            {
                var im = new Image { Source = x.Item2, Stretch = Stretch.Uniform, Margin = new Thickness(5) };
                RenderOptions.SetBitmapScalingMode(im, x.Item2.PixelWidth <= 64 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
                mosaique.Children.Add(new Border
                {
                    Width = 96, Height = 96, Margin = new Thickness(4), Child = im, ToolTip = x.Item1,
                    Background = new SolidColorBrush(Color.FromArgb(0x50, 0x50, 0x50, 0x50)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), BorderThickness = new Thickness(1)
                });
            }
        }

        // (nombre d'images du pack, vignettes des 60 premières)
        Tuple<int, List<Tuple<string, BitmapSource>>> Vignettes(J.Pack p)
        {
            string cle = p.Chemin + "|" + p.Date.Ticks;
            if (vignettes.TryGetValue(cle, out var t)) return t;
            var l = new List<Tuple<string, BitmapSource>>();
            int total = 0;
            try
            {
                using (var c = new J.ContenuPack(p.Chemin))
                {
                    var imgs = c.Fichiers().Where(J.Images.EstImage)
                        .Where(x => !x.EndsWith("_n.png", StringComparison.OrdinalIgnoreCase) && !x.EndsWith("_s.png", StringComparison.OrdinalIgnoreCase))   // cartes PBR (relief, reflets) : pas des images à montrer
                        .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
                    total = imgs.Count;
                    foreach (var rel in imgs.Take(60))
                        try { var b = J.Images.Charger(c.Lire(rel), rel, 96); if (b != null) l.Add(Tuple.Create(rel, b)); } catch { }
                }
            }
            catch (Exception e) { Outils.Journal("Aperçu de " + p.Chemin + " : " + e.Message); }
            t = Tuple.Create(total, l);
            vignettes[cle] = t;
            return t;
        }

        // ---------- appliquer
        void Occupe(bool oui, string message)
        {
            occupe = oui;
            Window.Cursor = oui ? Cursors.Wait : null;
            if (message != null) { texteResultat.Foreground = TexteNormal; texteResultat.ToolTip = null; texteResultat.Text = message; }
            cartes.IsEnabled = !oui; listeActifs.IsEnabled = !oui; listeDispos.IsEnabled = !oui;
            boutonAppliquer.IsEnabled = !oui; boutonModele.IsEnabled = !oui;
        }

        void ErreurJeu(Exception e)
        {
            Outils.Journal("Erreur : " + e);
            texteResultat.Foreground = new SolidColorBrush(Color.FromRgb(255, 120, 120));
            texteResultat.Text = "Erreur : " + e.Message;
        }

        void AppliquerJeu()
        {
            if (occupe || jeu == null) return;
            if (modifie) AppliquerFenetres();   // des thèmes de fenêtres changés juste avant : on les garde aussi
            J.EtatCible etat;
            try { etat = jeu.Verifier(); } catch (Exception ex) { etat = new J.EtatCible { Pret = false, Message = ex.Message }; }
            if (!etat.Pret)
            {
                MessageBox.Show(Window, etat.Message, "Fenêtres texturées", MessageBoxButton.OK, MessageBoxImage.Information);
                MajEtatJeu(true);
                return;
            }
            var cible = jeu;
            var liste = PacksVoulus();
            Occupe(true, "Application des packs...");
            Task.Run(() => cible.Appliquer(liste, m => Window.Dispatcher.BeginInvoke(new Action(() => texteResultat.Text = m))))
                .ContinueWith(t => Window.Dispatcher.Invoke(() =>
                {
                    Occupe(false, null);
                    if (t.Exception != null) { ErreurJeu(t.Exception.GetBaseException()); return; }
                    var r = t.Result;
                    if (r.BesoinAdmin)
                    {
                        if (MessageBox.Show(Window, r.Resume + "\n\nPour changer ses images, il faut les droits d'administrateur. Windows va te demander l'autorisation. Continuer ?",
                                "Fenêtres texturées", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                            AppliquerEnAdministrateur(cible, liste);
                        return;
                    }
                    TermineJeu(cible, r);
                }));
        }

        void TermineJeu(J.Cible cible, J.Rapport r)
        {
            try { nbAppliques[cible.Id] = cible.ActifsEnregistres().Count; } catch { }
            if (cible == jeu) { RafraichirJeu(null); RemplirListes(); MajEtatJeu(true); MettreApercu(); }
            ConstruireCartes();
            MajBoutonAppliquer();
            texteResultat.Foreground = new SolidColorBrush(r.Reussi ? Color.FromRgb(150, 230, 120) : Color.FromRgb(255, 179, 71));
            texteResultat.Text = (r.Reussi ? "✔ " : "⚠ ") + r.Resume + (r.Details.Count > 0 ? "  (détails : passe la souris ici)" : "");
            texteResultat.ToolTip = r.Details.Count > 0 ? string.Join("\n", r.Details.Take(30)) + (r.Details.Count > 30 ? "\n..." : "") : null;
        }

        void AppliquerEnAdministrateur(J.Cible cible, List<J.Pack> liste)
        {
            Directory.CreateDirectory(cible.DossierDonnees);
            string fichier = Path.Combine(cible.DossierDonnees, "a-appliquer.txt");
            string rapport = Path.Combine(cible.DossierDonnees, "rapport-admin.txt");
            File.WriteAllLines(fichier, liste.Select(p => p.Chemin + "\t" + p.Origine), J.Outils.Utf8);
            if (File.Exists(rapport)) File.Delete(rapport);
            Occupe(true, "En attente de l'autorisation de Windows...");
            Task.Run(() =>
            {
                var psi = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--appliquer \"" + cible.Id + "\"") { Verb = "runas", UseShellExecute = true };
                using (var p = Process.Start(psi)) p.WaitForExit();
            }).ContinueWith(t => Window.Dispatcher.Invoke(() =>
            {
                Occupe(false, null);
                if (t.Exception != null)
                {
                    texteResultat.Foreground = new SolidColorBrush(Color.FromRgb(255, 179, 71));
                    texteResultat.Text = "Annulé : Windows n'a pas donné l'autorisation.";
                    return;
                }
                var lignes = File.Exists(rapport) ? File.ReadAllLines(rapport, J.Outils.Utf8) : new[] { "ERREUR", "Pas de compte rendu." };
                var r = new J.Rapport { Reussi = lignes[0] == "OK", Resume = lignes.Length > 1 ? lignes[1] : "" };
                r.Details.AddRange(lignes.Skip(2));
                TermineJeu(cible, r);
            }));
        }

        // Avant de changer de carte ou de fermer : propose d'appliquer les changements du jeu. Faux si on annule.
        bool QuitterSansPerdreJeu()
        {
            if (occupe) return false;
            if (!EnAttenteJeu) return true;
            var r = MessageBox.Show(Window, "Les changements pour " + jeu.Nom + " ne sont pas appliqués. Les appliquer maintenant ?",
                "Fenêtres texturées", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (r == MessageBoxResult.Cancel) return false;
            if (r == MessageBoxResult.No)
            {
                jeuVoulus.Clear(); jeuVoulus.AddRange(jeuAppliques);
                RemplirListesJeu(); MettreApercu(); MajBoutonAppliquer(); texteResultat.Text = "";
                return true;
            }
            J.EtatCible etat;
            try { etat = jeu.Verifier(); } catch (Exception ex) { etat = new J.EtatCible { Pret = false, Message = ex.Message }; }
            if (!etat.Pret) { MessageBox.Show(Window, etat.Message, "Fenêtres texturées"); return false; }
            Window.Cursor = Cursors.Wait;
            try
            {
                var rap = jeu.Appliquer(PacksVoulus(), null);
                if (rap.BesoinAdmin) { MessageBox.Show(Window, rap.Resume + " Clique sur « Appliquer » pour le faire en administrateur.", "Fenêtres texturées"); return false; }
                TermineJeu(jeu, rap);
                return true;
            }
            catch (Exception e) { ErreurJeu(e); return false; }
            finally { Window.Cursor = null; }
        }

        // ---------- dépôt de packs, pack modèle, instances, programmes ajoutés
        void ImporterJeu(string[] chemins)
        {
            var ajoutes = new List<string>(); var refuses = new List<string>();
            foreach (var c in chemins)
            {
                try
                {
                    if (Directory.Exists(c) || string.Equals(Path.GetExtension(c), ".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        J.LecteurDePacks.Importer(c, jeu.DossierPacks);
                        ajoutes.Add(Path.GetFileName(c.TrimEnd('\\')));
                    }
                    else refuses.Add(Path.GetFileName(c));
                }
                catch (Exception ex) { refuses.Add(Path.GetFileName(c) + " (" + ex.Message + ")"); }
            }
            RafraichirJeu(jeuVoulus.ToList());
            RemplirListes();
            MettreApercu();
            texteResultat.Foreground = TexteNormal; texteResultat.ToolTip = null;
            texteResultat.Text = (ajoutes.Count > 0 ? (ajoutes.Count == 1 ? "Pack « " + ajoutes[0] + " » ajouté : il est à droite. " : ajoutes.Count + " packs ajoutés : ils sont à droite. ") : "") +
                                 (refuses.Count > 0 ? "Pas un pack (il faut un dossier ou un .zip) : " + string.Join(", ", refuses) : "");
        }

        void CreerModele()
        {
            if (!(jeu is J.CibleFichiers c) || occupe) return;
            string racine = c.DossierApplication;
            if (string.IsNullOrEmpty(racine) || !Directory.Exists(racine)) { MessageBox.Show(Window, c.Nom + " est introuvable.", "Fenêtres texturées"); return; }
            long taille = 0; int n = 0;
            foreach (var f in Directory.EnumerateFiles(racine, "*", SearchOption.AllDirectories))
                if (J.Images.EstImage(f)) { n++; try { taille += new FileInfo(f).Length; } catch { } }
            if (n == 0) { MessageBox.Show(Window, "Aucune image en fichier dans " + c.Nom + ".", "Fenêtres texturées"); return; }
            long libre = 0;
            try { libre = new DriveInfo(Path.GetPathRoot(c.DossierPacks)).AvailableFreeSpace; } catch { }
            if (libre > 0 && taille * 2 + 200L * 1024 * 1024 > libre)
            {
                MessageBox.Show(Window, $"Il faudrait environ {J.Outils.Taille(taille * 2)} et il ne reste que {J.Outils.Taille(libre)} sur le disque : le pack modèle n'est pas créé.",
                    "Fenêtres texturées", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string nom = "Modèle - " + J.Outils.NomSur(c.Nom);
            string dest = Path.Combine(c.DossierPacks, nom);
            for (int i = 2; Directory.Exists(dest); i++) dest = Path.Combine(c.DossierPacks, nom + " " + i);
            if (MessageBox.Show(Window, $"Copier les {n} images d'origine de {c.Nom} (environ {J.Outils.Taille(taille)}) dans le pack « {Path.GetFileName(dest)} » ?\n\n" +
                    "Ensuite : retouche les images que tu veux changer, supprime les autres, et active le pack.",
                    "Créer un pack modèle", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            Occupe(true, "Copie des images d'origine...");
            Task.Run(() => c.CreerModele(dest, m => Window.Dispatcher.BeginInvoke(new Action(() => texteResultat.Text = m))))
                .ContinueWith(t => Window.Dispatcher.Invoke(() =>
                {
                    Occupe(false, null);
                    RafraichirJeu(jeuVoulus.ToList()); RemplirListes();
                    if (t.Exception != null) { ErreurJeu(t.Exception.GetBaseException()); return; }
                    texteResultat.Foreground = new SolidColorBrush(Color.FromRgb(150, 230, 120));
                    texteResultat.Text = t.Result.Resume;
                    Process.Start("explorer.exe", "\"" + dest + "\"");
                }));
        }

        void MenuInstances()
        {
            var menu = new ContextMenu { PlacementTarget = boutonInstance, Placement = PlacementMode.Bottom };
            foreach (var m in jeux.OfType<J.CibleMinecraft>())
            {
                var item = new MenuItem { Header = m.Nom + "   (" + m.SousTitre + ")", IsChecked = m == jeu };
                var mm = m;
                item.Click += (s, e) => ChoisirJeu(mm);
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        void AjouterProgramme()
        {
            var d = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choisis le programme (.exe) du jeu ou de l'application dont tu veux changer les images",
                Filter = "Programmes (*.exe)|*.exe",
                CheckFileExists = true
            };
            if (d.ShowDialog(Window) != true) return;
            if (!QuitterSansPerdreJeu()) return;
            string id = J.Detecteur.AjouterApplication(d.FileName);
            ChargerJeux();
            var c = jeux.FirstOrDefault(x => x.Id == id);
            if (c == null) return;
            jeu = null;
            ChoisirJeu(c);
            int n = 0;
            try
            {
                foreach (var f in Directory.EnumerateFiles(Path.GetDirectoryName(d.FileName), "*", SearchOption.AllDirectories))
                    if (J.Images.EstImage(f) && ++n >= 20000) break;
            }
            catch { }
            MessageBox.Show(Window, c.Nom + " est ajoutée.\n\n" +
                (n == 0
                    ? "Je ne trouve aucune image en fichier dans son dossier : ses images sont sûrement rangées dans des fichiers spéciaux, et un pack ne pourra rien y changer."
                    : n + (n >= 20000 ? "+" : "") + " image(s) trouvée(s) dans son dossier.\n\nPour savoir quoi changer : « Créer un pack modèle » copie toutes ses images d'origine dans un nouveau pack, que tu peux retoucher."),
                "Fenêtres texturées", MessageBoxButton.OK, n == 0 ? MessageBoxImage.Warning : MessageBoxImage.Information);
        }

        void RetirerJeu(J.Cible c)
        {
            if (occupe) return;
            int n = 0;
            try { n = c.ActifsEnregistres().Count; } catch { }
            if (n > 0)
            {
                MessageBox.Show(Window, "Des packs sont encore appliqués à " + c.Nom + ".\nChoisis-la, clique sur « Tout retirer » puis « Appliquer », et recommence.",
                    "Fenêtres texturées", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (MessageBox.Show(Window, "Retirer « " + c.Nom + " » de la liste ? (Ses packs restent dans le dossier « packs ».)",
                    "Fenêtres texturées", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
            bool choisie = jeu == c;
            J.Detecteur.RetirerApplication(c);
            ChargerJeux();
            if (choisie) { jeu = null; ModeJeu(false); Selectionner(reglages.Applis.FirstOrDefault()); }
            else { if (jeu != null) jeu = jeux.FirstOrDefault(x => x.Id == jeu.Id); ConstruireCartes(); }
        }

        // ---------- icônes
        static ImageSource IconeJeu(J.Cible c)
        {
            // jeux du Microsoft Store / Xbox : leur logo (leur .exe n'a souvent pas d'icône à lui)
            try
            {
                string d = c.DossierApplication;
                if (!string.IsNullOrEmpty(d) && Directory.Exists(d))
                    foreach (var f in from sous in new[] { "", "Assets" }
                                      from n in new[] { "Square150x150Logo.png", "LargeLogo.png", "StoreLogo.png", "Square44x44Logo.png", "SmallLogo.png" }
                                      select Path.Combine(d, sous, n))
                    {
                        if (!File.Exists(f)) continue;
                        var b = new BitmapImage();
                        b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.UriSource = new Uri(f); b.DecodePixelWidth = 96; b.EndInit();
                        b.Freeze();
                        return b;
                    }
            }
            catch { }
            string exe = c is J.CibleAmongUs au ? au.Exe : (c as J.CibleFichiers)?.Exe;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
            {
                try
                {
                    using (var ico = System.Drawing.Icon.ExtractAssociatedIcon(exe))
                    {
                        var s = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(ico.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        s.Freeze();
                        return s;
                    }
                }
                catch { }
            }
            return null;
        }

        // bloc d'herbe en pixels pour la carte Minecraft
        static BitmapSource BlocHerbe()
        {
            var h = new Random(3);
            var b = new J.Bgra(16, 16);
            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                {
                    bool herbe = y < 4 || (y < 6 && h.Next(3) == 0);
                    int v = h.Next(-18, 18);
                    int r = herbe ? 96 + v : 134 + v, g = herbe ? 170 + v : 96 + v, bl = herbe ? 52 + v / 2 : 67 + v;
                    int i = (y * 16 + x) * 4;
                    b.P[i] = J.Bgra.Octet(bl); b.P[i + 1] = J.Bgra.Octet(g); b.P[i + 2] = J.Bgra.Octet(r); b.P[i + 3] = 255;
                }
            return b.VersWpf();
        }

        // ---------- capture (vérification) : « --capture <png> <jeu> "<Pack1|Pack2>" »
        bool CapturerJeu(string nom, string liste)
        {
            var c = jeux.FirstOrDefault(x => x.Id == nom || x.Nom == nom) ?? jeux.FirstOrDefault(x => x.Groupe == nom);
            if (c == null) return false;
            ChoisirJeu(c);
            if (liste != null)
            {
                jeuVoulus.Clear();
                foreach (var n in liste.Split('|'))
                {
                    var p = jeuPacks.FirstOrDefault(x => x.Nom == n || x.Fichier == n);
                    if (p != null && !jeuVoulus.Contains(p.Fichier)) jeuVoulus.Add(p.Fichier);
                }
                ModifieJeu();
            }
            return true;
        }
    }

    // « --appliquer <id> » : relancé en administrateur pour un jeu rangé dans un dossier protégé (Program Files...)
    public static class AdministrateurJeux
    {
        public static int Appliquer(string id)
        {
            var cible = J.Detecteur.Toutes().FirstOrDefault(c => c.Id == id);
            string dossier = Path.Combine(J.Outils.DossierDonnees, id);
            string liste = Path.Combine(dossier, "a-appliquer.txt");
            string rapport = Path.Combine(dossier, "rapport-admin.txt");
            try
            {
                if (cible == null || !File.Exists(liste)) { File.WriteAllText(rapport, "ERREUR\nApplication introuvable.", J.Outils.Utf8); return 2; }
                var packs = File.ReadAllLines(liste, J.Outils.Utf8).Where(l => l.Trim().Length > 0)
                    .Select(l => J.LecteurDePacks.Lire(l.Split('\t')[0], l.Split('\t').Length > 1 ? l.Split('\t')[1] : "app")).ToList();
                var r = cible.Appliquer(packs, null);
                File.WriteAllText(rapport, (r.Reussi ? "OK" : "ERREUR") + "\n" + r.Resume + "\n" + string.Join("\n", r.Details), J.Outils.Utf8);
                return r.Reussi ? 0 : 1;
            }
            catch (Exception e)
            {
                File.WriteAllText(rapport, "ERREUR\n" + e.Message, J.Outils.Utf8);
                return 3;
            }
        }
    }
}
