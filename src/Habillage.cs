using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FenetresTexturees
{
    // Dessine un habillage (cadre, bandes, autocollants, effets, particules) autour du rectangle d'une fenêtre.
    // Sert à la fois pour les vrais calques posés sur les applis, pour l'aperçu et pour les photos.
    public sealed class Habillage : FrameworkElement
    {
        readonly VisualCollection enfants;
        readonly DrawingVisual contenu = new DrawingVisual(), statique = new DrawingVisual(), particules = new DrawingVisual();
        readonly List<Particule> parts = new List<Particule>();
        readonly Random hasard = new Random();
        Composition compo;
        Rect fen;
        ImageSource image;
        double temps;

        sealed class Particule
        {
            public ParticulesDef Def; public BitmapSource Img;
            public double X, Y, Vx, Vy, Taille, Angle, VAngle, Phase, Vie, VieMax;
        }

        public Habillage()
        {
            enfants = new VisualCollection(this) { contenu, statique, particules };
            RenderOptions.SetBitmapScalingMode(contenu, BitmapScalingMode.NearestNeighbor);
            RenderOptions.SetBitmapScalingMode(statique, BitmapScalingMode.Linear);
            RenderOptions.SetBitmapScalingMode(particules, BitmapScalingMode.Linear);
            IsHitTestVisible = false;
        }

        protected override int VisualChildrenCount => enfants.Count;
        protected override Visual GetVisualChild(int i) => enfants[i];

        public bool AnimationsActives => compo != null && compo.Particules.Count > 0;

        // fenetre : rectangle de l'application, en unités WPF, dans ce contrôle ; image : contenu déjà traité (aperçu, photo)
        public void Definir(Composition c, Rect fenetre, ImageSource contenuTraite = null)
        {
            bool memeTaille = c == compo && Math.Abs(fenetre.Width - fen.Width) < 1 && Math.Abs(fenetre.Height - fen.Height) < 1;
            var ancien = fen;
            compo = c; fen = fenetre; image = contenuTraite;
            using (var dc = contenu.RenderOpen())
                if (image != null)
                {
                    // gros pixels nets : agrandissement sans lissage
                    var g = new DrawingGroup();
                    RenderOptions.SetBitmapScalingMode(g, BitmapScalingMode.NearestNeighbor);
                    g.Children.Add(new ImageDrawing(image, fen));
                    dc.DrawDrawing(g);
                }
            DessinerStatique();
            if (!memeTaille) CreerParticules();
            else { double dx = fen.X - ancien.X, dy = fen.Y - ancien.Y; foreach (var p in parts) { p.X += dx; p.Y += dy; } }
            DessinerParticules();
        }

        public void Avancer(double dt)
        {
            if (compo == null || parts.Count == 0) return;
            dt = Math.Min(dt, 0.1);
            temps += dt;
            foreach (var p in parts) Bouger(p, dt);
            DessinerParticules();
        }

        // ---------- décor fixe
        void DessinerStatique()
        {
            using (var dc = statique.RenderOpen())
            {
                if (compo == null || fen.Width < 20 || fen.Height < 20) return;
                dc.PushClip(new RectangleGeometry(new Rect(fen.X - 400, fen.Y - 400, fen.Width + 800, fen.Height + 800)));
                var e = compo.Effets;
                if (e != null && e.Lignes > 0)
                {
                    var motif = new DrawingBrush(new GeometryDrawing(new SolidColorBrush(Color.FromArgb((byte)(255 * Math.Min(1, e.Lignes)), 0, 0, 0)), null,
                        new RectangleGeometry(new Rect(0, 0, 3, 1)))) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(fen.X, fen.Y, 3, 3), Stretch = Stretch.None };
                    motif.Freeze();
                    dc.DrawRectangle(motif, null, fen);
                }
                if (e != null && e.Vignette > 0)
                {
                    var c = e.CouleurVignette;
                    var g = new RadialGradientBrush { RadiusX = 0.75, RadiusY = 0.75 };
                    g.GradientStops.Add(new GradientStop(Color.FromArgb(0, c.R, c.G, c.B), 0.55));
                    g.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(255 * Math.Min(1, e.Vignette)), c.R, c.G, c.B), 1.05));
                    g.Freeze();
                    dc.DrawRectangle(g, null, fen);
                }
                if (compo.Cadre != null) Cadre(dc, compo.Cadre);
                if (compo.Bas != null) Bande(dc, compo.Bas, fen.Bottom - compo.Bas.Hauteur + compo.Bas.Decalage);
                if (compo.Haut != null) Bande(dc, compo.Haut, fen.Top + compo.Haut.Decalage);
                foreach (var a in compo.Autocollants) Autocollant(dc, a);
                dc.Pop();
            }
        }

        static ImageBrush Motif(ImageSource img, Rect tuile)
        {
            var b = new ImageBrush(img) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute, Viewport = tuile, Stretch = Stretch.Fill };
            b.Freeze();
            return b;
        }

        void Cadre(DrawingContext dc, CadreDef c)
        {
            double e = c.Epaisseur, d = c.Decalage;
            var r = new Rect(fen.X - d, fen.Y - d, fen.Width + 2 * d, fen.Height + 2 * d);
            if (r.Width < 3 * e || r.Height < 3 * e) return;
            dc.PushOpacity(c.Opacite);
            if (c.NeufMorceaux)
            {
                // côtés (répétés ou étirés), puis coins
                double th = c.H.PixelWidth * e / Math.Max(1, c.H.PixelHeight), tv = c.G.PixelHeight * e / Math.Max(1, c.G.PixelWidth);
                Cote(dc, c.H, new Rect(r.X + e, r.Y, r.Width - 2 * e, e), c.Repeter ? new Rect(r.X + e, r.Y, th, e) : (Rect?)null);
                Cote(dc, c.B, new Rect(r.X + e, r.Bottom - e, r.Width - 2 * e, e), c.Repeter ? new Rect(r.X + e, r.Bottom - e, th, e) : (Rect?)null);
                Cote(dc, c.G, new Rect(r.X, r.Y + e, e, r.Height - 2 * e), c.Repeter ? new Rect(r.X, r.Y + e, e, tv) : (Rect?)null);
                Cote(dc, c.D, new Rect(r.Right - e, r.Y + e, e, r.Height - 2 * e), c.Repeter ? new Rect(r.Right - e, r.Y + e, e, tv) : (Rect?)null);
                dc.DrawImage(c.HG, new Rect(r.X, r.Y, e, e));
                dc.DrawImage(c.HD, new Rect(r.Right - e, r.Y, e, e));
                dc.DrawImage(c.BG, new Rect(r.X, r.Bottom - e, e, e));
                dc.DrawImage(c.BD, new Rect(r.Right - e, r.Bottom - e, e, e));
            }
            else if (c.Bande != null)
            {
                double t = c.Bande.PixelWidth * e / Math.Max(1, c.Bande.PixelHeight);
                dc.DrawRectangle(Motif(c.BandeV, new Rect(r.X, r.Y, e, t)), null, new Rect(r.X, r.Y, e, r.Height));
                dc.DrawRectangle(Motif(c.BandeV, new Rect(r.Right - e, r.Y, e, t)), null, new Rect(r.Right - e, r.Y, e, r.Height));
                dc.DrawRectangle(Motif(c.Bande, new Rect(r.X, r.Y, t, e)), null, new Rect(r.X, r.Y, r.Width, e));
                dc.DrawRectangle(Motif(c.Bande, new Rect(r.X, r.Bottom - e, t, e)), null, new Rect(r.X, r.Bottom - e, r.Width, e));
            }
            if (c.Coin != null)
            {
                double tc = c.TailleCoin, hc = tc * c.Coin.PixelHeight / Math.Max(1, c.Coin.PixelWidth);
                foreach (var p in new[] { new Point(r.X + e / 2, r.Y + e / 2), new Point(r.Right - e / 2, r.Y + e / 2), new Point(r.X + e / 2, r.Bottom - e / 2), new Point(r.Right - e / 2, r.Bottom - e / 2) })
                    dc.DrawImage(c.Coin, new Rect(p.X - tc / 2, p.Y - hc / 2, tc, hc));
            }
            dc.Pop();
        }

        static void Cote(DrawingContext dc, BitmapSource img, Rect zone, Rect? tuile)
        {
            if (zone.Width <= 0 || zone.Height <= 0) return;
            if (tuile.HasValue) dc.DrawRectangle(Motif(img, tuile.Value), null, zone);
            else dc.DrawImage(img, zone);
        }

        void Bande(DrawingContext dc, BandeDef b, double y)
        {
            double h = b.Hauteur, t = b.Image.PixelWidth * h / Math.Max(1, b.Image.PixelHeight);
            var zone = new Rect(fen.X, y, fen.Width, h);
            dc.PushOpacity(b.Opacite);
            if (b.Etirer || t >= fen.Width * 0.9) dc.DrawImage(b.Image, zone);
            else
            {
                // on centre le motif pour que les deux bords de la fenêtre soient pareils
                double x0 = fen.X + (fen.Width - Math.Floor(fen.Width / t) * t) / 2 - t;
                dc.DrawRectangle(Motif(b.Image, new Rect(x0, y, t, h)), null, zone);
            }
            dc.Pop();
        }

        void Autocollant(DrawingContext dc, AutocollantDef a)
        {
            double l = a.Largeur, h = l * a.Image.PixelHeight / Math.Max(1, a.Image.PixelWidth), cx, cy;
            switch (a.Coin)
            {
                case "haut-droite": cx = fen.Right - a.X; cy = fen.Top + a.Y; break;
                case "bas-gauche": cx = fen.Left + a.X; cy = fen.Bottom - a.Y; break;
                case "bas-droite": cx = fen.Right - a.X; cy = fen.Bottom - a.Y; break;
                case "haut": cx = fen.Left + fen.Width * a.Position; cy = fen.Top + a.Y; break;
                case "bas": cx = fen.Left + fen.Width * a.Position; cy = fen.Bottom - a.Y; break;
                default: cx = fen.Left + a.X; cy = fen.Top + a.Y; break;
            }
            dc.PushOpacity(a.Opacite);
            dc.PushTransform(new RotateTransform(a.Rotation, cx, cy));
            if (a.Miroir) dc.PushTransform(new ScaleTransform(-1, 1, cx, cy));
            dc.DrawImage(a.Image, new Rect(cx - l / 2, cy - h / 2, l, h));
            if (a.Miroir) dc.Pop();
            dc.Pop();
            dc.Pop();
        }

        // ---------- particules (neige, cœurs, étincelles...)
        Rect Zone(ParticulesDef d)
        {
            double hh = compo.Haut != null ? compo.Haut.Hauteur + Math.Max(0, compo.Haut.Decalage) : 70;
            double hb = compo.Bas != null ? compo.Bas.Hauteur : 70;
            switch (d.Zone)
            {
                case "haut": return new Rect(fen.X, fen.Y, fen.Width, Math.Min(fen.Height, hh));
                case "bas": return new Rect(fen.X, Math.Max(fen.Y, fen.Bottom - hb), fen.Width, Math.Min(fen.Height, hb));
                default: return fen;
            }
        }

        void CreerParticules()
        {
            parts.Clear();
            if (compo == null || fen.Width < 50 || fen.Height < 50) return;
            double aire = Math.Max(0.35, Math.Min(2.2, fen.Width * fen.Height / (1280.0 * 800.0)));
            foreach (var d in compo.Particules)
            {
                int n = Math.Max(1, (int)Math.Round(d.Nombre * (d.Zone == "tout" ? aire : Math.Sqrt(aire))));
                for (int i = 0; i < n; i++) { var p = new Particule { Def = d }; Naitre(p, true); parts.Add(p); }
            }
        }

        double Entre(double a, double b) => a + hasard.NextDouble() * (b - a);

        void Naitre(Particule p, bool auHasard)
        {
            var d = p.Def; var z = Zone(d);
            p.Img = d.Images[hasard.Next(d.Images.Length)];
            p.Taille = Entre(d.TailleMin, d.TailleMax);
            double v = Entre(d.VitesseMin, d.VitesseMax) * (0.6 + 0.4 * p.Taille / Math.Max(1, d.TailleMax));
            p.Phase = Entre(0, Math.PI * 2);
            p.Angle = d.Tourne ? Entre(0, 360) : 0;
            p.VAngle = d.Tourne ? Entre(-60, 60) : 0;
            p.X = Entre(z.Left, z.Right);
            switch (d.Sens)
            {
                case "haut": p.Vx = 0; p.Vy = -v; p.Y = auHasard ? Entre(z.Top, z.Bottom) : z.Bottom + p.Taille; break;
                case "flotte":
                case "scintille":
                    p.Y = Entre(z.Top, z.Bottom);
                    double a = Entre(0, Math.PI * 2);
                    p.Vx = d.Sens == "flotte" ? Math.Cos(a) * v * 0.4 : 0; p.Vy = d.Sens == "flotte" ? Math.Sin(a) * v * 0.4 : 0;
                    p.VieMax = d.Sens == "flotte" ? Entre(3, 7) : Entre(0.7, 1.8);
                    p.Vie = auHasard ? Entre(0, p.VieMax) : 0;
                    break;
                default: p.Vx = 0; p.Vy = v; p.Y = auHasard ? Entre(z.Top, z.Bottom) : z.Top - p.Taille; break;
            }
        }

        void Bouger(Particule p, double dt)
        {
            var d = p.Def; var z = Zone(d);
            p.Angle += p.VAngle * dt;
            if (d.Sens == "flotte" || d.Sens == "scintille")
            {
                p.Vie += dt;
                p.X += p.Vx * dt; p.Y += p.Vy * dt;
                if (p.Vie >= p.VieMax) Naitre(p, false);
                return;
            }
            p.X += (p.Vx + d.Vent + Math.Sin(temps * 1.3 + p.Phase) * d.Oscillation) * dt;
            p.Y += p.Vy * dt;
            if (p.X < z.Left - 40) p.X = z.Right + 20; else if (p.X > z.Right + 40) p.X = z.Left - 20;
            if ((d.Sens == "haut" && p.Y < z.Top - p.Taille) || (d.Sens != "haut" && p.Y > z.Bottom + p.Taille)) Naitre(p, false);
        }

        void DessinerParticules()
        {
            using (var dc = particules.RenderOpen())
            {
                if (compo == null || parts.Count == 0) return;
                dc.PushClip(new RectangleGeometry(fen));
                foreach (var p in parts)
                {
                    var d = p.Def;
                    double op = d.Opacite, t = p.Taille;
                    if (d.Sens == "flotte" || d.Sens == "scintille")
                    {
                        double k = Math.Sin(Math.PI * Math.Max(0, Math.Min(1, p.Vie / p.VieMax)));
                        op *= k; if (d.Sens == "scintille") t *= 0.4 + 0.6 * k;
                    }
                    else if (d.Sens == "haut")
                    {
                        var z = Zone(d);
                        op *= Math.Max(0, Math.Min(1, (p.Y - z.Top) / Math.Max(1, z.Height * 0.25)));
                    }
                    if (op <= 0.01) continue;
                    double h = t * p.Img.PixelHeight / Math.Max(1, p.Img.PixelWidth);
                    dc.PushOpacity(op);
                    if (p.Angle != 0) dc.PushTransform(new RotateTransform(p.Angle, p.X, p.Y));
                    dc.DrawImage(p.Img, new Rect(p.X - t / 2, p.Y - h / 2, t, h));
                    if (p.Angle != 0) dc.Pop();
                    dc.Pop();
                }
                dc.Pop();
            }
        }
    }
}
