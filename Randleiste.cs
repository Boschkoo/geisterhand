// Die Leiste am rechten Rand des Vollbilds: Hier liegen die minimierten Fenster, ein Klick holt sie zurück.
// Gezeigt werden die Fenster des versteckten Bildschirms und dazu die gewöhnlichen Fenster des Nutzers, die auf diesem Monitor minimiert wurden:
// Das Vollbild verdeckt dessen Startleiste, ohne diese Leiste käme der Nutzer an sie nicht mehr heran.
// Schmal zeigt sie nur Symbole, unter dem Mauszeiger klappt sie zu Karten mit Vorschaubild auf. Ist nichts minimiert, ist sie weg.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Geisterhand
{
    sealed class Randleiste : Control
    {
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint was);
        [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")] static extern IntPtr Klassenwert(IntPtr h, int index);
        [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr ziel, IntPtr quelle, out IntPtr bild);
        [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr bild);
        [DllImport("dwmapi.dll")] static extern int DwmQueryThumbnailSourceSize(IntPtr bild, out Size groesse);
        [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr bild, ref VORSCHAU v);
        [StructLayout(LayoutKind.Sequential)]
        struct VORSCHAU { public int flags; public RECT ziel, quelle; public byte deckkraft; [MarshalAs(UnmanagedType.Bool)] public bool sichtbar, nurInhalt; }

        /// <summary>Ein minimiertes Fenster.</summary>
        sealed class Punkt
        {
            public IntPtr H;
            public string Titel, Name;
            public bool Versteckt;               // liegt auf dem versteckten Bildschirm (sonst: ein gewöhnliches Fenster des Nutzers)
            public Bitmap Symbol;
            public long Seit;                    // wann es in die Leiste kam, für das kurze Aufleuchten
            public IntPtr Dwm;                   // lebende Vorschau von Windows, nur bei gewöhnlichen Fenstern
            public Size DwmGroesse;
        }

        /// <summary>Das vorderste Fenster des versteckten Bildschirms: Von ihm wird ab und zu ein kleines Bild gemerkt.</summary>
        sealed class Vorderstes { public IntPtr H; public RECT R; public long Seit; }

        static readonly Color Grund = Color.FromArgb(236, 0x17, 0x1A, 0x2B), Weiss = Color.FromArgb(0xF2, 0xF3, 0xF8), Matt = Color.FromArgb(0xA9, 0xB1, 0xC2), Lila = Color.FromArgb(0x9C, 0x8E, 0xFF);
        const int Leuchten = 1400;               // ms

        readonly Screen monitor;
        readonly Bildleitung strom;
        readonly Func<Rectangle> bildplatz;      // wo im Vollbild das Bild des versteckten Bildschirms liegt
        readonly Action<IntPtr> holeVersteckt;   // Auftrag an den Arbeitsprozess
        readonly Action<string> melde;
        readonly bool bleibtOffen = Environment.GetEnvironmentVariable("GEISTERHAND_RANDLEISTE") == "offen";      // nur für Tests ohne echten Mauszeiger

        readonly System.Windows.Forms.Timer nachsehen = new System.Windows.Forms.Timer { Interval = 500 };
        readonly System.Windows.Forms.Timer bewegung = new System.Windows.Forms.Timer { Interval = 15 };

        List<Punkt> liste = new List<Punkt>();
        readonly Dictionary<IntPtr, Bitmap> symbole = new Dictionary<IntPtr, Bitmap>();      // nur im Suchfaden benutzt
        readonly Dictionary<IntPtr, Bitmap> bilder = new Dictionary<IntPtr, Bitmap>();       // gemerkte Bilder der versteckten Fenster; Zugriff nur mit lock
        Vorderstes vorderstes;                   // nur im Suchfaden benutzt
        volatile IntPtr griff;
        volatile bool gezeigt, zu;
        int sucht;
        long letztesBild, bildStand;
        volatile bool ungemerkt;                 // seit dem letzten gemerkten Bild hat sich etwas geändert
        float offen;                             // 0 = schmal, 1 = aufgeklappt
        bool will;                               // soll aufgeklappt sein
        long raus;                               // wann der Zeiger die Leiste verlassen hat, 0 = er ist drin
        int unter = -1;                          // Eintrag unter dem Zeiger
        int erster;                              // bei sehr vielen Fenstern: der oberste gezeigte Eintrag

        public Randleiste(Screen monitor, Bildleitung strom, Func<Rectangle> bildplatz, Action<IntPtr> holeVersteckt, Action<string> melde)
        {
            this.monitor = monitor; this.strom = strom; this.bildplatz = bildplatz; this.holeVersteckt = holeVersteckt; this.melde = melde;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
            SetStyle(ControlStyles.Selectable | ControlStyles.StandardDoubleClick, false);      // die Tasten gehören weiter dem Vollbild
            TabStop = false;
            Visible = false;
            Beschrifte();
            nachsehen.Tick += (o, a) => Suche();
            bewegung.Tick += (o, a) => Bewege();
        }

        public void Beschrifte() { AccessibleName = Sprache.T("Minimierte Fenster"); Invalidate(); }

        public void Starte() { nachsehen.Start(); Suche(); }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); griff = Handle; }
        protected override void OnHandleDestroyed(EventArgs e) { griff = IntPtr.Zero; base.OnHandleDestroyed(e); }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !zu)
            {
                zu = true;
                nachsehen.Dispose(); bewegung.Dispose();
                foreach (var p in liste) VorschauWeg(p);
                lock (bilder) { foreach (var b in bilder.Values) b.Dispose(); bilder.Clear(); }
            }
            base.Dispose(disposing);
        }

        int D(float n) { return (int)Math.Round(n * DeviceDpi / 96f); }

        // ------------------------------------------------------------ Welche Fenster sind minimiert?

        void Suche()
        {
            if (zu || Interlocked.CompareExchange(ref sucht, 1, 0) != 0) return;
            var form = Parent;                   // sie selbst hat noch kein Fenster, solange nichts minimiert ist
            if (form == null || !form.IsHandleCreated) { Interlocked.Exchange(ref sucht, 0); return; }
            IntPtr eltern = form.Handle;
            Task.Run(() =>
            {
                try
                {
                    if (!Bildtakt.Sichtbar(eltern)) return;
                    var neu = Minimierte();
                    if (!zu) form.BeginInvoke((Action)(() => Uebernimm(neu)));
                }
                catch (InvalidOperationException) { }      // das Vollbild ging gerade zu
                catch (Exception ex) { if (ex.Message != letzteStoerung) { letzteStoerung = ex.Message; Program.Log("Randleiste: " + ex.Message); } }
                finally { Interlocked.Exchange(ref sucht, 0); }
            });
        }

        string letzteStoerung;

        List<Punkt> Minimierte()
        {
            var l = new List<Punkt>();
            var da = new HashSet<IntPtr>();
            Vorderstes vorn = null;
            long stand = Interlocked.Read(ref bildStand);
            if (Schirm.Offen)
                foreach (var f in Schirm.Fenster())
                {
                    if (f.Prozess == "geisterhand" && f.Titel == SchirmVollbild.Titel) continue;      // liegt nur bei Tests dort
                    da.Add(f.H);
                    if (string.IsNullOrWhiteSpace(f.Titel)) continue;
                    if (f.Mini) l.Add(Aus(f, true));
                    else if (vorn == null) vorn = new Vorderstes { H = f.H, R = f.R };
                }
            var alt = vorderstes;
            if (vorn != null) vorn.Seit = alt != null && alt.H == vorn.H && Gleich(alt.R, vorn.R) ? alt.Seit : Environment.TickCount64;
            vorderstes = vorn;
            Merke(vorn, stand);
            lock (bilder)
                foreach (var h in bilder.Keys.Where(h => !da.Contains(h)).ToList()) { bilder[h].Dispose(); bilder.Remove(h); }

            Win.EnumWindows((h, p) =>
            {
                if (!Win.IsIconic(h) || da.Contains(h) || !InStartleiste(h)) return true;
                if (Screen.FromHandle(h).DeviceName != monitor.DeviceName) return true;      // bei minimierten Fenstern zählt der Platz, an dem sie vorher lagen
                var f = Win.Info(h);
                if (!string.IsNullOrWhiteSpace(f.Titel)) l.Add(Aus(f, false));
                return true;
            }, IntPtr.Zero);
            foreach (var h in symbole.Keys.Where(h => !Win.IsWindow(h)).ToList()) symbole.Remove(h);
            return l;
        }

        static bool Gleich(RECT a, RECT b) { return a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom; }

        /// <summary>Dieselbe Regel wie bei Windows: Hilfsfenster und Fenster, die zu einem anderen gehören, haben keinen Platz in der Startleiste.</summary>
        static bool InStartleiste(IntPtr h)
        {
            if (!Win.IsWindowVisible(h)) return false;
            int stil = Win.GetWindowLongW(h, -20), versteckt;
            if ((stil & 0x80) != 0) return false;                                                        // WS_EX_TOOLWINDOW
            if ((stil & 0x40000) == 0 && GetWindow(h, 4) != IntPtr.Zero) return false;                   // kein WS_EX_APPWINDOW und ein Besitzer
            return Win.DwmGetWindowAttribute(h, 14, out versteckt, 4) != 0 || versteckt == 0;            // auf einem anderen virtuellen Desktop
        }

        Punkt Aus(Fenster f, bool versteckt)
        {
            string n = Eintrag.SchoenerName(f.Prozess, f.Titel);
            Bitmap s;
            if (!symbole.TryGetValue(f.H, out s)) symbole[f.H] = s = (versteckt ? null : FensterSymbol(f.H)) ?? Schreibtisch.Symbol(f);
            return new Punkt { H = f.H, Titel = f.Titel, Name = string.IsNullOrEmpty(n) ? f.Titel : n, Versteckt = versteckt, Symbol = s };
        }

        static Bitmap FensterSymbol(IntPtr h)
        {
            try
            {
                IntPtr i;
                Win.SendeNachricht(h, 0x007F, (IntPtr)1, IntPtr.Zero, 2, 100, out i);                    // WM_GETICON, groß
                if (i == IntPtr.Zero) i = Klassenwert(h, -14);                                           // GCLP_HICON
                if (i == IntPtr.Zero) return null;
                using (var x = Icon.FromHandle(i)) return x.ToBitmap();                                  // das Symbol selbst gehört dem Programm
            }
            catch { return null; }
        }

        /// <summary>Übernimmt den neuen Stand. Bekannte Fenster behalten ihren Platz, neue kommen unten dazu.</summary>
        void Uebernimm(List<Punkt> neu)
        {
            if (zu || IsDisposed) return;
            var l = new List<Punkt>();
            bool anders = false;
            foreach (var p in liste)
            {
                var n = neu.FirstOrDefault(x => x.H == p.H && x.Versteckt == p.Versteckt);
                if (n == null) { VorschauWeg(p); anders = true; continue; }
                if (n.Titel != p.Titel || n.Name != p.Name) { p.Titel = n.Titel; p.Name = n.Name; anders = true; }
                l.Add(p);
            }
            foreach (var n in neu)
                if (!l.Any(x => x.H == n.H)) { n.Seit = Environment.TickCount64; l.Add(n); anders = true; }
            if (!anders) return;
            liste = l;
            unter = -1;
            erster = Math.Max(0, Math.Min(erster, liste.Count - Sichtbare()));
            if (liste.Count == 0) { offen = 0; will = false; }
            else if (bleibtOffen) will = true;
            Ordne();
            bewegung.Start();                    // Aufleuchten der neuen Einträge
        }

        // ------------------------------------------------------------ Platz

        int Kopf { get { return D(38); } }
        int Kachel { get { return D(44); } }
        int BildHoehe { get { return D(126); } }

        /// <summary>Passen alle Karten samt Vorschaubild auf den Monitor? Sonst zeigt die Leiste nur Namen.</summary>
        bool MitBild { get { return Kopf + liste.Count * (BildHoehe + D(60)) + D(8) <= Platz; } }
        int Platz { get { return Parent == null ? 0 : Parent.ClientSize.Height - 2 * D(64); } }
        int KartenHoehe { get { return MitBild ? BildHoehe + D(60) : D(54); } }
        int Sichtbare() { return Math.Max(1, Math.Min(liste.Count, (Platz - Kopf - D(8)) / Math.Max(1, KartenHoehe))); }

        void Ordne()
        {
            if (Parent == null) return;
            bool zeigen = liste.Count > 0;
            if (zeigen)
            {
                int n = Math.Min(liste.Count, Math.Max(1, (Platz - D(12)) / Kachel));
                float t = offen * offen * (3 - 2 * offen);                                             // weich an und aus
                int b = (int)(D(50) + (D(268) - D(50)) * t);
                int schmal = n * Kachel + D(12), weit = Kopf + Sichtbare() * KartenHoehe + D(8);
                int h = (int)(schmal + (weit - schmal) * t);
                Bounds = new Rectangle(Parent.ClientSize.Width - b, (Parent.ClientSize.Height - h) / 2, b, h);
            }
            if (Visible != zeigen) { Visible = zeigen; if (zeigen) BringToFront(); }
            gezeigt = zeigen;
            Vorschauen();
            Invalidate();
        }

        public void ElternGroesse() { Ordne(); }

        Rectangle Karte(int i) { return new Rectangle(D(8), Kopf + (i - erster) * KartenHoehe, D(268) - D(16), KartenHoehe - D(8)); }
        Rectangle Bildfeld(int i) { var k = Karte(i); return new Rectangle(k.X + D(8), k.Y + D(44), k.Width - D(16), BildHoehe); }

        int Treffer(Point p)
        {
            if (p.X < 0 || p.Y < 0 || p.X >= Width || p.Y >= Height) return -1;
            if (offen < 0.5f)
            {
                int i = (p.Y - D(6)) / Kachel;
                return p.Y < D(6) || i >= liste.Count ? -1 : i;
            }
            for (int i = erster; i < Math.Min(liste.Count, erster + Sichtbare()); i++) if (Karte(i).Contains(p)) return i;
            return -1;
        }

        // ------------------------------------------------------------ Bewegung

        void Bewege()
        {
            long jetzt = Environment.TickCount64;
            if (!bleibtOffen && will && raus != 0 && jetzt - raus > 280) will = false;
            float soll = will ? 1 : 0;
            bool ruhig = offen == soll;
            if (!ruhig)
            {
                offen = soll > offen ? Math.Min(1, offen + 0.11f) : Math.Max(0, offen - 0.11f);
                Ordne();
            }
            bool leuchtet = liste.Any(p => jetzt - p.Seit < Leuchten + 50);
            if (leuchtet && ruhig) Invalidate();
            if (ruhig && !leuchtet && (raus == 0 || !will)) bewegung.Stop();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            raus = 0;
            if (!will) { will = true; bewegung.Start(); }
            int i = Treffer(e.Location);
            Cursor = i >= 0 ? Cursors.Hand : Cursors.Default;
            if (i != unter) { unter = i; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            raus = Math.Max(1, Environment.TickCount64);
            unter = -1;
            bewegung.Start();
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            int neu = Math.Max(0, Math.Min(erster - Math.Sign(e.Delta), liste.Count - Sichtbare()));
            if (neu != erster) { erster = neu; Vorschauen(); Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            int i = Treffer(e.Location);
            if (i < 0) return;
            var p = liste[i];
            VorschauWeg(p);
            liste.RemoveAt(i);                   // gleich weg, nicht erst beim nächsten Nachsehen
            unter = -1;
            erster = Math.Max(0, Math.Min(erster, liste.Count - Sichtbare()));
            Ordne();
            if (p.Versteckt) { holeVersteckt(p.H); return; }
            Task.Run(() =>
            {
                try
                {
                    ShowWindowAsync(p.H, 9);     // SW_RESTORE, ohne auf ein hängendes Programm zu warten
                    for (int n = 0; n < 40 && Win.IsIconic(p.H); n++) Thread.Sleep(25);
                    if (!Win.IsIconic(p.H)) Win.NachVorn(p.H);
                    else if (Win.IsWindow(p.H)) melde(Sprache.T("Das Fenster lässt sich von hier aus nicht öffnen. Mit Alt+Tab kommst du heran."));
                }
                catch (Exception ex) { Program.Log("Randleiste: Fenster nicht geholt: " + ex.Message); }
            });
        }

        // ------------------------------------------------------------ Vorschaubilder

        /// <summary>Aus dem Bildfaden nach jedem Nachsehen. neu = das Bild hat sich geändert, stand = wann das Nachsehen begann.</summary>
        public void BildDa(bool neu, long stand)
        {
            Interlocked.Exchange(ref bildStand, stand);
            if (!neu) return;
            ungemerkt = true;
            var g = griff;
            if (gezeigt && g != IntPtr.Zero) Bildleitung.Auffrischen(g, new Rectangle(0, 0, 32767, 32767));
        }

        /// <summary>
        /// Merkt sich ab und zu ein kleines Bild des vordersten versteckten Fensters: Ist es erst minimiert, lässt es sich nicht mehr fotografieren.
        /// Aus dem Suchfaden, gleich nachdem es als vorderstes bestätigt ist. stand = von wann das vorhandene Bild ist.
        /// </summary>
        void Merke(Vorderstes v, long stand)
        {
            RECT r;
            if (zu || v == null || stand < v.Seit) return;                       // das Bild ist älter als das Fenster
            bool erstes;
            lock (bilder) erstes = !bilder.ContainsKey(v.H);
            if (!erstes && (!ungemerkt || Environment.TickCount64 - letztesBild < 3000)) return;
            if (Win.IsIconic(v.H) || !Win.GetWindowRect(v.H, out r) || !Gleich(r, v.R)) return;
            letztesBild = Environment.TickCount64;
            ungemerkt = false;
            var b = strom.Ausschnitt(Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom), Win.Bildschirm(), new Size(480, 270));
            if (b == null) return;
            lock (bilder)
            {
                if (zu) { b.Dispose(); return; }
                Bitmap alt;
                if (bilder.TryGetValue(v.H, out alt)) alt.Dispose();
                bilder[v.H] = b;
            }
        }

        static Rectangle Einpassen(Size s, Rectangle feld)
        {
            float f = Math.Min((float)feld.Width / s.Width, (float)feld.Height / s.Height);
            int b = Math.Max(1, (int)(s.Width * f)), h = Math.Max(1, (int)(s.Height * f));
            return new Rectangle(feld.X + (feld.Width - b) / 2, feld.Y + (feld.Height - h) / 2, b, h);
        }

        /// <summary>Gewöhnliche Fenster: Windows hält ihr letztes Bild bereit und malt es selbst über das Vollbild. Geisterhand bekommt es nicht zu sehen.</summary>
        void Vorschauen()
        {
            bool an = Visible && offen >= 1 && MitBild;
            for (int i = 0; i < liste.Count; i++)
            {
                var p = liste[i];
                if (!an || p.Versteckt || i < erster || i >= erster + Sichtbare()) { VorschauWeg(p); continue; }
                try
                {
                    if (p.Dwm == IntPtr.Zero)
                    {
                        if (Parent == null || DwmRegisterThumbnail(Parent.Handle, p.H, out p.Dwm) != 0) { p.Dwm = IntPtr.Zero; continue; }
                        // Hat Windows kein Bild, liefert es nur die verkleinerte Titelleiste oder einen grauen Platzhalter (200 breit): dann lieber das Symbol zeigen.
                        if (DwmQueryThumbnailSourceSize(p.Dwm, out p.DwmGroesse) != 0 || p.DwmGroesse.Width <= D(200) || p.DwmGroesse.Height < 100) { VorschauWeg(p); continue; }
                    }
                    var z = Einpassen(p.DwmGroesse, Bildfeld(i));
                    z.Offset(Location);
                    var v = new VORSCHAU { flags = 1 | 4 | 8, ziel = new RECT { Left = z.Left, Top = z.Top, Right = z.Right, Bottom = z.Bottom }, deckkraft = 255, sichtbar = true };
                    DwmUpdateThumbnailProperties(p.Dwm, ref v);
                }
                catch (Exception ex) { VorschauWeg(p); Program.Log("Randleiste: keine Vorschau: " + ex.Message); }
            }
        }

        static void VorschauWeg(Punkt p)
        {
            if (p.Dwm == IntPtr.Zero) return;
            DwmUnregisterThumbnail(p.Dwm);
            p.Dwm = IntPtr.Zero;
        }

        // ------------------------------------------------------------ Malen

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Color.Black);
            var z = bildplatz();
            z.Offset(-Left, -Top);
            strom.Male(g, z);                    // der versteckte Bildschirm scheint an den runden Ecken durch
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            using (var p = Zeichner.Rund(new RectangleF(0.5f, 0.5f, Width + D(30), Height - 1), D(14)))
            using (var b = new SolidBrush(Grund))
            using (var s = new Pen(Color.FromArgb(90, Lila))) { g.FillPath(b, p); g.DrawPath(s, p); }
            if (offen < 0.5f) MaleSchmal(g); else MaleKarten(g);
        }

        int Glanz(Punkt p)
        {
            long t = Environment.TickCount64 - p.Seit;
            return t >= Leuchten ? 0 : (int)(110 * (1 - t / (float)Leuchten));
        }

        void MaleSchmal(Graphics g)
        {
            int n = Math.Min(liste.Count, Math.Max(1, (Platz - D(12)) / Kachel));
            for (int i = 0; i < n; i++)
            {
                var p = liste[i];
                var k = new RectangleF(D(5), D(6) + i * Kachel + D(2), D(40), Kachel - D(4));
                int hell = Math.Max(Glanz(p), i == unter ? 40 : 0);
                if (hell > 0) using (var r = Zeichner.Rund(k, D(9))) using (var b = new SolidBrush(Color.FromArgb(hell, Lila))) g.FillPath(b, r);
                MaleSymbol(g, p, new Rectangle((int)k.X + (int)(k.Width - D(26)) / 2, (int)k.Y + (int)(k.Height - D(26)) / 2, D(26), D(26)));
            }
        }

        void MaleSymbol(Graphics g, Punkt p, Rectangle r)
        {
            if (p.Symbol != null) g.DrawImage(p.Symbol, r);
            else using (var s = new Pen(Matt, 1.6f)) using (var w = Zeichner.Rund(r, r.Width / 5f)) g.DrawPath(s, w);
            if (!p.Versteckt) return;            // der kleine Geist heißt: Dieses Fenster gehört zum versteckten Bildschirm
            float g2 = r.Width * 0.5f;
            Zeichner.Geist(g, r.Right - g2 * 0.62f, r.Bottom - g2 * 0.72f, g2, Color.FromArgb(0xD6, 0xCF, 0xFF), Color.FromArgb(0x17, 0x1A, 0x2B));
        }

        void MaleKarten(Graphics g)
        {
            bool bild = MitBild;
            using (var weiss = new SolidBrush(Weiss))
            using (var matt = new SolidBrush(Matt))
            using (var name = new Font("Segoe UI Semibold", D(14), GraphicsUnit.Pixel))
            using (var klein = new Font("Segoe UI", D(12), GraphicsUnit.Pixel))
            using (var mitte = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center })
            {
                g.DrawString(Sprache.T("Minimiert"), name, weiss, new RectangleF(D(14), D(4), D(150), Kopf - D(6)), mitte);
                int mehr = liste.Count - Sichtbare();
                if (mehr > 0)
                    using (var rechts = new StringFormat(mitte) { Alignment = StringAlignment.Far })
                        g.DrawString(string.Format(Sprache.T("{0} weitere: Mausrad"), mehr), klein, matt, new RectangleF(D(110), D(4), D(144), Kopf - D(6)), rechts);
                for (int i = erster; i < Math.Min(liste.Count, erster + Sichtbare()); i++)
                {
                    var p = liste[i];
                    var k = Karte(i);
                    using (var r = Zeichner.Rund(k, D(9)))
                    {
                        using (var b = new SolidBrush(i == unter ? Color.FromArgb(70, Lila) : Color.FromArgb(20, 255, 255, 255))) g.FillPath(b, r);
                        int glanz = Glanz(p);
                        if (glanz > 0) using (var b = new SolidBrush(Color.FromArgb(glanz / 2, Lila))) g.FillPath(b, r);
                        if (i == unter) using (var s = new Pen(Lila, 1.4f)) g.DrawPath(s, r);
                    }
                    MaleSymbol(g, p, new Rectangle(k.X + D(10), k.Y + D(11), D(22), D(22)));
                    int tx = k.X + D(42), tb = k.Width - D(50);
                    g.DrawString(p.Name + (p.Versteckt ? "" : "  ·  " + Sprache.T("dein Fenster")), name, weiss, new RectangleF(tx, k.Y + D(4), tb, D(19)), mitte);
                    g.DrawString(p.Titel, klein, matt, new RectangleF(tx, k.Y + D(22), tb, D(18)), mitte);
                    if (bild) MaleBild(g, p, Bildfeld(i));
                }
            }
        }

        void MaleBild(Graphics g, Punkt p, Rectangle feld)
        {
            using (var r = Zeichner.Rund(feld, D(6))) using (var b = new SolidBrush(Color.FromArgb(120, 0x0B, 0x0E, 0x14))) g.FillPath(b, r);
            if (p.Dwm != IntPtr.Zero) return;    // das malt Windows darüber
            if (p.Versteckt)
                lock (bilder)
                {
                    Bitmap b;
                    if (bilder.TryGetValue(p.H, out b)) { g.DrawImage(b, Einpassen(b.Size, feld)); return; }
                }
            if (p.Symbol != null) g.DrawImage(p.Symbol, new Rectangle(feld.X + (feld.Width - D(48)) / 2, feld.Y + (feld.Height - D(48)) / 2, D(48), D(48)));
        }
    }
}
