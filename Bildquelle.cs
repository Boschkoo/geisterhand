// Bilder des versteckten Bildschirms für die Anzeige beim Nutzer. Läuft im Arbeitsprozess und hat eine eigene, bleibende Leitung je Zuschauer.
// Der alte Weg (Auftrag "schirmbild") baut je Bild zwei bis drei Verbindungen auf und packt es als JPEG, Base64 und JSON ein.
// Hier gehen nur die Zeilen über die Leitung, die sich geändert haben, unverpackt. Wie oft gefragt wird, bestimmt die Anzeige (Bildtakt.cs).
//
// Anfrage: 4 Byte gewünschte Breite. Antwort: fünf Zahlen zu 4 Byte (1 = neu oder 0 = unverändert, Breite, Höhe, erste Zeile, Zahl der Zeilen), dann die Zeilen.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;

namespace Geisterhand
{
    static class Bildquelle
    {
        [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr FensterStil(IntPtr h, int index);
        [DllImport("user32.dll", EntryPoint = "GetSystemMetrics")] static extern int Metrik(int n);
        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] static extern int DwmRahmen(IntPtr h, int attr, out RECT r, int size);
        [DllImport("gdi32.dll")] static extern bool PatBlt(IntPtr dc, int x, int y, int b, int h, uint art);
        [DllImport("gdi32.dll")] static extern int SaveDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool RestoreDC(IntPtr dc, int stand);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int art);
        [DllImport("gdi32.dll")] static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr alt);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr ziel, int x, int y, int b, int h, IntPtr von, int vx, int vy, int vb, int vh, uint art);
        [DllImport("gdi32.dll")] static extern IntPtr GetStockObject(int n);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);

        const int Zuschauer = 3;                                   // kleine Ansicht, Vollbild und eins in Reserve
        static readonly object sperre = new object();              // schützt die gemeinsamen Flächen; über die Leitung wird erst danach geschickt
        static readonly SemaphoreSlim frei = new SemaphoreSlim(Zuschauer);
        static Bildflaeche leinwand, fensterbild;
        static int offen;

        public static string Rohr(string version) { return "geisterhand-bild-" + version; }

        /// <summary>Einmal beim Start des Arbeitsprozesses aufrufen.</summary>
        public static void Starte(string version)
        {
            new Thread(() => Annahme(Rohr(version))) { IsBackground = true }.Start();
        }

        static void Annahme(string rohr)
        {
            string letzte = null;
            while (true)
            {
                frei.Wait();
                NamedPipeServerStream s = null;
                try
                {
                    s = new NamedPipeServerStream(rohr, PipeDirection.InOut, Zuschauer, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly, 64, 256 * 1024);
                    s.WaitForConnection();
                    var leitung = s;
                    new Thread(() => Bediene(leitung)) { IsBackground = true, Priority = ThreadPriority.BelowNormal }.Start();
                }
                catch (Exception ex)
                {
                    if (s != null) s.Dispose();
                    frei.Release();
                    if (ex.Message != letzte) { letzte = ex.Message; Program.Log("Bildleitung gestört: " + ex.Message); }
                    Thread.Sleep(1000);
                }
            }
        }

        static void Bediene(NamedPipeServerStream s)
        {
            Bildflaeche klein = null, gezeigt = null;              // gezeigt = was dieser Zuschauer schon hat
            byte[] frage = new byte[4], kopf = new byte[20], punkte = null;
            lock (sperre) offen++;
            try
            {
                while (true)
                {
                    s.ReadExactly(frage, 0, 4);
                    int breite = Math.Max(320, Math.Min(16384, BitConverter.ToInt32(frage, 0)));
                    int ab, zeilen, laenge = 0;
                    lock (sperre)
                    {
                        Zusammensetzen();
                        var q = leinwand;
                        if (breite < leinwand.Breite)
                        {
                            int h = Math.Max(1, (int)((long)leinwand.Hoehe * breite / leinwand.Breite));
                            Passend(ref klein, breite, h);
                            SetStretchBltMode(klein.Dc, 4);        // HALFTONE: mittelt die Punkte, Schrift bleibt lesbar
                            SetBrushOrgEx(klein.Dc, 0, 0, IntPtr.Zero);
                            StretchBlt(klein.Dc, 0, 0, breite, h, leinwand.Dc, 0, 0, leinwand.Breite, leinwand.Hoehe, Bildflaeche.SRCCOPY);
                            q = klein;
                        }
                        Bildflaeche.GdiFlush();                    // GDI sammelt Aufträge; erst danach stimmen die Punkte im Speicher
                        if (Passend(ref gezeigt, q.Breite, q.Hoehe)) { ab = 0; zeilen = q.Hoehe; }
                        else Bildflaeche.Unterschied(q, gezeigt, out ab, out zeilen);
                        if (zeilen > 0)
                        {
                            laenge = zeilen * q.Zeile;
                            if (punkte == null || punkte.Length < laenge) punkte = new byte[q.Hoehe * q.Zeile];
                            Marshal.Copy(q.Punkte + ab * q.Zeile, punkte, 0, laenge);
                            Marshal.Copy(punkte, 0, gezeigt.Punkte + ab * q.Zeile, laenge);
                        }
                    }
                    int i = 0;
                    foreach (int zahl in new[] { zeilen > 0 ? 1 : 0, gezeigt.Breite, gezeigt.Hoehe, ab, zeilen }) { BitConverter.TryWriteBytes(new Span<byte>(kopf, i, 4), zahl); i += 4; }
                    s.Write(kopf, 0, kopf.Length);
                    if (laenge > 0) s.Write(punkte, 0, laenge);
                }
            }
            catch (IOException) { }                                // der Zuschauer ist weg (auch EndOfStreamException)
            catch (Exception ex) { Program.Log("Bildleitung beendet: " + ex.Message); }
            finally
            {
                s.Dispose();
                if (klein != null) klein.Dispose();
                if (gezeigt != null) gezeigt.Dispose();
                lock (sperre)
                {
                    if (--offen == 0)                              // niemand sieht zu: die großen Flächen wieder hergeben
                    {
                        if (leinwand != null) leinwand.Dispose();
                        if (fensterbild != null) fensterbild.Dispose();
                        leinwand = fensterbild = null;
                    }
                }
                frei.Release();
            }
        }

        /// <summary>true, wenn die Fläche neu angelegt wurde.</summary>
        static bool Passend(ref Bildflaeche f, int b, int h)
        {
            if (f != null && f.Breite == b && f.Hoehe == h) return false;
            if (f != null) f.Dispose();
            f = null;
            f = new Bildflaeche(b, h);
            return true;
        }

        /// <summary>Malt den ganzen versteckten Bildschirm auf die Leinwand: dasselbe Bild wie Schirm.DesktopBild, ohne Verpackung.</summary>
        static void Zusammensetzen()
        {
            var gr = Win.Bildschirm();
            var fs = Schirm.Gemalte();
            if (HoleInsBild(fs, gr)) { Thread.Sleep(150); fs = Schirm.Gemalte(); }
            Passend(ref leinwand, gr.Width, gr.Height);
            using (var g = Graphics.FromHdc(leinwand.Dc))
            {
                try { Schreibtisch.Male(g, gr, fs); }
                catch (Exception ex) { g.Clear(Color.FromArgb(0x12, 0x15, 0x1C)); Program.Log("Schreibtisch nicht gemalt: " + ex.Message); }
            }

            var schirm = new Rectangle(Point.Empty, gr);
            var teil = new Rectangle[fs.Count];                    // der sichtbare Teil jedes Fensters; leer = nichts zu malen
            for (int i = 0; i < fs.Count; i++)
            {
                if (fs[i].Mini) continue;
                teil[i] = Rectangle.Intersect(Sichtbar(fs[i]), schirm);
                // Ganz von einem Fenster davor bedeckt: gar nicht erst fotografieren. Das Fotografieren (PrintWindow) kostet am meisten,
                // denn dafür zeichnet das fremde Programm sein ganzes Fenster neu.
                for (int j = 0; j < i; j++)
                    if (!teil[j].IsEmpty && teil[j].Contains(teil[i])) { teil[i] = Rectangle.Empty; break; }
            }
            for (int i = fs.Count - 1; i >= 0; i--)                // von hinten nach vorn
            {
                var t = teil[i];
                if (t.Width <= 0 || t.Height <= 0) continue;
                var f = fs[i];
                int b = f.R.Right - f.R.Left, h = f.R.Bottom - f.R.Top;
                if (b > 16384 || h > 16384) continue;
                if (IsHungAppWindow(f.H))                          // antwortet nicht: PrintWindow bliebe hier hängen und mit ihm die ganze Anzeige
                {
                    IntPtr alt = SelectObject(leinwand.Dc, GetStockObject(3));      // DKGRAY_BRUSH
                    PatBlt(leinwand.Dc, t.X, t.Y, t.Width, t.Height, 0x00F00021);   // PATCOPY
                    SelectObject(leinwand.Dc, alt);
                    continue;
                }
                if (fensterbild == null || fensterbild.Breite < b || fensterbild.Hoehe < h)
                    Passend(ref fensterbild, Math.Max(b, fensterbild == null ? 0 : fensterbild.Breite), Math.Max(h, fensterbild == null ? 0 : fensterbild.Hoehe));
                PatBlt(fensterbild.Dc, 0, 0, b, h, 0x00000042);    // BLACKNESS: Reste des vorigen Fensters weg
                int stand = SaveDC(fensterbild.Dc);
                try { Win.PrintWindow(f.H, fensterbild.Dc, 2); } finally { RestoreDC(fensterbild.Dc, stand); }
                Bildflaeche.BitBlt(leinwand.Dc, t.X, t.Y, t.Width, t.Height, fensterbild.Dc, t.X - f.R.Left, t.Y - f.R.Top, Bildflaeche.SRCCOPY);
            }
        }

        // Die beiden folgenden entsprechen Schirm.Sichtbar und Schirm.HoleInsBild, die dort privat sind.

        static Rectangle Sichtbar(Fenster f)
        {
            RECT s;
            bool ok = DwmRahmen(f.H, 9, out s, 16) == 0 && s.Right > s.Left && s.Bottom > s.Top &&
                s.Left >= f.R.Left && s.Top >= f.R.Top && s.Right <= f.R.Right && s.Bottom <= f.R.Bottom;
            if (!ok || (s.Left == f.R.Left && s.Right == f.R.Right && s.Bottom == f.R.Bottom))
            {
                s = f.R;
                if ((FensterStil(f.H, -16).ToInt64() & 0x00040000) != 0 && !IsZoomed(f.H))
                {
                    int rand = Math.Max(0, Metrik(32) + Metrik(92) - 1);
                    if (f.R.Right - f.R.Left > 2 * rand && f.R.Bottom - f.R.Top > rand)
                        s = new RECT { Left = f.R.Left + rand, Top = f.R.Top, Right = f.R.Right - rand, Bottom = f.R.Bottom - rand };
                }
            }
            return Rectangle.FromLTRB(s.Left, s.Top, s.Right, s.Bottom);
        }

        static bool HoleInsBild(List<Fenster> fs, Size gr)
        {
            bool bewegt = false;
            foreach (var f in fs)
            {
                if (f.Mini || f.R.Right - f.R.Left < 200 || f.R.Bottom - f.R.Top < 100) continue;
                if (f.R.Right > 0 && f.R.Bottom > 0 && f.R.Left < gr.Width && f.R.Top < gr.Height) continue;
                if (Win.SetWindowPos(f.H, IntPtr.Zero, 20, 10, 0, 0, 0x0001 | 0x0004 | 0x0010)) bewegt = true;
            }
            return bewegt;
        }
    }
}
