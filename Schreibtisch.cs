// Der gemalte Schreibtisch des versteckten Bildschirms: Hintergrund, Taskleiste mit den offenen Programmen, Uhr.
// Nur ein Bild – auf dem versteckten Desktop läuft kein Explorer. Alles liegt HINTER den Fenstern, damit nie etwas verdeckt wird.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Geisterhand
{
    static class Schreibtisch
    {
        public const int Leiste = 48;                    // Höhe der Taskleiste; Schirm.EdgeStart lässt unten 50 Punkte frei

        static readonly object sperre = new object();    // Bilder dürfen nicht von zwei Leitungen zugleich gezeichnet werden
        static Bitmap hintergrund, leiste;
        static string leisteStand;                       // wofür die gemerkte Leiste gilt
        static List<KeyValuePair<Rectangle, IntPtr>> felder = new List<KeyValuePair<Rectangle, IntPtr>>();
        static int leisteOben = int.MaxValue;
        static readonly Dictionary<string, Bitmap> symbole = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);

        public static void Male(Graphics g, Size gr, List<Fenster> fs)
        {
            lock (sperre)
            {
                if (hintergrund == null || hintergrund.Size != gr)
                {
                    if (hintergrund != null) hintergrund.Dispose();
                    hintergrund = null;
                    hintergrund = MaleHintergrund(gr);
                }
                // Die Leiste ändert sich selten: einmal malen und merken, statt für jedes Bild Schrift und Symbole neu zu zeichnen.
                string neu = LeistenStand(gr, fs);
                if (leiste == null || neu != leisteStand)
                {
                    leisteStand = null;
                    if (leiste == null || leiste.Width != gr.Width)
                    {
                        if (leiste != null) leiste.Dispose();
                        leiste = null;
                        leiste = new Bitmap(gr.Width, Leiste, PixelFormat.Format32bppRgb);
                    }
                    using (var l = Graphics.FromImage(leiste))
                    {
                        l.DrawImage(hintergrund, new Rectangle(0, 0, gr.Width, Leiste), 0, gr.Height - Leiste, gr.Width, Leiste, GraphicsUnit.Pixel);
                        l.TranslateTransform(0, Leiste - gr.Height);
                        MaleLeiste(l, gr, fs);
                    }
                    leisteStand = neu;
                }
                var stand = g.Save();
                try
                {
                    g.CompositingMode = CompositingMode.SourceCopy;
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    int oben = gr.Height - Leiste;
                    g.DrawImage(hintergrund, new Rectangle(0, 0, gr.Width, oben), 0, 0, gr.Width, oben, GraphicsUnit.Pixel);
                    g.DrawImage(leiste, new Rectangle(0, oben, gr.Width, Leiste), 0, 0, gr.Width, Leiste, GraphicsUnit.Pixel);
                }
                finally { g.Restore(stand); }
            }
        }

        /// <summary>Alles, wovon das Aussehen der Leiste abhängt.</summary>
        static string LeistenStand(Size gr, List<Fenster> fs)
        {
            var sb = new StringBuilder();
            sb.Append(gr.Width).Append('x').Append(gr.Height).Append(DateTime.Now.ToString(" yyyyMMddHHmm", CultureInfo.InvariantCulture));
            foreach (var f in fs)
                if (!string.IsNullOrWhiteSpace(f.Titel)) sb.Append('\n').Append(f.H.ToInt64()).Append(f.Mini ? '-' : '+').Append(f.Pid).Append(' ').Append(f.Prozess).Append(' ').Append(f.Titel);
            return sb.ToString();
        }

        /// <summary>Was liegt an dieser Stelle der Taskleiste? 0 nichts, 1 der Geist (Menü), 2 ein Programm.</summary>
        public static int Treffer(int x, int y, out IntPtr fenster)
        {
            fenster = IntPtr.Zero;
            lock (sperre)
            {
                if (y < leisteOben) return 0;
                if (x < 54) return 1;
                foreach (var f in felder) if (f.Key.Contains(x, y)) { fenster = f.Value; return 2; }
            }
            return 0;
        }

        static Bitmap MaleHintergrund(Size gr)
        {
            var b = new Bitmap(gr.Width, gr.Height, PixelFormat.Format32bppRgb);
            int w = gr.Width, h = gr.Height;
            using (var g = Graphics.FromImage(b))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var alles = new Rectangle(0, 0, w, h);
                using (var v = new LinearGradientBrush(alles, Color.FromArgb(0x16, 0x1B, 0x36), Color.FromArgb(0x4A, 0x3D, 0xB0), 50f)) g.FillRectangle(v, alles);
                Schein(g, w * 0.78f, h * 0.22f, h * 0.75f, Color.FromArgb(120, 0x8B, 0x7C, 0xF5));
                Schein(g, w * 0.18f, h * 0.95f, h * 0.70f, Color.FromArgb(90, 0x2F, 0xA8, 0xC8));
                // sanfte Wellen
                for (int i = 0; i < 3; i++)
                {
                    float y = h * (0.62f + i * 0.12f), a = h * (0.10f - i * 0.02f);
                    using (var p = new GraphicsPath())
                    using (var f = new SolidBrush(Color.FromArgb(38, 0x12, 0x15, 0x30)))
                    {
                        p.AddBezier(-10, y, w * 0.30f, y - a * 2, w * 0.62f, y + a * 2, w + 10, y - a);
                        p.AddLine(w + 10, h + 10, -10, h + 10);
                        p.CloseFigure();
                        g.FillPath(f, p);
                    }
                }
                float s = h * 0.17f;
                Zeichner.Geist(g, (w - s) / 2f, h * 0.36f, s, Color.FromArgb(0xE4, 0xE0, 0xFF), Color.FromArgb(0x35, 0x2D, 0x86));
            }
            return b;
        }

        static void Schein(Graphics g, float x, float y, float r, Color farbe)
        {
            using (var p = new GraphicsPath())
            {
                p.AddEllipse(x - r, y - r, 2 * r, 2 * r);
                using (var b = new PathGradientBrush(p) { CenterColor = farbe, SurroundColors = new[] { Color.FromArgb(0, farbe) } }) g.FillPath(b, p);
            }
        }

        static void MaleLeiste(Graphics g, Size gr, List<Fenster> fs)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            int oben = gr.Height - Leiste;
            leisteOben = oben;
            felder.Clear();
            using (var b = new SolidBrush(Color.FromArgb(225, 0x17, 0x1A, 0x2B))) g.FillRectangle(b, 0, oben, gr.Width, Leiste);
            using (var p = new Pen(Color.FromArgb(50, 255, 255, 255))) g.DrawLine(p, 0, oben, gr.Width, oben);
            Zeichner.Geist(g, 16, oben + 10, 25, Color.FromArgb(0xC9, 0xC1, 0xFF), Color.FromArgb(0x17, 0x1A, 0x2B));

            using (var schrift = new Font("Segoe UI", 15f, GraphicsUnit.Pixel))
            using (var klein = new Font("Segoe UI", 14f, GraphicsUnit.Pixel))
            using (var weiss = new SolidBrush(Color.FromArgb(0xF2, 0xF3, 0xF8)))
            using (var rechtsBuendig = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Far })
            using (var eineZeile = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center })
            {
                // Uhr
                var jetzt = DateTime.Now;
                g.DrawString(jetzt.ToString("HH:mm", CultureInfo.InvariantCulture), klein, weiss, new RectangleF(gr.Width - 136, oben + 5, 120, 20), rechtsBuendig);
                g.DrawString(jetzt.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture), klein, weiss, new RectangleF(gr.Width - 136, oben + 24, 120, 20), rechtsBuendig);

                // ein Feld je Fenster; feste Reihenfolge, damit die Felder nicht springen, wenn ein anderes Fenster nach vorn kommt
                var liste = fs.Where(f => !string.IsNullOrWhiteSpace(f.Titel)).OrderBy(f => f.Pid).ThenBy(f => f.H.ToInt64()).ToList();
                if (liste.Count == 0) return;
                var vorn = fs.FirstOrDefault(f => !f.Mini && !string.IsNullOrWhiteSpace(f.Titel));
                int x = 58, platz = gr.Width - 150 - x, breite = Math.Min(230, platz / liste.Count);
                if (breite < 44) breite = 44;
                foreach (var f in liste)
                {
                    if (x + breite > gr.Width - 150) break;
                    felder.Add(new KeyValuePair<Rectangle, IntPtr>(new Rectangle(x, oben, breite, Leiste), f.H));
                    bool aktiv = vorn != null && vorn.H == f.H;
                    var feld = new RectangleF(x + 2, oben + 5, breite - 4, Leiste - 10);
                    using (var p = Zeichner.Rund(feld, 6))
                    using (var b = new SolidBrush(Color.FromArgb(aktiv ? 48 : 18, 255, 255, 255))) g.FillPath(b, p);
                    using (var b = new SolidBrush(aktiv ? Color.FromArgb(0x9C, 0x8E, 0xFF) : Color.FromArgb(0x7A, 0x80, 0x96)))
                        g.FillRectangle(b, x + breite / 2f - (aktiv ? 10 : 4), oben + Leiste - 8, aktiv ? 20 : 8, 3);
                    var sym = Symbol(f);
                    if (sym != null) g.DrawImage(sym, new Rectangle(x + 11, oben + 12, 22, 22));
                    if (breite >= 90)
                        g.DrawString(Name(f), schrift, weiss, new RectangleF(x + 39, oben + 5, breite - 47, Leiste - 12), eineZeile);
                    x += breite;
                }
            }
        }

        static string Name(Fenster f)
        {
            string n = Eintrag.SchoenerName(f.Prozess, f.Titel);
            return string.IsNullOrEmpty(n) ? f.Titel : n;
        }

        /// <summary>Das Programmsymbol aus der exe, einmal geholt und gemerkt (auch, wenn es keines gibt).</summary>
        public static Bitmap Symbol(Fenster f)
        {
            string schluessel = f.Prozess ?? "";
            Bitmap b;
            if (symbole.TryGetValue(schluessel, out b)) return b;
            try
            {
                using (var p = System.Diagnostics.Process.GetProcessById((int)f.Pid))
                using (var i = Icon.ExtractAssociatedIcon(p.MainModule.FileName)) b = i.ToBitmap();
            }
            catch { b = null; }
            symbole[schluessel] = b;
            return b;
        }
    }
}
