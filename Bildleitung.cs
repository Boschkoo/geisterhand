// Die Gegenstelle zu Bildquelle.cs auf der Seite des Nutzers: holt das Bild des versteckten Bildschirms und malt es ins Fenster.
// Ein Faden ruft Hole auf, der Fensterfaden ruft Male auf. Beide benutzen dieselbe Fläche, es gibt also keine neuen Bitmaps je Bild.
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;

namespace Geisterhand
{
    sealed class Bildleitung : IDisposable
    {
        [DllImport("user32.dll")] static extern bool InvalidateRect(IntPtr h, ref RECT r, bool leeren);

        readonly object schloss = new object();
        Bildflaeche flaeche;
        Bitmap huelle;                       // dieselben Punkte als GDI+-Bild, nur zum Skalieren
        NamedPipeClientStream rohr;
        CancellationTokenSource uhr;
        readonly byte[] frage = new byte[4], kopf = new byte[20];
        byte[] punkte, letztesJpg;
        long naechsterVersuch;
        int fehlversuche;
        volatile bool zu;

        /// <summary>So lange hat das letzte Hole gedauert.</summary>
        public double KostenMs { get; private set; }

        /// <summary>
        /// Holt den neuen Stand. false = es gibt den versteckten Bildschirm gerade nicht. neu = der geänderte Teil in Bildpunkten, leer = nichts geändert.
        /// </summary>
        public bool Hole(int breite, bool nurWennDa, out Rectangle neu)
        {
            neu = Rectangle.Empty;
            long start = Stopwatch.GetTimestamp();      // TickCount64 geht nur in Schritten von 16 ms
            try
            {
                if (rohr != null || Verbinde())
                {
                    try { neu = UeberLeitung(breite); return true; }
                    catch (Exception) when (!zu) { Trenne(); naechsterVersuch = Environment.TickCount64 + 1000; }
                }
                // Keine Bildleitung (der Arbeitsprozess läuft noch nicht oder ist älter): der alte Weg, der ihn bei Bedarf auch startet.
                return UeberJpeg(breite, nurWennDa, out neu);
            }
            finally { KostenMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds; }
        }

        bool Verbinde()
        {
            if (zu || Environment.TickCount64 < naechsterVersuch) return false;
            var c = new NamedPipeClientStream(".", Bildquelle.Rohr(Program.Version), PipeDirection.InOut, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
            try
            {
                c.Connect(0);                // genau ein Versuch: Warten würde hier in einer Schleife Rechenzeit verbrauchen
                uhr = new CancellationTokenSource();
                rohr = c;
                fehlversuche = 0;
                return true;
            }
            catch
            {
                c.Dispose();
                naechsterVersuch = Environment.TickCount64 + Math.Min(30000, 1000 << Math.Min(5, fehlversuche++));
                return false;
            }
        }

        void Lies(byte[] wohin, int n)
        {
            rohr.ReadExactlyAsync(new Memory<byte>(wohin, 0, n), uhr.Token).AsTask().GetAwaiter().GetResult();
        }

        Rectangle UeberLeitung(int breite)
        {
            uhr.CancelAfter(10000);          // hängt der Arbeitsprozess, geben wir die Leitung auf
            if (zu) throw new OperationCanceledException();
            BitConverter.TryWriteBytes(new Span<byte>(frage), breite);
            rohr.Write(frage, 0, 4);
            Lies(kopf, kopf.Length);
            int art = BitConverter.ToInt32(kopf, 0), w = BitConverter.ToInt32(kopf, 4), h = BitConverter.ToInt32(kopf, 8), ab = BitConverter.ToInt32(kopf, 12), zeilen = BitConverter.ToInt32(kopf, 16);
            if (art == 0) { uhr.CancelAfter(Timeout.Infinite); return Rectangle.Empty; }
            if (w < 1 || h < 1 || w > 16384 || h > 16384 || ab < 0 || zeilen < 1 || zeilen > h - ab) throw new IOException("Unpassendes Bild.");
            int laenge = checked(zeilen * w * 4);
            if (punkte == null || punkte.Length < laenge) punkte = new byte[laenge];
            Lies(punkte, laenge);
            uhr.CancelAfter(Timeout.Infinite);
            lock (schloss)
            {
                if ((flaeche == null || flaeche.Breite != w || flaeche.Hoehe != h) && zeilen != h) throw new IOException("Der Anfang des Bildes fehlt.");
                Stelle(w, h);
                Marshal.Copy(punkte, 0, flaeche.Punkte + ab * flaeche.Zeile, laenge);
            }
            letztesJpg = null;
            return new Rectangle(0, ab, w, zeilen);
        }

        bool UeberJpeg(int breite, bool nurWennDa, out Rectangle neu)
        {
            neu = Rectangle.Empty;
            int n;
            var jpg = Schirm.BildHolen(breite, out n, nurWennDa);
            if (jpg == null) { fehlversuche = 0; naechsterVersuch = 0; return false; }      // geht er wieder an, gleich die Bildleitung versuchen
            if (letztesJpg != null && jpg.AsSpan().SequenceEqual(letztesJpg)) return true;
            using (var ms = new MemoryStream(jpg))
            using (var tmp = Image.FromStream(ms))
                lock (schloss)
                {
                    Stelle(tmp.Width, tmp.Height);
                    neu = new Rectangle(0, 0, tmp.Width, tmp.Height);
                    using (var g = Graphics.FromHdc(flaeche.Dc))
                    {
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.InterpolationMode = InterpolationMode.NearestNeighbor;
                        g.PixelOffsetMode = PixelOffsetMode.Half;
                        g.DrawImage(tmp, neu, 0, 0, tmp.Width, tmp.Height, GraphicsUnit.Pixel);
                    }
                    Bildflaeche.GdiFlush();
                }
            letztesJpg = jpg;
            return true;
        }

        void Stelle(int w, int h)
        {
            if (flaeche != null && flaeche.Breite == w && flaeche.Hoehe == h) return;
            Leere();
            flaeche = new Bildflaeche(w, h);
        }

        /// <summary>Malt das Bild in diese Fläche. false = es gibt noch keins.</summary>
        public bool Male(Graphics g, Rectangle ziel)
        {
            lock (schloss)
            {
                if (flaeche == null) return false;
                if (flaeche.Breite == ziel.Width && Math.Abs(flaeche.Hoehe - ziel.Height) <= 3)
                {
                    int h = Math.Min(flaeche.Hoehe, ziel.Height);
                    IntPtr dc = g.GetHdc();
                    try { Bildflaeche.BitBlt(dc, ziel.X, ziel.Y, ziel.Width, h, flaeche.Dc, 0, 0, Bildflaeche.SRCCOPY); Bildflaeche.GdiFlush(); }
                    finally { g.ReleaseHdc(dc); }
                    if (h < ziel.Height) g.FillRectangle(Brushes.Black, ziel.X, ziel.Y + h, ziel.Width, ziel.Height - h);
                    return true;
                }
                if (huelle == null) huelle = new Bitmap(flaeche.Breite, flaeche.Hoehe, flaeche.Zeile, PixelFormat.Format32bppRgb, flaeche.Punkte);
                var stand = g.Save();
                g.CompositingMode = CompositingMode.SourceCopy;
                g.InterpolationMode = InterpolationMode.Bilinear;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(huelle, ziel, 0, 0, huelle.Width, huelle.Height, GraphicsUnit.Pixel);
                g.Restore(stand);
                return true;
            }
        }

        /// <summary>Ein verkleinertes Bild von einem Teil des versteckten Bildschirms. wo zählt in dessen Bildpunkten, ganz ist seine Größe. null = es gibt keins.</summary>
        public Bitmap Ausschnitt(Rectangle wo, Size ganz, Size hoechstens)
        {
            wo.Intersect(new Rectangle(Point.Empty, ganz));
            if (wo.Width < 40 || wo.Height < 30) return null;
            float klein = Math.Min(1f, Math.Min((float)hoechstens.Width / wo.Width, (float)hoechstens.Height / wo.Height));
            var b = new Bitmap(Math.Max(1, (int)(wo.Width * klein)), Math.Max(1, (int)(wo.Height * klein)), PixelFormat.Format32bppRgb);
            lock (schloss)
            {
                if (flaeche == null) { b.Dispose(); return null; }
                if (huelle == null) huelle = new Bitmap(flaeche.Breite, flaeche.Hoehe, flaeche.Zeile, PixelFormat.Format32bppRgb, flaeche.Punkte);
                float fx = (float)flaeche.Breite / ganz.Width, fy = (float)flaeche.Hoehe / ganz.Height;
                using (var g = Graphics.FromImage(b))
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(huelle, new Rectangle(Point.Empty, b.Size), wo.X * fx, wo.Y * fy, wo.Width * fx, wo.Height * fy, GraphicsUnit.Pixel);
                }
            }
            return b;
        }

        /// <summary>Höhe des Bildes in Punkten, 0 = es gibt keins.</summary>
        public int Hoehe { get { lock (schloss) return flaeche == null ? 0 : flaeche.Hoehe; } }

        /// <summary>Meldet Windows einen Teil des Fensters zum Neuzeichnen. Geht aus jedem Faden, ohne dass sich im Fenster Aufträge stauen.</summary>
        public static void Auffrischen(IntPtr fenster, Rectangle r)
        {
            if (fenster == IntPtr.Zero) return;
            var x = new RECT { Left = r.Left, Top = r.Top, Right = r.Right, Bottom = r.Bottom };
            InvalidateRect(fenster, ref x, false);
        }

        /// <summary>Legt das Bild weg (der versteckte Bildschirm ist aus).</summary>
        public void Leere()
        {
            lock (schloss)
            {
                if (huelle != null) huelle.Dispose();
                if (flaeche != null) flaeche.Dispose();
                huelle = null; flaeche = null; letztesJpg = null;
            }
        }

        /// <summary>Schließt die Leitung; das letzte Bild bleibt stehen. Das nächste Hole verbindet neu. Nur aus dem Faden, der auch Hole aufruft.</summary>
        public void Trenne()
        {
            if (rohr != null) rohr.Dispose();
            if (uhr != null) uhr.Dispose();
            rohr = null; uhr = null; punkte = null;
        }

        /// <summary>Bricht ein laufendes Hole ab. Aus jedem Faden.</summary>
        public void Beende()
        {
            zu = true;
            var u = uhr;
            try { if (u != null) u.Cancel(); } catch (ObjectDisposedException) { }
        }

        public void Dispose() { zu = true; Trenne(); Leere(); }
    }
}
