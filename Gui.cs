// Das Fenster, das der Nutzer sieht: Zustand mit Stopp-Schalter, verständlicher Verlauf, Anleitung, Hilfe, Fehlerbericht.
// Alles selbst gezeichnet (keine Bilddateien), damit das Programm eine einzige Datei bleibt.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace Geisterhand
{
    /// <summary>Farben und Schriften an einer Stelle.</summary>
    static class Stil
    {
        public static readonly Color Nebel = Color.FromArgb(0xEE, 0xF1, 0xF6);       // Flächen im Hintergrund
        public static readonly Color Papier = Color.White;
        public static readonly Color Tinte = Color.FromArgb(0x1D, 0x24, 0x33);       // Text
        public static readonly Color Blass = Color.FromArgb(0x5F, 0x68, 0x7A);       // Nebentext
        public static readonly Color Linie = Color.FromArgb(0xD7, 0xDC, 0xE6);
        public static readonly Color Geist = Color.FromArgb(0x5B, 0x4B, 0xDB);       // die KI hat etwas bedient
        public static readonly Color GeistHell = Color.FromArgb(0xEC, 0xE9, 0xFC);
        public static readonly Color Bereit = Color.FromArgb(0x1F, 0x8A, 0x5B);
        public static readonly Color Halt = Color.FromArgb(0xC8, 0x32, 0x3C);        // angehalten / nicht geklappt
        public static readonly Color Schau = Color.FromArgb(0x8A, 0x94, 0xA6);       // die KI hat nur etwas angesehen
        public static readonly Color Offen = Color.FromArgb(0xB8, 0x6E, 0x0A);       // ungewiss: der Schritt kann angekommen sein
        public static readonly Color Nacht = Color.FromArgb(0x16, 0x1B, 0x27);       // Seitenleiste
        public static readonly Color NachtHell = Color.FromArgb(0x26, 0x2D, 0x40);   // gewählter Eintrag der Seitenleiste
        public static readonly Color NachtText = Color.FromArgb(0xA9, 0xB1, 0xC2);
        public static readonly Color Gehaeuse = Color.FromArgb(0x0B, 0x0E, 0x14);    // Rahmen des Bildschirms
        public static readonly Color Glas = Color.FromArgb(0x12, 0x15, 0x1C);        // ausgeschalteter Bildschirm

        static readonly Dictionary<string, Font> schriften = new Dictionary<string, Font>();
        static readonly string titelFamilie = Gibt("Bahnschrift") ? "Bahnschrift" : "Segoe UI";

        static bool Gibt(string familie)
        {
            try { using (var f = new FontFamily(familie)) return true; } catch { return false; }
        }

        static Font Hole(string familie, float pt, FontStyle stil)
        {
            string k = familie + "|" + pt.ToString(CultureInfo.InvariantCulture) + "|" + (int)stil;
            Font f;
            if (!schriften.TryGetValue(k, out f)) { f = new Font(familie, pt, stil, GraphicsUnit.Point); schriften[k] = f; }
            return f;
        }

        /// <summary>Lesetext.</summary>
        public static Font Schrift(float pt = 10f, bool fett = false) { return Hole("Segoe UI", pt, fett ? FontStyle.Bold : FontStyle.Regular); }
        /// <summary>Überschriften, Zustand und Zahlen: Bahnschrift, die Schrift der Schilder und Leitstände.</summary>
        public static Font Titel(float pt) { return Hole(titelFamilie, pt, FontStyle.Regular); }
        public static Font Fest(float pt = 9.5f) { return Hole("Consolas", pt, FontStyle.Regular); }
    }

    static class Zeichner
    {
        public static readonly StringFormat EineZeile = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter };
        public static readonly StringFormat Rechts = new StringFormat(StringFormatFlags.NoWrap) { Alignment = StringAlignment.Far };

        public static void Fein(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        }

        /// <summary>Das Zeichen von Geisterhand: ein kleiner Geist.</summary>
        public static void Geist(Graphics g, float x, float y, float w, Color koerper, Color augen)
        {
            float h = w * 1.12f, saum = y + h - w / 6f;
            using (var p = new GraphicsPath())
            {
                p.AddArc(x, y, w, w, 180, 180);
                for (int i = 0; i < 3; i++) p.AddArc(x + w - (i + 1) * w / 3f, saum - w / 6f, w / 3f, w / 3f, 0, 180);
                p.CloseFigure();
                using (var b = new SolidBrush(koerper)) g.FillPath(b, p);
            }
            using (var b = new SolidBrush(augen))
            {
                g.FillEllipse(b, x + w * 0.27f, y + w * 0.36f, w * 0.15f, w * 0.21f);
                g.FillEllipse(b, x + w * 0.58f, y + w * 0.36f, w * 0.15f, w * 0.21f);
            }
        }

        /// <summary>Marke eines Schritts: Ring = nur angesehen, Punkt = bedient, rotes Kreuz = nicht geklappt, zwei Balken = aufgeschoben, Fragezeichen = ungewiss.</summary>
        public static void Marke(Graphics g, int art, float cx, float cy, float r)
        {
            if (art == 0)
            {
                using (var p = new Pen(Stil.Schau, Math.Max(1.5f, r / 3.2f))) g.DrawEllipse(p, cx - r + 0.75f, cy - r + 0.75f, 2 * r - 1.5f, 2 * r - 1.5f);
            }
            else if (art == 1)
            {
                using (var b = new SolidBrush(Stil.Geist)) g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);
            }
            else if (art == 3)
            {
                // zwei Balken wie das Pause-Zeichen: aufgeschoben, nicht gescheitert
                float bw = Math.Max(1.8f, r / 2.4f), bh = r * 1.6f, ab = r * 0.48f;
                using (var b = new SolidBrush(Stil.Schau))
                {
                    g.FillRectangle(b, cx - ab - bw / 2, cy - bh / 2, bw, bh);
                    g.FillRectangle(b, cx + ab - bw / 2, cy - bh / 2, bw, bh);
                }
            }
            else if (art == 4)
            {
                // Fragezeichen: offen, ob der Schritt angekommen ist
                using (var b = new SolidBrush(Stil.Offen)) g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);
                using (var f = new Font("Segoe UI", r * 1.55f, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var w = new SolidBrush(Color.White))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString("?", f, w, new RectangleF(cx - r * 2, cy - r * 2 + r * 0.06f, 4 * r, 4 * r), sf);
            }
            else
            {
                using (var b = new SolidBrush(Stil.Halt)) g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);
                float k = r * 0.42f;
                using (var p = new Pen(Color.White, Math.Max(1.4f, r / 3.4f)))
                {
                    g.DrawLine(p, cx - k, cy - k, cx + k, cy + k);
                    g.DrawLine(p, cx - k, cy + k, cx + k, cy - k);
                }
            }
        }

        /// <summary>Die Zeichen der Seitenleiste, aus Linien gezeichnet. 0 Bildschirm, 1 Verlauf, 2 Verbinden, 3 Hilfe, 4 Fehler melden, 5 Sperrliste, 6 Rechte, 7 Einstellungen.</summary>
        public static void Zeichen(Graphics g, int art, float x, float y, float s, Color farbe)
        {
            using (var p = new Pen(farbe, Math.Max(1.4f, s / 11f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var b = new SolidBrush(farbe))
            {
                switch (art)
                {
                    case 0:
                        using (var r = Rund(new RectangleF(x, y + s * 0.08f, s, s * 0.64f), s * 0.11f)) g.DrawPath(p, r);
                        g.DrawLine(p, x + s * 0.5f, y + s * 0.72f, x + s * 0.5f, y + s * 0.9f);
                        g.DrawLine(p, x + s * 0.27f, y + s * 0.92f, x + s * 0.73f, y + s * 0.92f);
                        break;
                    case 1:
                        for (int i = 0; i < 3; i++)
                        {
                            float zy = y + s * (0.22f + i * 0.28f);
                            g.FillEllipse(b, x + s * 0.02f, zy - s * 0.07f, s * 0.14f, s * 0.14f);
                            g.DrawLine(p, x + s * 0.32f, zy, x + s * 0.98f, zy);
                        }
                        break;
                    case 2:
                        g.DrawEllipse(p, x + s * 0.03f, y + s * 0.3f, s * 0.38f, s * 0.38f);
                        g.DrawEllipse(p, x + s * 0.59f, y + s * 0.3f, s * 0.38f, s * 0.38f);
                        g.DrawLine(p, x + s * 0.41f, y + s * 0.49f, x + s * 0.59f, y + s * 0.49f);
                        break;
                    case 3:
                        g.DrawEllipse(p, x + s * 0.04f, y + s * 0.04f, s * 0.92f, s * 0.92f);
                        using (var f = new Font("Segoe UI", s * 0.56f, FontStyle.Bold, GraphicsUnit.Pixel))
                        using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                            g.DrawString("?", f, b, new RectangleF(x, y + s * 0.02f, s, s), sf);
                        break;
                    case 6:      // Schild
                        using (var r = new GraphicsPath())
                        {
                            r.AddLines(new[] { new PointF(x + s * 0.5f, y + s * 0.04f), new PointF(x + s * 0.88f, y + s * 0.18f), new PointF(x + s * 0.88f, y + s * 0.5f) });
                            r.AddBezier(x + s * 0.88f, y + s * 0.5f, x + s * 0.86f, y + s * 0.74f, x + s * 0.7f, y + s * 0.88f, x + s * 0.5f, y + s * 0.97f);
                            r.AddBezier(x + s * 0.5f, y + s * 0.97f, x + s * 0.3f, y + s * 0.88f, x + s * 0.14f, y + s * 0.74f, x + s * 0.12f, y + s * 0.5f);
                            r.AddLine(x + s * 0.12f, y + s * 0.5f, x + s * 0.12f, y + s * 0.18f);
                            r.CloseFigure();
                            g.DrawPath(p, r);
                        }
                        break;
                    case 7:      // Schieberegler
                        for (int i = 0; i < 3; i++)
                        {
                            float zy = y + s * (0.2f + i * 0.3f), kx = x + s * (i == 1 ? 0.32f : 0.68f), kr = s * 0.1f;
                            g.DrawLine(p, x + s * 0.04f, zy, kx - kr, zy);
                            g.DrawLine(p, kx + kr, zy, x + s * 0.96f, zy);
                            g.DrawEllipse(p, kx - kr, zy - kr, kr * 2, kr * 2);
                        }
                        break;
                    case 5:      // Schloss
                        using (var r = Rund(new RectangleF(x + s * 0.12f, y + s * 0.44f, s * 0.76f, s * 0.5f), s * 0.11f)) g.DrawPath(p, r);
                        g.DrawArc(p, x + s * 0.28f, y + s * 0.06f, s * 0.44f, s * 0.5f, 180, 180);
                        g.DrawLine(p, x + s * 0.28f, y + s * 0.31f, x + s * 0.28f, y + s * 0.44f);
                        g.DrawLine(p, x + s * 0.72f, y + s * 0.31f, x + s * 0.72f, y + s * 0.44f);
                        break;
                    default:
                        using (var r = Rund(new RectangleF(x + s * 0.02f, y + s * 0.08f, s * 0.96f, s * 0.64f), s * 0.13f)) g.DrawPath(p, r);
                        g.DrawLines(p, new[] { new PointF(x + s * 0.26f, y + s * 0.74f), new PointF(x + s * 0.26f, y + s * 0.95f), new PointF(x + s * 0.5f, y + s * 0.74f) });
                        break;
                }
            }
        }

        public static GraphicsPath Rund(RectangleF r, float radius)
        {
            float d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static Icon Symbol()
        {
            try
            {
                using (var s = typeof(Zeichner).Assembly.GetManifestResourceStream("geisterhand.ico")) if (s != null) return new Icon(s);
            }
            catch { }
            using (var bmp = new Bitmap(64, 64))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (var b = new SolidBrush(Stil.Geist))
                    using (var p = Rund(new RectangleF(2, 2, 60, 60), 14)) g.FillPath(b, p);
                    Geist(g, 15, 11, 34, Color.White, Stil.Geist);
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        /// <summary>Ein Absatz mit Umbruch. Gibt seine Höhe zurück; gemalt wird nur, wenn malen gesetzt ist.</summary>
        public static float Absatz(Graphics g, string text, Font f, Color farbe, float x, float y, float breite, bool malen)
        {
            breite = Math.Max(60, breite);
            SizeF m = g.MeasureString(text, f, (int)breite);
            if (malen) using (var b = new SolidBrush(farbe)) g.DrawString(text, f, b, new RectangleF(x, y, breite, m.Height + 2));
            return m.Height;
        }
    }

    /// <summary>Ein Schritt aus dem Verlauf.</summary>
    class Eintrag
    {
        public DateTime Zeit;
        public string Werkzeug = "", Programm = "", Titel = "", Klasse = "", Ergebnis = "", Technik, Teil, Quelle = "";
        public Dictionary<string, string> P = new Dictionary<string, string>();
        public bool Ok = true;
        public long Ms;
        string satz;

        static string Str(JsonObject o, string k)
        {
            var n = o[k];
            return n == null ? "" : (string)n;
        }

        public static Eintrag Aus(string zeile)
        {
            try
            {
                var o = JsonNode.Parse(zeile) as JsonObject;
                if (o == null) return null;
                var e = new Eintrag();
                e.Zeit = DateTime.Parse(Str(o, "t"), CultureInfo.InvariantCulture);
                e.Werkzeug = Str(o, "w");
                e.Programm = Str(o, "prog");
                e.Titel = Str(o, "titel");
                e.Klasse = Str(o, "kl");
                e.Ergebnis = Str(o, "erg");
                e.Quelle = Str(o, "q");
                e.Technik = o["tech"] == null ? null : (string)o["tech"];
                e.Teil = o["teil"] == null ? null : (string)o["teil"];
                e.Ok = o["ok"] == null || (bool)o["ok"];
                e.Ms = o["ms"] == null ? 0 : (long)o["ms"];
                var p = o["p"] as JsonObject;
                if (p != null)
                    foreach (var kv in p)
                        if (kv.Value != null) e.P[kv.Key] = Werkzeuge.WertText(kv.Value);
                return e;
            }
            catch { return null; }
        }

        /// <summary>Der Schritt wurde nicht ausgeführt, weil der Nutzer im Vollbild war (Vollbild-Schutz).</summary>
        public bool Aufgeschoben { get { return !Ok && Ergebnis.IndexOf("Aufgeschoben (Vollbild-Schutz)", StringComparison.Ordinal) >= 0; } }

        /// <summary>Der Schritt ging schon an das Programm, aber die Bestätigung fehlt: Er kann angekommen sein.</summary>
        public bool Ungewiss { get { return !Ok && !Aufgeschoben && Ergebnis.IndexOf("Ungewiss: ", StringComparison.Ordinal) >= 0; } }

        /// <summary>0 = nur angesehen, 1 = etwas bedient, 2 = nicht geklappt, 3 = aufgeschoben (Vollbild-Schutz), 4 = ungewiss.</summary>
        public int Art
        {
            get
            {
                if (Aufgeschoben) return 3;
                if (Ungewiss) return 4;
                if (!Ok) return 2;
                switch (Werkzeug)
                {
                    case "fenster": case "lesen": case "text": case "bild": case "warten": return 0;
                    case "menue": return Angabe("waehlen") == null ? 0 : 1;
                    case "schirm":
                        {
                            string a = Angabe("aktion") ?? "";
                            return a == "edge" || a == "start" || a == "stop" || a == "anmelden" || a.StartsWith("aufr") ? 1 : 0;
                        }
                    default: return 1;
                }
            }
        }

        static readonly Dictionary<string, string> Namen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "msedge", "Edge" }, { "chrome", "Chrome" }, { "firefox", "Firefox" }, { "notepad", "Editor" }, { "explorer", "Explorer" },
            { "code", "VS Code" }, { "winword", "Word" }, { "excel", "Excel" }, { "outlook", "Outlook" }, { "powerpnt", "PowerPoint" },
            { "whatsapp.root", "WhatsApp" }, { "whatsapp", "WhatsApp" }, { "obs64", "OBS" }, { "geisterhand", "Geisterhand" },
            { "windowsterminal", "Terminal" }, { "discord", "Discord" }, { "spotify", "Spotify" }, { "cmd", "Eingabeaufforderung" },
            { "mspaint", "Paint" }, { "pioneergame", "ARC Raiders" }, { "steamwebhelper", "Steam" }, { "applicationframehost", "Windows-App" }, { "calculatorapp", "Rechner" }, { "systemsettings", "Einstellungen" }
        };

        public static string SchoenerName(string prozess, string titel)
        {
            if (string.IsNullOrEmpty(prozess)) return "";
            string n;
            if (Namen.TryGetValue(prozess, out n)) return Sprache.T(n);
            if (prozess.Equals("msedgewebview2", StringComparison.OrdinalIgnoreCase))
            {
                string t = Regex.Replace(titel ?? "", @"^\(\d+\)\s*", "").Trim();
                return t.Length > 0 && t.Length <= 24 ? t : Sprache.T("Web-Ansicht");
            }
            n = prozess;
            int i = n.IndexOf('.');
            if (i > 0) n = n.Substring(0, i);
            return n.Length > 0 ? char.ToUpper(n[0]) + n.Substring(1) : n;
        }

        public string ProgrammName()
        {
            if (string.IsNullOrEmpty(Programm) && Werkzeug == "starten")
            {
                string pf;
                if (P.TryGetValue("pfad", out pf))
                {
                    try { return SchoenerName(Path.GetFileNameWithoutExtension(pf.TrimEnd('\\', '/')), ""); } catch { }
                }
            }
            return SchoenerName(Programm, Titel);
        }

        static readonly Dictionary<string, string> Arten = new Dictionary<string, string>
        {
            { "Button", "Knopf" }, { "SplitButton", "Knopf" }, { "MenuItem", "Menüpunkt" }, { "Edit", "Eingabefeld" }, { "Hyperlink", "Link" },
            { "TabItem", "Reiter" }, { "CheckBox", "Kästchen" }, { "RadioButton", "Auswahlpunkt" }, { "ListItem", "Eintrag" },
            { "DataItem", "Eintrag" }, { "TreeItem", "Eintrag" }, { "ComboBox", "Auswahlfeld" }, { "Document", "Dokument" },
            { "Window", "Fenster" }, { "Pane", "Bereich" }, { "Group", "Gruppe" }, { "Image", "Bild" }, { "Menu", "Menü" },
            { "List", "Liste" }, { "Custom", "Element" }, { "Text", "Text" }
        };

        /// <summary>Macht aus einer technischen Antwort einen Satz für Menschen: deutsche Bezeichnungen, deutsche Anführungszeichen.</summary>
        public static string Menschlich(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            int i = s.IndexOf(" hat kein eigenes Bedienmuster");
            if (i > 0) s = s.Substring(0, i) + Sprache.T(" angeklickt.");
            s = Regex.Replace(s, "\\b([A-Z][A-Za-z]+) \"([^\"]*)\"", m =>
            {
                string a;
                return (Arten.TryGetValue(m.Groups[1].Value, out a) ? Sprache.Art(m.Groups[1].Value, a) : m.Groups[1].Value) + (Sprache.Englisch ? " “" + m.Groups[2].Value + "”" : " „" + m.Groups[2].Value + "“");
            });
            s = Regex.Replace(s, "\"([^\"]*)\"", Sprache.Englisch ? "“$1”" : "„$1“");
            if (Sprache.Englisch) s = Sprache.Antwort(s);
            return s.TrimEnd('.', ' ');
        }

        string Angabe(string name)
        {
            string v;
            return P.TryGetValue(name, out v) ? v : null;
        }

        /// <summary>Der Schritt als kurzer Satz.</summary>
        public string Satz()
        {
            if (satz != null) return satz;
            string erste = (Ergebnis ?? "").Split('\n')[0].Trim();
            string name = Angabe("name");
            if (!Ok)
            {
                if (Werkzeug == "folge") return satz = Sprache.T("Ablauf abgebrochen");
                return satz = Menschlich(erste.StartsWith("Fehler: ") ? erste.Substring(8) : erste);
            }
            switch (Werkzeug)
            {
                case "fenster": return satz = Sprache.T("Liste der offenen Fenster angesehen");
                case "lesen": return satz = Angabe("suche") != null ? Sprache.T("Im Fenster nach „") + Angabe("suche") + Sprache.T("“ gesucht") : (Angabe("typ") != null ? Sprache.T("Im Fenster nach Elementen gesucht") : Sprache.T("Fenster gelesen"));
                case "text": return satz = Sprache.T("Text gelesen") + (name != null ? Sprache.T(" aus „") + name + Sprache.T("“") : "");
                case "bild": return satz = Sprache.T("Bild vom Fenster gemacht");
                case "schirm":
                    switch (Angabe("aktion") ?? "")
                    {
                        case "edge": return satz = Sprache.T("Seite auf dem versteckten Bildschirm geöffnet");
                        case "start": return satz = Sprache.T("Programm auf dem versteckten Bildschirm gestartet");
                        case "bild": return satz = Sprache.T("Bild vom versteckten Bildschirm gemacht");
                        case "aufraeumen": case "aufräumen": case "stop": return satz = Sprache.T("Versteckten Bildschirm geleert");
                        case "anmelden": return satz = Sprache.T("Edge zum Anmelden beim Nutzer geöffnet");
                        default: return satz = Sprache.T("Nachgesehen, was auf dem versteckten Bildschirm liegt");
                    }
                case "tasten":
                    {
                        string t = Angabe("taste"), x = Angabe("text");
                        string wo = name != null ? Sprache.T(" in „") + name + Sprache.T("“") : "";
                        if (t != null && x != null) return satz = Sprache.T("Text getippt ") + x + wo + Sprache.T(", dann Taste ") + t;
                        if (t != null) return satz = Sprache.T("Taste gedrückt: ") + t + wo;
                        return satz = Sprache.T("Text getippt ") + x + wo;
                    }
                case "klick": return satz = name != null ? Sprache.T("Auf „") + name + Sprache.T("“ geklickt") : Sprache.T("Ins Fenster geklickt");
                case "menue": return satz = Angabe("waehlen") != null ? Sprache.T("Menüpunkt gewählt: ") + Angabe("waehlen") : Sprache.T("Menü gelesen");
                case "starten":
                    {
                        string pf = Angabe("pfad") ?? "";
                        string kurz = pf;
                        try { if (pf.IndexOf("://") < 0) kurz = Path.GetFileName(pf.TrimEnd('\\', '/')); } catch { }
                        return satz = Sprache.T("Gestartet: ") + (kurz.Length > 0 ? kurz : pf);
                    }
                case "warten":
                    if (erste.StartsWith("Da nach")) return satz = Sprache.T("Gewartet, bis es da war (") + erste.Substring(8).TrimEnd(':').Replace(Sprache.Englisch ? ',' : '.', Sprache.Englisch ? '.' : ',') + ")";
                    if (erste.StartsWith("Verschwunden")) return satz = Sprache.T("Gewartet, bis es weg war");
                    return satz = Sprache.T("Gewartet");
                case "folge":
                    {
                        int n = (Ergebnis ?? "").Split('\n').Count(z => z.Length > 0 && char.IsDigit(z[0]));
                        return satz = Sprache.T("Ablauf mit ") + n + (n == 1 ? Sprache.T(" Schritt") : Sprache.T(" Schritten")) + Sprache.T(" in einem Zug erledigt");
                    }
                default: return satz = Menschlich(erste);
            }
        }

        public override string ToString()
        {
            return Zeit.ToString("HH:mm:ss") + " " + ProgrammName() + " " + Satz();
        }
    }

    /// <summary>Die Zustandszeile oben: ein Lämpchen in der Farbe des Zustands, der Zustand in Worten und der Stopp-Schalter.</summary>
    class Kopfleiste : Panel
    {
        public string Gross = "", Klein = "";
        public Color Farbe = Stil.Bereit;
        public Button Schalter;

        public Kopfleiste()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Stil.Papier;
        }

        float D(float v) { return v * DeviceDpi / 96f; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Zeichner.Fein(g);
            float cy = Height / 2f, r = D(6.5f), lx = D(36);
            using (var b = new SolidBrush(Color.FromArgb(44, Farbe))) g.FillEllipse(b, lx - r * 2, cy - r * 2, r * 4, r * 4);
            using (var b = new SolidBrush(Farbe)) g.FillEllipse(b, lx - r, cy - r, r * 2, r * 2);

            Font f1 = Stil.Titel(15.5f), f2 = Stil.Schrift(9.5f);
            float h1 = f1.GetHeight(g), h2 = f2.GetHeight(g);
            float x = D(62), y = (Height - h1 - h2) / 2f;
            float breite = Math.Max(40, (Schalter != null ? Schalter.Left : Width) - x - D(18));
            using (var t = new SolidBrush(Stil.Tinte))
            using (var t2 = new SolidBrush(Stil.Blass))
            {
                g.DrawString(Gross, f1, t, new RectangleF(x, y, breite, h1 + 2), Zeichner.EineZeile);
                g.DrawString(Klein, f2, t2, new RectangleF(x + D(1), y + h1, breite, h2 + 2), Zeichner.EineZeile);
            }
            using (var p = new Pen(Stil.Linie)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);
        }
    }

    /// <summary>Ein Eintrag der Seitenleiste. Ein echter Knopf, damit Tastatur, Vorlese-Programme und die KI ihn bedienen können.</summary>
    class NavKnopf : Button
    {
        public int Bild;
        public bool Gewaehlt;
        bool drueber;

        public NavKnopf()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Cursor = Cursors.Hand;
        }

        float D(float v) { return v * DeviceDpi / 96f; }

        protected override void OnMouseEnter(EventArgs e) { drueber = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { drueber = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Zeichner.Fein(g);
            g.Clear(Stil.Nacht);
            var r = new RectangleF(D(10), D(2), Width - D(20), Height - D(4));
            if (Gewaehlt || drueber)
                using (var b = new SolidBrush(Gewaehlt ? Stil.NachtHell : Color.FromArgb(0x1D, 0x23, 0x33)))
                using (var p = Zeichner.Rund(r, D(7))) g.FillPath(b, p);
            if (Gewaehlt)
                using (var b = new SolidBrush(Color.FromArgb(0x8F, 0x82, 0xF2)))
                using (var p = Zeichner.Rund(new RectangleF(r.X, r.Y + D(10), D(3.6f), r.Height - D(20)), D(1.7f))) g.FillPath(b, p);
            Color farbe = Gewaehlt ? Color.White : (drueber ? Color.FromArgb(0xDD, 0xE2, 0xEC) : Stil.NachtText);
            float s = D(18);
            Zeichner.Zeichen(g, Bild, r.X + D(16), r.Y + (r.Height - s) / 2f, s, farbe);
            Font f = Stil.Schrift(10.5f, Gewaehlt);
            float fh = f.GetHeight(g);
            using (var b = new SolidBrush(farbe))
                g.DrawString(Text, f, b, new RectangleF(r.X + D(46), r.Y + (r.Height - fh) / 2f, r.Width - D(52), fh + 2), Zeichner.EineZeile);
            if (Focused && ShowFocusCues)
                using (var p = new Pen(Color.FromArgb(0x9A, 0x8F, 0xF0), 1.5f))
                using (var pf = Zeichner.Rund(new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), D(7))) g.DrawPath(p, pf);
        }
    }

    /// <summary>Eine kleine Flagge zum Umschalten der Sprache, selbst gezeichnet.</summary>
    class FlaggenKnopf : Button
    {
        public readonly bool En;

        public FlaggenKnopf(bool en)
        {
            En = en;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Cursor = Cursors.Hand;
            AccessibleName = en ? "English" : "Deutsch";
            AccessibleDescription = Sprache.Englisch == en ? Sprache.T("ausgewählt") : "";
            new ToolTip().SetToolTip(this, AccessibleName);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Zeichner.Fein(g);
            g.Clear(Stil.Nacht);
            float d = DeviceDpi / 96f;
            bool gewaehlt = Sprache.Englisch == En;
            var r = new RectangleF(4 * d, 4 * d, Width - 8 * d, Height - 8 * d);
            using (var form = Zeichner.Rund(r, 3 * d))
            {
                g.SetClip(form);
                if (!En)
                {
                    using (var b = new SolidBrush(Color.FromArgb(0x10, 0x10, 0x10))) g.FillRectangle(b, r);
                    using (var b = new SolidBrush(Color.FromArgb(0xDD, 0x1C, 0x1A))) g.FillRectangle(b, r.X, r.Y + r.Height / 3f, r.Width, r.Height / 3f);
                    using (var b = new SolidBrush(Color.FromArgb(0xFF, 0xCE, 0x00))) g.FillRectangle(b, r.X, r.Y + r.Height * 2 / 3f, r.Width, r.Height / 3f + 1);
                }
                else
                {
                    using (var b = new SolidBrush(Color.FromArgb(0x01, 0x21, 0x69))) g.FillRectangle(b, r);
                    Color rot = Color.FromArgb(0xC8, 0x10, 0x2E);
                    float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, h = r.Height;
                    using (var p = new Pen(Color.White, h * 0.2f)) { g.DrawLine(p, r.X, r.Y, r.Right, r.Bottom); g.DrawLine(p, r.X, r.Bottom, r.Right, r.Y); }
                    using (var p = new Pen(rot, h * 0.08f)) { g.DrawLine(p, r.X, r.Y, r.Right, r.Bottom); g.DrawLine(p, r.X, r.Bottom, r.Right, r.Y); }
                    using (var p = new Pen(Color.White, h * 0.34f)) { g.DrawLine(p, cx, r.Y, cx, r.Bottom); g.DrawLine(p, r.X, cy, r.Right, cy); }
                    using (var p = new Pen(rot, h * 0.2f)) { g.DrawLine(p, cx, r.Y, cx, r.Bottom); g.DrawLine(p, r.X, cy, r.Right, cy); }
                }
                if (!gewaehlt) using (var b = new SolidBrush(Color.FromArgb(140, Stil.Nacht))) g.FillRectangle(b, r);
                g.ResetClip();
            }
            if (gewaehlt || Focused)
                using (var p = new Pen(gewaehlt ? Color.White : Color.FromArgb(0x9A, 0x8F, 0xF0), 1.5f * d))
                using (var pf = Zeichner.Rund(new RectangleF(1.5f * d, 1.5f * d, Width - 3 * d, Height - 3 * d), 5 * d)) g.DrawPath(p, pf);
        }
    }

    /// <summary>Die dunkle Seitenleiste links: Name des Programms, die Seiten und unten der Hinweis auf den Stopp-Griff.</summary>
    class Reiter : Panel
    {
        public event EventHandler Gewechselt;
        readonly List<NavKnopf> knoepfe = new List<NavKnopf>();
        int wahl;

        public Reiter()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Stil.Nacht;
        }

        int D(int v) { return (int)Math.Round(v * DeviceDpi / 96.0); }

        public void Setze(string[] namen, int[] bilder)
        {
            for (int i = 0; i < namen.Length; i++)
            {
                var b = new NavKnopf { Text = namen[i], Bild = bilder[i], BackColor = Stil.Nacht, ForeColor = Color.White, Font = Stil.Schrift(10.5f) };
                int nr = i;
                b.Click += (o, a) => Wahl = nr;
                knoepfe.Add(b);
                Controls.Add(b);
            }
            foreach (bool en in new[] { false, true })
            {
                var f = new FlaggenKnopf(en);
                f.Click += (o, a) => { if (SpracheGewaehlt != null && Sprache.Englisch != f.En) SpracheGewaehlt(f.En); };
                flaggen.Add(f);
                Controls.Add(f);
            }
            Ordne();
        }

        public event Action<bool> SpracheGewaehlt;
        readonly List<FlaggenKnopf> flaggen = new List<FlaggenKnopf>();

        /// <summary>Setzt den Tastatur-Fokus auf den gewählten Eintrag (statt in ein Eingabefeld).</summary>
        public void Fokus()
        {
            if (wahl < knoepfe.Count) knoepfe[wahl].Select();
        }

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int Wahl
        {
            get { return wahl; }
            set
            {
                if (value == wahl || value < 0 || value >= knoepfe.Count) return;
                wahl = value;
                Ordne();
                if (Gewechselt != null) Gewechselt(this, EventArgs.Empty);
            }
        }

        void Ordne()
        {
            int y = D(98);
            // In niedrigen Fenstern rücken die Einträge zusammen, statt unter die Flaggen zu rutschen.
            int schritt = Math.Max(D(28), Math.Min(D(44), (Height - D(104) - y) / Math.Max(1, knoepfe.Count)));
            for (int i = 0; i < knoepfe.Count; i++)
            {
                var b = knoepfe[i];
                b.SetBounds(0, y, Width, schritt - D(2));
                b.Gewaehlt = i == wahl;
                b.AccessibleDescription = i == wahl ? Sprache.T("ausgewählt") : "";
                b.Invalidate();
                y += schritt;
            }
            for (int i = 0; i < flaggen.Count; i++) flaggen[i].SetBounds(D(20) + i * D(44), Height - D(98), D(38), D(28));
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Ordne();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Zeichner.Fein(g);
            int s = D(30);
            Zeichner.Geist(g, D(24), D(26), s, Color.White, Stil.Nacht);
            Font f1 = Stil.Titel(15f), f2 = Stil.Schrift(8.5f);
            float h1 = f1.GetHeight(g);
            using (var w = new SolidBrush(Color.White)) g.DrawString("Geisterhand", f1, w, D(64), D(24));
            using (var t = new SolidBrush(Stil.NachtText))
            {
                g.DrawString("Version " + Program.Version, f2, t, D(65), D(24) + h1 - D(1));
                g.DrawString(Sprache.T("von Boschkoo"), f2, t, D(65), D(24) + h1 - D(1) + f2.GetHeight(g));
                string fuss = Sprache.T("Strg + Alt + Pause hält die KI sofort an.");
                float br = Width - D(44);
                SizeF m = g.MeasureString(fuss, f2, (int)br);
                g.DrawString(fuss, f2, t, new RectangleF(D(24), Height - m.Height - D(20), br, m.Height + 2));
            }
        }
    }

    /// <summary>
    /// Der erfundene Bildschirm als Bild im Fenster: ein Gehäuse mit Standfuß, darin live, was auf dem versteckten Bildschirm liegt.
    /// </summary>
    class SchirmAnsicht : Control
    {
        /// <summary>Holt und malt das Bild. Gefüllt wird er vom Bildfaden des Hauptfensters.</summary>
        public readonly Bildleitung Strom = new Bildleitung();
        volatile IntPtr griff;
        public List<Fenster> Dort = new List<Fenster>();
        public bool An;
        public Size Groesse = new Size(1920, 1080);

        public SchirmAnsicht()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Stil.Papier;
            AccessibleRole = AccessibleRole.Graphic;
            AccessibleName = Sprache.T("Versteckter Bildschirm: aus");
        }

        float D(float v) { return v * DeviceDpi / 96f; }

        void Lage(out RectangleF gehaeuse, out Rectangle flaeche)
        {
            float geh = D(9), fuss = D(30);
            double seit = (double)Groesse.Width / Groesse.Height;
            float bw = Width - 2 * geh - D(4), bh = (float)(bw / seit);
            float maxH = Height - fuss - 2 * geh - D(2);
            if (bh > maxH) { bh = maxH; bw = (float)(bh * seit); }
            int ibw = Math.Max(1, (int)bw), ibh = Math.Max(1, (int)bh);
            int gx = (int)((Width - ibw - 2 * geh) / 2f), gy = (int)D(1);
            gehaeuse = new RectangleF(gx, gy, ibw + 2 * geh, ibh + 2 * geh);
            flaeche = new Rectangle((int)(gx + geh), (int)(gy + geh), ibw, ibh);
        }

        /// <summary>Breite der Bildfläche in Bildpunkten – genau so breit wird das Bild angefordert, damit es scharf bleibt.</summary>
        public int BildBreite
        {
            get { RectangleF g; Rectangle f; Lage(out g, out f); return Math.Max(320, Math.Min(2560, f.Width)); }
        }

        /// <summary>Das Fenster dieser Ansicht, auch für andere Fäden lesbar.</summary>
        public IntPtr Griff { get { return griff; } }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); griff = Handle; }
        protected override void OnHandleDestroyed(EventArgs e) { griff = IntPtr.Zero; base.OnHandleDestroyed(e); }

        /// <summary>Das Bild ist neu: nur die Bildfläche neu zeichnen, nicht das Gehäuse. Geht aus jedem Faden.</summary>
        public void NeuesBild()
        {
            RectangleF g; Rectangle f;
            Lage(out g, out f);
            Bildleitung.Auffrischen(griff, f);
        }

        public void Setze(bool an, List<Fenster> dort, Size groesse)
        {
            Dort = dort;
            An = an;
            if (groesse.Width > 0 && groesse.Height > 0) Groesse = groesse;
            AccessibleName = An ? Sprache.T("Versteckter Bildschirm: an, ") + dort.Count + (Sprache.Englisch ? "" : " Fenster") : Sprache.T("Versteckter Bildschirm: aus");
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            RectangleF gehaeuse;
            Rectangle flaeche;
            Lage(out gehaeuse, out flaeche);
            if (An && flaeche.Contains(e.ClipRectangle) && Strom.Male(g, flaeche)) return;      // nur das Bild ist neu
            Zeichner.Fein(g);
            g.Clear(BackColor);
            if (flaeche.Width < 40 || flaeche.Height < 30) return;

            // Standfuß
            float mx = gehaeuse.X + gehaeuse.Width / 2f, fy = gehaeuse.Bottom - D(2);
            using (var b = new SolidBrush(Color.FromArgb(0x2B, 0x32, 0x44)))
                g.FillPolygon(b, new[] { new PointF(mx - D(30), fy), new PointF(mx + D(30), fy), new PointF(mx + D(40), fy + D(22)), new PointF(mx - D(40), fy + D(22)) });
            using (var b = new SolidBrush(Stil.Gehaeuse))
            using (var p = Zeichner.Rund(new RectangleF(mx - D(84), fy + D(21), D(168), D(7)), D(3.4f))) g.FillPath(b, p);

            // Gehäuse und Bildfläche
            using (var b = new SolidBrush(Stil.Gehaeuse))
            using (var p = Zeichner.Rund(gehaeuse, D(11))) g.FillPath(b, p);
            using (var b = new SolidBrush(Stil.Glas)) g.FillRectangle(b, flaeche);

            if (!An || !Strom.Male(g, flaeche))
            {
                float s = Math.Min(D(54), flaeche.Height * 0.2f);
                Font f1 = Stil.Titel(16f), f2 = Stil.Schrift(10f);
                string t1 = Sprache.T("Der Bildschirm ist aus");
                string t2 = Sprache.T("Sobald die KI hier ein Programm öffnet, siehst du es live. Auf deinen echten Bildschirmen bewegt sich dabei nichts.");
                float br = Math.Min(flaeche.Width * 0.8f, D(470));
                SizeF m1 = g.MeasureString(t1, f1), m2 = g.MeasureString(t2, f2, (int)br);
                float hoehe = s * 1.12f + D(18) + m1.Height + D(6) + m2.Height;
                float y = flaeche.Y + (flaeche.Height - hoehe) / 2f;
                Zeichner.Geist(g, flaeche.X + (flaeche.Width - s) / 2f, y, s, Color.FromArgb(0x3A, 0x42, 0x57), Stil.Glas);
                y += s * 1.12f + D(18);
                using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                using (var b1 = new SolidBrush(Color.FromArgb(0xD4, 0xD9, 0xE4)))
                using (var b2 = new SolidBrush(Stil.Schau))
                {
                    g.DrawString(t1, f1, b1, new RectangleF(flaeche.X, y, flaeche.Width, m1.Height + 2), sf);
                    y += m1.Height + D(6);
                    g.DrawString(t2, f2, b2, new RectangleF(flaeche.X + (flaeche.Width - br) / 2f, y, br, m2.Height + 4), sf);
                }
            }

            // Betriebslämpchen im unteren Rahmen
            float lr = D(2.2f), geh = D(9);
            using (var b = new SolidBrush(An ? Color.FromArgb(0x3F, 0xD0, 0x8A) : Color.FromArgb(0x3A, 0x42, 0x57)))
                g.FillEllipse(b, gehaeuse.Right - D(22), gehaeuse.Bottom - geh / 2f - lr, lr * 2, lr * 2);
        }
    }

    /// <summary>Zahlen von heute und ein Zeitstreifen der letzten 30 Minuten: jeder Strich ein Schritt.</summary>
    class Streifen : Control
    {
        public List<Eintrag> Daten = new List<Eintrag>();

        public Streifen()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        int D(int v) { return (int)Math.Round(v * DeviceDpi / 96.0); }

        void Zahl(Graphics g, float x, float breite, string wert, string unter, Color farbe)
        {
            Font f1 = Stil.Titel(20f), f2 = Stil.Schrift(9f);
            float h1 = f1.GetHeight(g);
            float y = D(13);
            using (var b = new SolidBrush(farbe)) g.DrawString(wert, f1, b, new RectangleF(x - D(3), y, breite, h1 + 2), Zeichner.EineZeile);
            using (var b = new SolidBrush(Stil.Blass)) g.DrawString(unter, f2, b, new RectangleF(x, y + h1 - D(2), breite, f2.GetHeight(g) + 2), Zeichner.EineZeile);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Zeichner.Fein(g);
            g.Clear(Stil.Papier);
            DateTime jetzt = DateTime.Now, heute = jetzt.Date;
            int schritte = 0, fehler = 0;
            string zuletzt = Sprache.T("noch nichts");
            foreach (var x in Daten)
            {
                if (x.Zeit < heute || x.Werkzeug == "folge") continue;
                schritte++;
                if (!x.Ok && !x.Aufgeschoben) fehler++;
            }
            for (int i = Daten.Count - 1; i >= 0; i--)
                if (Daten[i].Art == 1 && Daten[i].ProgrammName().Length > 0) { zuletzt = Daten[i].ProgrammName(); break; }

            string lesbar = schritte + (schritte == 1 ? Sprache.T(" Schritt heute, ") : Sprache.T(" Schritte heute, ")) + fehler + Sprache.T(" nicht geklappt, zuletzt bedient: ") + zuletzt;
            if (AccessibleName != lesbar) AccessibleName = lesbar;
            Zahl(g, D(26), D(104), schritte.ToString(), schritte == 1 ? Sprache.T("Schritt heute") : Sprache.T("Schritte heute"), Stil.Tinte);
            Zahl(g, D(140), D(116), fehler.ToString(), Sprache.T("nicht geklappt"), fehler > 0 ? Stil.Halt : Stil.Tinte);
            Zahl(g, D(268), D(170), zuletzt, Sprache.T("zuletzt bedient"), Stil.Tinte);

            // Zeitstreifen
            float x0 = D(462), x1 = Width - D(28);
            if (x1 - x0 > D(150))
            {
                float grund = D(50);
                using (var p = new Pen(Stil.Linie, 1f)) g.DrawLine(p, x0, grund, x1, grund);
                const double minuten = 30;
                foreach (var x in Daten)
                {
                    if (x.Werkzeug == "folge") continue;
                    double alt = (jetzt - x.Zeit).TotalMinutes;
                    if (alt < 0 || alt > minuten) continue;
                    float px = x1 - (float)(alt / minuten * (x1 - x0));
                    int art = x.Art == 3 ? 0 : x.Art;
                    float hoehe = art == 0 ? D(10) : art == 1 ? D(20) : D(28);
                    using (var p = new Pen(art == 0 ? Stil.Schau : art == 1 ? Stil.Geist : art == 4 ? Stil.Offen : Stil.Halt, art == 0 ? 1.4f : 2f))
                        g.DrawLine(p, px, grund - 1, px, grund - hoehe);
                }
                Font f = Stil.Schrift(8.5f);
                using (var b = new SolidBrush(Stil.Blass))
                {
                    g.DrawString(Sprache.T("vor 30 Minuten"), f, b, x0 - D(2), grund + D(6));
                    g.DrawString(Sprache.T("jetzt"), f, b, new RectangleF(x1 - D(80), grund + D(6), D(82), f.GetHeight(g) + 2), Zeichner.Rechts);
                }
            }
            using (var p = new Pen(Stil.Linie)) g.DrawLine(p, 0, Height - 1, Width, Height - 1);
        }
    }

    class Hauptfenster : Form
    {
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mod, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr w, int[] l);

        static CultureInfo De { get { return Sprache.Englisch ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo("de-DE"); } }

        readonly Kopfleiste kopf = new Kopfleiste();
        readonly Button schalter = new Button();
        readonly Reiter reiter = new Reiter();
        readonly Panel buehne = new Panel();
        readonly Panel[] seiten = new Panel[8];
        /// <summary>Reihenfolge in der Seitenleiste: Eintrag i zeigt die Seite ordnung[i].</summary>
        static readonly int[] ordnung = { 4, 0, 5, 6, 7, 1, 2, 3 };
        static readonly bool zweit = Environment.GetEnvironmentVariable("GEISTERHAND_ZWEIT") == "1";
        int seiteJetzt = -1;

        // Seite Bildschirm
        readonly SchirmAnsicht ansicht = new SchirmAnsicht();
        readonly Panel adressRahmen = new Panel();
        readonly TextBox adresse = new TextBox();
        Button oeffnen, allesZu, anmelden, vollbild;
        bool edgeSichtbar;
        string schirmMeldung = "";
        bool schirmFehler;
        DateTime schirmMeldungBis = DateTime.MinValue;
        volatile bool bildSichtbar;
        volatile int bildBreite = 1200;
        volatile bool zu;

        // Seite Verlauf
        readonly Panel frage = new Panel();
        readonly Streifen streifen = new Streifen();
        readonly Panel filterzeile = new Panel();
        readonly CheckBox nurFehler = new CheckBox();
        readonly ListBox liste = new ListBox();
        readonly Panel leer = new Panel();
        readonly Panel detailRahmen = new Panel();
        readonly TextBox detail = new TextBox();
        Button frageJa, frageNein, leerKnopf;

        // Seite Verbinden
        readonly TextBox befehl = new TextBox();
        Button kopieren, pruefen;
        string pruefText = "";
        bool pruefOk = true;

        // Seite Hilfe
        readonly RichTextBox hilfe = new RichTextBox();

        // Seite Fehler melden (das Kästchen senden liegt auf der Seite Einstellungen)
        readonly TextBox notiz = new TextBox();
        readonly TextBox vorschau = new TextBox();
        readonly CheckBox senden = new CheckBox();
        Button erstellen, berichtKopieren, ordnerOeffnen;
        string berichtPfad;

        readonly List<Eintrag> alle = new List<Eintrag>();
        readonly System.Windows.Forms.Timer takt = new System.Windows.Forms.Timer { Interval = 400 };
        long gelesen;
        bool erstesLesen = true;
        string zustand = "";
        int tick;

        int D(int v) { return (int)Math.Round(v * DeviceDpi / 96.0); }

        public Hauptfenster()
        {
            Text = zweit ? "Geisterhand (Test)" : "Geisterhand";
            try { Icon = Zeichner.Symbol(); } catch { }
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Stil.Papier;
            ForeColor = Stil.Tinte;
            Font = Stil.Schrift(10f);
            ClientSize = new Size(D(1140), D(740));
            MinimumSize = Mindestmass();
            var schreibflaeche = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(Math.Min(Width, schreibflaeche.Width), Math.Min(Height, schreibflaeche.Height));
            StartPosition = FormStartPosition.CenterScreen;
            LageHolen();
            // Von der KI geöffnet: nur in die Taskleiste, damit das Fenster nicht über einem Spiel aufgeht.
            if (!zweit && Environment.GetEnvironmentVariable("GEISTERHAND_LEISE") == "1") WindowState = FormWindowState.Minimized;

            BaueKopf();
            BaueVerlauf();
            BaueVerbinden();
            BaueHilfe();
            BaueMelden();
            BaueBildschirm();
            BaueSperrliste();
            BaueRechte();
            BaueEinstellungen();

            buehne.Dock = DockStyle.Fill;
            foreach (var seite in seiten) { seite.Dock = DockStyle.Fill; seite.Visible = false; buehne.Controls.Add(seite); }
            reiter.Dock = DockStyle.Left;
            reiter.Width = D(214);
            reiter.Setze(new[] { Sprache.T("Bildschirm"), Sprache.T("Verlauf"), Sprache.T("Sperrliste"), Sprache.T("Rechte"), Sprache.T("Einstellungen"), Sprache.T("Verbinden"), Sprache.T("Hilfe"), Sprache.T("Fehler melden") }, new[] { 0, 1, 5, 6, 7, 2, 3, 4 });
            reiter.SpracheGewaehlt += en => BeginInvoke(new Action(() => WechsleSprache(en)));
            reiter.Gewechselt += (o, a) => ZeigeSeite(ordnung[reiter.Wahl]);
            kopf.Dock = DockStyle.Top;
            kopf.Height = D(70);

            Controls.Add(buehne);
            Controls.Add(kopf);
            Controls.Add(reiter);
            ZeigeSeite(ordnung[0]);
            StarteBildFaden();

            Nachlesen();
            ZeigeZustand();
            takt.Tick += (o, a) =>
            {
                tick++;
                Nachlesen();
                ZeigeZustand();
                if (tick % 25 == 0) streifen.Invalidate();
                if (tick % 4 == 0) PruefeAdmin();
                bildSichtbar = seiteJetzt == 4 && Visible && WindowState != FormWindowState.Minimized;
                bildBreite = ansicht.BildBreite;
                if (schirmMeldung.Length > 0 && DateTime.Now > schirmMeldungBis) { schirmMeldung = ""; seiten[4].Invalidate(); }
            };
            takt.Start();
        }

        // ------------------------------------------------------------ Bausteine

        Button Knopf(string text, bool haupt)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, Font = Stil.Schrift(10f, haupt), Cursor = Cursors.Hand, UseVisualStyleBackColor = false };
            b.BackColor = haupt ? Stil.Geist : Stil.Papier;
            b.ForeColor = haupt ? Color.White : Stil.Tinte;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = haupt ? Stil.Geist : Stil.Linie;
            b.FlatAppearance.MouseOverBackColor = haupt ? Color.FromArgb(0x4B, 0x3C, 0xC6) : Stil.Nebel;
            b.FlatAppearance.MouseDownBackColor = haupt ? Color.FromArgb(0x3E, 0x31, 0xA8) : Stil.Linie;
            return b;
        }

        /// <summary>Textfeld ohne eigenen Rand; den Rahmen zeichnet MaleFeld auf die Seite.</summary>
        void RahmeFeld(TextBox feld)
        {
            feld.BorderStyle = BorderStyle.None;
            EventHandler neu = (o, a) => { if (feld.Parent != null) feld.Parent.Invalidate(); };
            feld.GotFocus += neu;
            feld.LostFocus += neu;
        }

        /// <summary>Legt ein Textfeld mit Innenabstand in den Rahmen x, y, w, h.</summary>
        void LegeFeld(TextBox feld, int x, int y, int w, int h)
        {
            if (feld.Multiline) feld.SetBounds(x + D(10), y + D(8), w - D(12), h - D(16));
            else { int th = feld.PreferredHeight; feld.SetBounds(x + D(10), y + (h - th) / 2, w - D(20), th); }
            feld.Tag = h;
        }

        void MaleFeld(Graphics g, TextBox feld)
        {
            if (!feld.Visible || !(feld.Tag is int)) return;
            int h = (int)feld.Tag;
            var b = feld.Bounds;
            var r = feld.Multiline ? new Rectangle(b.X - D(10), b.Y - D(8), b.Width + D(12), h)
                                   : new Rectangle(b.X - D(10), b.Y - (h - b.Height) / 2, b.Width + D(20), h);
            var alt = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.None;
            using (var f = new SolidBrush(feld.BackColor)) g.FillRectangle(f, r);
            using (var p = new Pen(feld.Focused && !feld.ReadOnly ? Stil.Geist : Stil.Linie)) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
            g.SmoothingMode = alt;
        }

        void BaueKopf()
        {
            schalter.FlatStyle = FlatStyle.Flat;
            schalter.UseVisualStyleBackColor = false;
            schalter.BackColor = Color.White;
            schalter.FlatAppearance.BorderSize = 1;
            schalter.FlatAppearance.MouseOverBackColor = Color.FromArgb(0xF4, 0xF5, 0xF9);
            schalter.FlatAppearance.MouseDownBackColor = Color.FromArgb(0xE6, 0xE8, 0xEF);
            schalter.Font = Stil.Schrift(10.5f, true);
            schalter.Size = new Size(D(136), D(38));
            schalter.Cursor = Cursors.Hand;
            schalter.Click += (o, a) => Umschalten();
            new ToolTip().SetToolTip(schalter, Sprache.T("Hält die KI sofort an oder gibt sie wieder frei. Geht auch mit Strg + Alt + Pause."));
            kopf.Schalter = schalter;
            kopf.Controls.Add(schalter);
            kopf.Resize += (o, a) => schalter.Location = new Point(kopf.Width - schalter.Width - D(28), (kopf.Height - schalter.Height) / 2);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            reiter.Fokus();
            if (nachSprache) NachOben(); else BeginInvoke(new Action(ZeigeAmMonitor));
        }

        // ------------------------------------------------------------ Seite Bildschirm

        void BaueBildschirm()
        {
            var seite = seiten[4] = new Panel { BackColor = Stil.Papier };
            typeof(Panel).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(seite, true, null);

            adressRahmen.BackColor = Stil.Papier;
            adressRahmen.Cursor = Cursors.IBeam;
            adressRahmen.Click += (o, a) => adresse.Focus();
            adressRahmen.Paint += (o, a) =>
            {
                using (var p = new Pen(adresse.Focused ? Stil.Geist : Stil.Linie))
                    a.Graphics.DrawRectangle(p, 0, 0, adressRahmen.Width - 1, adressRahmen.Height - 1);
            };
            adresse.Font = Stil.Schrift(10.5f);
            adresse.BorderStyle = BorderStyle.None;
            adresse.BackColor = Stil.Papier;
            adresse.ForeColor = Stil.Tinte;
            adresse.PlaceholderText = Sprache.T("Adresse oder Programm, zum Beispiel youtube.com");
            adresse.AccessibleName = Sprache.T("Adresse oder Programm für den versteckten Bildschirm");
            adresse.GotFocus += (o, a) => adressRahmen.Invalidate();
            adresse.LostFocus += (o, a) => adressRahmen.Invalidate();
            adresse.KeyDown += (o, a) => { if (a.KeyCode == Keys.Enter) { a.SuppressKeyPress = true; OeffneAufSchirm(); } };
            adressRahmen.Controls.Add(adresse);
            oeffnen = Knopf(Sprache.T("Dort öffnen"), true);
            oeffnen.Click += (o, a) => OeffneAufSchirm();
            allesZu = Knopf(Sprache.T("Alles schließen"), false);
            allesZu.Click += (o, a) => SchliesseSchirm();
            anmelden = Knopf(Sprache.T("Anmelden …"), false);
            anmelden.Click += (o, a) => MeldeAn();
            var tipp = new ToolTip();
            tipp.SetToolTip(oeffnen, Sprache.T("Öffnet die Adresse oder das Programm auf dem versteckten Bildschirm."));
            tipp.SetToolTip(anmelden, Sprache.T("Öffnet die Seite einmal sichtbar bei dir, damit du dich dort selbst anmelden kannst."));
            tipp.SetToolTip(allesZu, Sprache.T("Schließt alles, was auf dem versteckten Bildschirm offen ist."));

            seite.Controls.Add(adressRahmen);
            seite.Controls.Add(oeffnen);
            seite.Controls.Add(anmelden);
            seite.Controls.Add(allesZu);
            vollbild = Knopf(Sprache.T("Vollbild"), false);
            vollbild.Click += (o, a) => WaehleVollbild();
            tipp.SetToolTip(vollbild, Sprache.T("Zeigt diesen Bildschirm groß auf einem deiner Monitore. Dort kannst du mit Maus und Tastatur selbst hineingreifen. F11 beendet es."));
            seite.Controls.Add(vollbild);
            ansicht.DoubleClick += (o, a) => SchirmVollbild.Oeffne(SchirmVollbild.Vorschlag());
            tipp.SetToolTip(ansicht, Sprache.T("Doppelklick: als Vollbild öffnen und selbst bedienen"));
            seite.Controls.Add(ansicht);
            seite.Resize += (o, a) => { OrdneBildschirm(); seite.Invalidate(); };
            seite.Paint += (o, a) => MaleBildschirm(a.Graphics, seite);
        }

        /// <summary>
        /// Beim ersten Start mit mehreren Bildschirmen: fragen, welcher Geisterhand gehört. Danach geht der versteckte Bildschirm dort von selbst auf.
        /// Hat die KI das Fenster leise geöffnet, wird nicht gefragt: Ein Dialog würde den Nutzer stören.
        /// </summary>
        void ZeigeAmMonitor()
        {
            bool leise = Environment.GetEnvironmentVariable("GEISTERHAND_LEISE") == "1";
            if (!Monitore.Beantwortet)
            {
                if (leise || Screen.AllScreens.Length < 2) return;
                WaehleMonitor();
                return;
            }
            var m = Monitore.Gewaehlt();
            if (m == null || Monitore.Offen || zweit) return;
            try { if (Win.Liste().Any(f => f.Titel == SchirmVollbild.Titel)) return; } catch { }
            SchirmVollbild.Oeffne(m);
            // Der versteckte Bildschirm füllt den Monitor. Dieses Fenster legt sich dafür in die Taskleiste, sonst läge es mitten davor.
            WindowState = FormWindowState.Minimized;
        }

        /// <summary>Dieses Fenster ersetzt ein anderes, weil der Nutzer die Sprache umgestellt hat.</summary>
        bool nachSprache;

        /// <summary>
        /// Baut das Fenster in der anderen Sprache neu und legt es genau über das alte, bevor das alte zugeht.
        /// So bleibt es vorn und behält Platz und Seite. Andersherum bekäme in der Lücke ein anderes Programm den Vordergrund.
        /// </summary>
        void WechsleSprache(bool en)
        {
            Sprache.Setze(en);
            Environment.SetEnvironmentVariable("GEISTERHAND_LEISE", null);      // ab jetzt bedient der Nutzer das Fenster selbst: nicht mehr leise öffnen
            UnregisterHotKey(Handle, 1);                                        // der Stopp-Schalter gehört gleich dem neuen Fenster
            var neu = new Hauptfenster { nachSprache = true, StartPosition = FormStartPosition.Manual };
            neu.Bounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            if (WindowState == FormWindowState.Maximized) neu.WindowState = FormWindowState.Maximized;
            neu.reiter.Wahl = reiter.Wahl;
            // Angefangenes nicht verlieren
            neu.notiz.Text = notiz.Text;
            neu.sperrfeld.Text = sperrfeld.Text;
            if (Gui.Rahmen != null) Gui.Rahmen.MainForm = neu;
            neu.Show();
            neu.Update();
            SchirmVollbild.NeueSprache();
            Close();
        }

        /// <summary>Holt dieses Fenster über die eigene Vollbild-Ansicht. Liegen beide auf demselben Bildschirm, wäre es sonst verdeckt.</summary>
        void NachOben()
        {
            if (WindowState == FormWindowState.Minimized) return;
            TopMost = true;
            TopMost = false;
            Activate();
        }

        void WaehleMonitor()
        {
            using (var w = new MonitorWahl(Knopf, Screen.FromControl(this).WorkingArea))
                if (w.ShowDialog(this) != DialogResult.OK) return;
            var m = Monitore.Gewaehlt();
            if (m == null || Monitore.Offen) SchirmVollbild.Schliesse();
            else SchirmVollbild.Oeffne(m);
            seiten[4].Invalidate();
            OrdneEinstellungen();
        }

        /// <summary>Bei mehreren Monitoren fragen, auf welchem der versteckte Bildschirm groß erscheinen soll.</summary>
        void WaehleVollbild()
        {
            var alle = Screen.AllScreens;
            if (alle.Length == 1) { SchirmVollbild.Oeffne(alle[0]); return; }
            var m = new ContextMenuStrip { Font = Stil.Schrift(10f) };
            foreach (var s in alle.OrderBy(x => x.DeviceName == SchirmVollbild.Vorschlag().DeviceName ? 0 : 1).ThenBy(x => x.Bounds.X))
            {
                var ziel = s;
                m.Items.Add(SchirmVollbild.MonitorName(s), null, (o, a) => SchirmVollbild.Oeffne(ziel));
            }
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(Sprache.T("Bildschirm festlegen …"), null, (o, a) => WaehleMonitor());
            m.Show(vollbild, new Point(0, vollbild.Height + D(2)));
        }

        void OrdneBildschirm()
        {
            var seite = seiten[4];
            if (seite.Width < 50) return;
            int x = D(28), oben;
            using (var g = seite.CreateGraphics()) oben = D(22) + (int)(Stil.Titel(17f).GetHeight(g) + Stil.Schrift(10f).GetHeight(g)) + D(18);
            int hoehe = D(34);
            oeffnen.Size = new Size(D(118), hoehe);
            allesZu.Size = new Size(D(132), hoehe);
            anmelden.Size = new Size(D(116), hoehe);
            vollbild.Size = new Size(D(92), hoehe);
            allesZu.Location = new Point(seite.Width - x - allesZu.Width, oben);
            anmelden.Location = new Point(allesZu.Left - D(8) - anmelden.Width, oben);
            vollbild.Location = new Point(anmelden.Left - D(8) - vollbild.Width, oben);
            oeffnen.Location = new Point(vollbild.Left - D(8) - oeffnen.Width, oben);
            adressRahmen.SetBounds(x, oben, Math.Max(80, oeffnen.Left - D(8) - x), hoehe);
            int th = adresse.PreferredHeight;
            adresse.SetBounds(D(11), (hoehe - th) / 2, adressRahmen.Width - D(22), th);
            int my = oben + hoehe + D(20);
            ansicht.SetBounds(x, my, seite.Width - 2 * x, Math.Max(80, seite.Height - my - D(60)));
        }

        void MaleBildschirm(Graphics g, Panel seite)
        {
            Zeichner.Fein(g);
            float x = D(28), y = D(22);
            Font f1 = Stil.Titel(17f), f2 = Stil.Schrift(10f), f3 = Stil.Schrift(9f), f3f = Stil.Schrift(9f, true);
            using (var t = new SolidBrush(Stil.Tinte)) g.DrawString(Sprache.T("Versteckter Bildschirm"), f1, t, x - D(2), y);

            // an / aus neben der Überschrift
            {
                bool an = ansicht.An;
                string wort = an ? Sprache.T("an") : Sprache.T("aus");
                float tb = g.MeasureString(Sprache.T("Versteckter Bildschirm"), f1).Width, wb = g.MeasureString(wort, f3f).Width;
                float ph = D(22), px = x + tb + D(8), py = y + (f1.GetHeight(g) - ph) / 2f;
                var feld = new RectangleF(px, py, D(24) + wb + D(8), ph);
                using (var b = new SolidBrush(an ? Color.FromArgb(0xE3, 0xF4, 0xEC) : Stil.Nebel))
                using (var p = Zeichner.Rund(feld, ph / 2f)) g.FillPath(b, p);
                using (var b = new SolidBrush(an ? Stil.Bereit : Stil.Schau)) g.FillEllipse(b, px + D(9), py + ph / 2f - D(7) / 2f, D(7), D(7));
                using (var b = new SolidBrush(an ? Stil.Bereit : Stil.Blass)) g.DrawString(wort, f3f, b, px + D(20), py + (ph - f3f.GetHeight(g)) / 2f);
            }

            y += f1.GetHeight(g);
            using (var t = new SolidBrush(Stil.Blass))
                g.DrawString(Sprache.T("Ein zusätzlicher Bildschirm, den es nur in diesem Programm gibt. Hier arbeitet die KI – auf deinen echten Bildschirmen bewegt sich dabei nichts."),
                             f2, t, new RectangleF(x, y, seite.Width - 2 * x, f2.GetHeight(g) + 2), Zeichner.EineZeile);

            // Fußzeile: was dort offen ist, oder die letzte Meldung
            float fy = ansicht.Bottom + D(16), fh = D(26);
            if (schirmMeldung.Length > 0)
            {
                using (var t = new SolidBrush(schirmFehler ? Stil.Halt : Stil.Blass))
                    g.DrawString(schirmMeldung, f2, t, new RectangleF(x, fy + D(3), seite.Width - 2 * x, fh), Zeichner.EineZeile);
                return;
            }
            if (edgeSichtbar)
            {
                using (var t = new SolidBrush(Stil.Geist))
                    g.DrawString(Sprache.T("Der Edge zum Anmelden ist bei dir geöffnet. Schließ ihn, wenn du fertig bist – erst dann arbeitet die KI dort weiter."),
                                 f2, t, new RectangleF(x, fy + D(3), seite.Width - 2 * x, fh), Zeichner.EineZeile);
                return;
            }
            var dort = ansicht.Dort;
            if (dort.Count == 0)
            {
                using (var t = new SolidBrush(Stil.Blass)) g.DrawString(Sprache.T("Dort ist gerade nichts offen."), f3, t, x, fy + D(4));
                return;
            }
            float cx = x, rechts = seite.Width - x;
            using (var feld = new SolidBrush(Stil.Nebel))
            using (var t = new SolidBrush(Stil.Tinte))
            using (var t2 = new SolidBrush(Stil.Blass))
            {
                int gezeigt = 0;
                foreach (var f in dort)
                {
                    string prog = Eintrag.SchoenerName(f.Prozess, f.Titel);
                    if (prog.Length == 0) prog = f.Prozess ?? "";
                    string titel = (f.Titel ?? "").Replace("\u200B", "");
                    int cut = titel.LastIndexOf(" - Persönlich", StringComparison.Ordinal);
                    if (cut > 0) titel = titel.Substring(0, cut);
                    cut = titel.LastIndexOf(" – Microsoft", StringComparison.Ordinal);
                    if (cut < 0) cut = titel.LastIndexOf(" - Microsoft", StringComparison.Ordinal);
                    if (cut > 0) titel = titel.Substring(0, cut);
                    if (titel.Length > 34) titel = titel.Substring(0, 33) + "…";
                    if (titel == prog) titel = "";
                    float b1 = g.MeasureString(prog, f3f).Width, b2 = titel.Length > 0 ? g.MeasureString(titel, f3).Width : 0;
                    float breite = D(10) + b1 + (b2 > 0 ? b2 : 0) + D(8);
                    if (cx + breite > rechts - D(40))
                    {
                        g.DrawString("+" + (dort.Count - gezeigt), f3, t2, cx, fy + D(4));
                        break;
                    }
                    using (var p = Zeichner.Rund(new RectangleF(cx, fy, breite, fh), fh / 2f)) g.FillPath(feld, p);
                    g.DrawString(prog, f3f, t, cx + D(9), fy + (fh - f3f.GetHeight(g)) / 2f);
                    if (b2 > 0) g.DrawString(titel, f3, t2, cx + D(9) + b1 - D(2), fy + (fh - f3.GetHeight(g)) / 2f);
                    cx += breite + D(8);
                    gezeigt++;
                }
            }
        }

        void MeldeSchirm(string text, bool fehler)
        {
            schirmMeldung = text ?? "";
            schirmFehler = fehler;
            schirmMeldungBis = DateTime.Now.AddSeconds(fehler ? 9 : 5);
            seiten[4].Invalidate();
        }

        /// <summary>Der Nutzer öffnet selbst etwas auf dem versteckten Bildschirm.</summary>
        void OeffneAufSchirm()
        {
            string t = adresse.Text.Trim();
            if (t.Length == 0) { adresse.Focus(); return; }
            oeffnen.Enabled = false;
            MeldeSchirm(Sprache.T("Wird geöffnet …"), false);
            System.Threading.Tasks.Task.Run(() =>
            {
                string meldung;
                bool fehler = false;
                try
                {
                    meldung = Schirm.Oeffne(t);
                    Program.Log("Nutzer hat selbst etwas auf dem versteckten Bildschirm geöffnet");
                }
                catch (Exception ex) { meldung = ex.Message; fehler = true; }
                try { BeginInvoke((Action)(() => { oeffnen.Enabled = true; MeldeSchirm(meldung, fehler); if (!fehler) adresse.Clear(); })); } catch { }
            });
        }

        /// <summary>Der Nutzer meldet sich selbst an: der Edge des versteckten Bildschirms geht dafür einmal sichtbar bei ihm auf.</summary>
        void MeldeAn()
        {
            string t = adresse.Text.Trim();
            if (t.Length == 0 || t.Contains(" ") || !t.Contains("."))
            {
                MeldeSchirm(Sprache.T("Trag zuerst die Adresse der Seite ein, bei der du dich anmelden willst, zum Beispiel studio.youtube.com."), true);
                adresse.Focus();
                return;
            }
            string url = t.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? t : "https://" + t;
            if (MessageBox.Show(this,
                    Sprache.T("Geisterhand öffnet den Edge des versteckten Bildschirms einmal sichtbar bei dir. Dafür wird er dort kurz geschlossen.\n\n") +
                    Sprache.T("Melde dich selbst an und schließe das Edge-Fenster danach wieder. Ab dann ist auch die KI dort angemeldet. ") +
                    Sprache.T("Dein Passwort sieht Geisterhand dabei nicht.\n\nJetzt öffnen?"),
                    "Geisterhand", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            anmelden.Enabled = false;
            MeldeSchirm(Sprache.T("Wird geöffnet …"), false);
            System.Threading.Tasks.Task.Run(() =>
            {
                string meldung;
                bool fehler = false;
                try
                {
                    meldung = Schirm.EdgeZumAnmelden(url);
                    Program.Log("Nutzer öffnet den Edge des versteckten Bildschirms sichtbar, um sich selbst anzumelden");
                }
                catch (Exception ex) { meldung = ex.Message; fehler = true; }
                try { BeginInvoke((Action)(() => { anmelden.Enabled = true; MeldeSchirm(meldung, fehler); if (!fehler) adresse.Clear(); })); } catch { }
            });
        }

        void SchliesseSchirm()
        {
            if (ansicht.Dort.Count == 0) { MeldeSchirm(Sprache.T("Dort ist nichts offen."), false); return; }
            if (MessageBox.Show(this, Sprache.T("Alles auf dem versteckten Bildschirm schließen?\n\nWas die KI dort gerade tut, wird abgebrochen."), "Geisterhand",
                                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            allesZu.Enabled = false;
            System.Threading.Tasks.Task.Run(() =>
            {
                string meldung;
                bool fehler = false;
                try { meldung = Schirm.Aufraeumen(); Program.Log("Nutzer hat den versteckten Bildschirm geleert"); }
                catch (Exception ex) { meldung = ex.Message; fehler = true; }
                try { BeginInvoke((Action)(() => { allesZu.Enabled = true; MeldeSchirm(meldung, fehler); })); } catch { }
            });
        }

        /// <summary>
        /// Holt im Hintergrund das Bild des versteckten Bildschirms, solange die Ansicht wirklich zu sehen ist. Wie oft, bestimmt Bildtakt:
        /// öfter bei Bewegung, selten bei Stillstand und neben einem Spiel. Was dort offen ist, wird höchstens einmal je Sekunde nachgesehen.
        /// </summary>
        void StarteBildFaden()
        {
            var faden = new Thread(() =>
            {
                var strom = ansicht.Strom;
                var takt = new Bildtakt("Fenster");
                var dort = new List<Fenster>();
                bool sichtbar = false, warDa = false;
                long stand = 0;
                try
                {
                    while (!zu)
                    {
                        if (!bildSichtbar || !Bildtakt.Sichtbar(ansicht.Griff)) { takt.Unsichtbar(strom); Thread.Sleep(300); continue; }
                        long start = Environment.TickCount64;
                        int breite = bildBreite;
                        try
                        {
                            bool nachsehen = start - stand >= 950;
                            if (nachsehen)
                            {
                                stand = start;
                                dort = Schirm.Offen ? Schirm.Fenster().Where(f => f.Pid != (uint)Environment.ProcessId).ToList() : new List<Fenster>();
                                sichtbar = Schirm.EdgeSichtbar();
                            }
                            Rectangle neu;
                            bool da = strom.Hole(breite, dort.Count == 0, out neu);      // auch leer: dann ist der Schreibtisch zu sehen
                            if (!da && dort.Count == 0) strom.Leere();
                            int hoehe = strom.Hoehe;
                            if (da) takt.Ergebnis(hoehe == 0 ? 0 : (double)neu.Height / hoehe, strom.KostenMs);
                            if (nachsehen || da != warDa)
                            {
                                warDa = da;
                                var liste = dort;
                                bool an = da || liste.Count > 0, edge = sichtbar;
                                var gr = Win.Bildschirm();
                                BeginInvoke((Action)(() =>
                                {
                                    if (an == ansicht.An && gr == ansicht.Groesse && edge == edgeSichtbar && liste.Select(f => f.Titel).SequenceEqual(ansicht.Dort.Select(f => f.Titel))) return;
                                    edgeSichtbar = edge;
                                    ansicht.Setze(an, liste, gr);
                                    seiten[4].Invalidate();
                                }));
                            }
                            if (!neu.IsEmpty) ansicht.NeuesBild();
                        }
                        catch { }
                        // Andere Größe: gleich ein passendes Bild holen, sonst bliebe es bis zum nächsten Mal unscharf.
                        while (!zu && bildSichtbar && bildBreite == breite)
                        {
                            long rest = start + Math.Max(takt.Abstand(true), SchirmVollbild.IstOffen ? 1000 : 0) - Environment.TickCount64;
                            if (rest <= 0) break;
                            Thread.Sleep((int)Math.Min(rest, 100));
                        }
                    }
                }
                finally { strom.Dispose(); }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
            faden.Start();
        }

        void BaueVerlauf()
        {
            var seite = seiten[0] = new Panel { BackColor = Stil.Papier };

            // Frage nach den Fehlerberichten, bis sie beantwortet ist
            frage.Dock = DockStyle.Top;
            frage.Height = D(86);
            frage.BackColor = Stil.GeistHell;
            frage.Visible = Einstellung.BerichteSenden == null;
            frageJa = Knopf(Sprache.T("Ja, senden"), true);
            frageNein = Knopf(Sprache.T("Nein"), false);
            frageJa.Click += (o, a) => Antworte("ja");
            frageNein.Click += (o, a) => Antworte("nein");
            frage.AccessibleName = Sprache.T("Darf Geisterhand Fehlerberichte senden, um das Programm zu verbessern? Gesendet werden nur Technik-Angaben zu Fehlern, nie Texte, Namen oder Titel aus deinen Fenstern.");
            frage.Controls.Add(frageJa);
            frage.Controls.Add(frageNein);
            frage.Resize += (o, a) =>
            {
                frageNein.SetBounds(frage.Width - D(28) - D(84), D(26), D(84), D(34));
                frageJa.SetBounds(frageNein.Left - D(10) - D(118), D(26), D(118), D(34));
                frage.Invalidate();
            };
            frage.Paint += (o, a) =>
            {
                var g = a.Graphics;
                Zeichner.Fein(g);
                float x = D(26), breite = frageJa.Left - x - D(20);
                float y = D(13);
                y += Zeichner.Absatz(g, Sprache.T("Darf Geisterhand Fehlerberichte senden, um das Programm zu verbessern?"), Stil.Schrift(10.5f, true), Stil.Tinte, x, y, breite, true) + D(2);
                Zeichner.Absatz(g, Sprache.T("Gesendet werden nur Technik-Angaben zu Fehlern, nie Texte, Namen oder Titel aus deinen Fenstern. Unter „Einstellungen“ kannst du das jederzeit ändern."), Stil.Schrift(9.5f), Stil.Blass, x, y, breite, true);
            };

            streifen.Dock = DockStyle.Top;
            streifen.Height = D(88);
            streifen.Daten = alle;

            filterzeile.Dock = DockStyle.Top;
            filterzeile.Height = D(40);
            filterzeile.BackColor = Stil.Papier;
            nurFehler.Text = Sprache.T("Nur zeigen, was nicht geklappt hat");
            nurFehler.AutoSize = true;
            nurFehler.Location = new Point(D(26), D(10));
            nurFehler.CheckedChanged += (o, a) => FuelleListe();
            filterzeile.Controls.Add(nurFehler);
            filterzeile.Resize += (o, a) => filterzeile.Invalidate();
            filterzeile.Paint += (o, a) =>
            {
                var g = a.Graphics;
                Zeichner.Fein(g);
                Font f = Stil.Schrift(9f);
                string[] worte = { Sprache.T("nur angesehen"), Sprache.T("etwas bedient"), Sprache.T("nicht geklappt"), Sprache.T("aufgeschoben"), Sprache.T("ungewiss") };
                float gesamt = 0;
                foreach (var w in worte) gesamt += D(18) + g.MeasureString(w, f).Width + D(14);
                float x = filterzeile.Width - D(22) - gesamt, cy = filterzeile.Height / 2f;
                if (x < nurFehler.Right + D(20)) return;
                using (var b = new SolidBrush(Stil.Blass))
                    for (int i = 0; i < worte.Length; i++)
                    {
                        Zeichner.Marke(g, i, x + D(6), cy, D(5));
                        g.DrawString(worte[i], f, b, x + D(16), cy - f.GetHeight(g) / 2f);
                        x += D(18) + g.MeasureString(worte[i], f).Width + D(14);
                    }
                using (var p = new Pen(Stil.Linie)) g.DrawLine(p, 0, filterzeile.Height - 1, filterzeile.Width, filterzeile.Height - 1);
            };

            liste.Dock = DockStyle.Fill;
            liste.DrawMode = DrawMode.OwnerDrawFixed;
            liste.ItemHeight = D(34);
            liste.IntegralHeight = false;
            liste.BorderStyle = BorderStyle.None;
            liste.BackColor = Stil.Papier;
            liste.DrawItem += MaleZeile;
            liste.SelectedIndexChanged += (o, a) => ZeigeEinzelheiten();
            liste.Resize += (o, a) => liste.Invalidate();

            leer.Dock = DockStyle.Fill;
            leer.BackColor = Stil.Papier;
            leerKnopf = Knopf(Sprache.T("So verbindest du Claude"), true);
            leerKnopf.Click += (o, a) => reiter.Wahl = Array.IndexOf(ordnung, 1);
            leer.Controls.Add(leerKnopf);
            leer.Paint += (o, a) =>
            {
                var g = a.Graphics;
                Zeichner.Fein(g);
                float x = D(28), y = D(30), breite = Math.Min(leer.Width - D(56), D(620));
                y += Zeichner.Absatz(g, nurFehler.Checked ? Sprache.T("Bisher hat alles geklappt") : Sprache.T("Noch nichts passiert"), Stil.Titel(17f), Stil.Tinte, x, y, breite, true) + D(6);
                y += Zeichner.Absatz(g, nurFehler.Checked
                    ? Sprache.T("Sobald ein Schritt nicht klappt, steht er hier.")
                    : Sprache.T("Sobald eine KI über Geisterhand ein Fenster liest oder bedient, steht hier jeder einzelne Schritt."), Stil.Schrift(10.5f), Stil.Blass, x, y, breite, true) + D(18);
                leerKnopf.Visible = !nurFehler.Checked;
                leerKnopf.SetBounds((int)x, (int)y, D(206), D(36));
            };

            detailRahmen.Dock = DockStyle.Bottom;
            detailRahmen.Height = D(46);
            detailRahmen.BackColor = Stil.Nebel;
            detailRahmen.Padding = new Padding(D(26), D(14), D(14), D(10));
            detail.Dock = DockStyle.Fill;
            detail.Multiline = true;
            detail.ReadOnly = true;
            detail.BorderStyle = BorderStyle.None;
            detail.BackColor = Stil.Nebel;
            detail.ForeColor = Stil.Tinte;
            detail.Font = Stil.Schrift(9.5f);
            detail.TabStop = false;
            detail.AccessibleName = Sprache.T("Einzelheiten zum gewählten Schritt");
            detail.HandleCreated += (o, a) => SendMessage(detail.Handle, 0x00CB, (IntPtr)1, new[] { 52 });
            detailRahmen.Controls.Add(detail);

            seite.Controls.Add(liste);
            seite.Controls.Add(leer);
            seite.Controls.Add(detailRahmen);
            seite.Controls.Add(filterzeile);
            seite.Controls.Add(streifen);
            seite.Controls.Add(frage);
            ZeigeEinzelheiten();
        }

        void BaueVerbinden()
        {
            var seite = seiten[1] = new Panel { BackColor = Stil.Papier, AutoScroll = true };
            befehl.ReadOnly = true;
            befehl.Font = Stil.Fest(10f);
            RahmeFeld(befehl);
            befehl.BackColor = Stil.Nebel;
            befehl.ForeColor = Stil.Tinte;
            befehl.Text = "claude mcp add --scope user geisterhand -- \"" + Application.ExecutablePath + "\" mcp";
            kopieren = Knopf(Sprache.T("Befehl kopieren"), true);
            kopieren.Click += (o, a) =>
            {
                try { Clipboard.SetText(befehl.Text); kopieren.Text = Sprache.T("Kopiert"); }
                catch { kopieren.Text = Sprache.T("Nicht geklappt"); }
                var t = new System.Windows.Forms.Timer { Interval = 2200 };
                t.Tick += (o2, a2) => { t.Stop(); t.Dispose(); kopieren.Text = Sprache.T("Befehl kopieren"); };
                t.Start();
            };
            pruefen = Knopf(Sprache.T("Jetzt prüfen"), false);
            pruefen.Click += (o, a) => Pruefe();
            befehl.AccessibleName = Sprache.T("Befehl für Claude Code");
            seite.AccessibleName = Sprache.T("Claude mit Geisterhand verbinden. 1: Befehl kopieren. 2: Im Terminal einfügen und Eingabetaste drücken. 3: Claude neu starten und einen Auftrag geben.");
            seite.Controls.Add(befehl);
            seite.Controls.Add(kopieren);
            seite.Controls.Add(pruefen);
            seite.Paint += (o, a) => { Zeichner.Fein(a.Graphics); LegeVerbinden(a.Graphics, true); };
            seite.Resize += (o, a) => OrdneVerbinden();
            seite.Scroll += (o, a) => seite.Invalidate();
            seite.MouseWheel += (o, a) => seite.Invalidate();
        }

        void OrdneVerbinden()
        {
            var seite = seiten[1];
            if (!seite.IsHandleCreated || seite.Width < 50) return;
            using (var g = seite.CreateGraphics())
            {
                float hoehe = LegeVerbinden(g, false);
                seite.AutoScrollMinSize = new Size(0, (int)hoehe);
            }
            seite.Invalidate();
        }

        void Nummer(Graphics g, int n, float x, float y)
        {
            float d = D(30);
            using (var b = new SolidBrush(Stil.GeistHell)) g.FillEllipse(b, x, y - D(4), d, d);
            Font f = Stil.Titel(14f);
            string t = n.ToString();
            SizeF m = g.MeasureString(t, f);
            using (var b = new SolidBrush(Stil.Geist)) g.DrawString(t, f, b, x + (d - m.Width) / 2f, y - D(4) + (d - m.Height) / 2f + 1);
        }

        /// <summary>Seite „Verbinden“: malt die Texte (malen) oder setzt die Bedienelemente an ihren Platz. Gibt die Gesamthöhe zurück.</summary>
        float LegeVerbinden(Graphics g, bool malen)
        {
            var seite = seiten[1];
            float schub = seite.AutoScrollPosition.Y;
            float x = D(28), y = D(26) + schub;
            float breite = Math.Min(seite.ClientSize.Width - x - D(28), D(740));
            Font titel = Stil.Schrift(11.5f, true), text = Stil.Schrift(10.5f);

            y += Zeichner.Absatz(g, Sprache.T("Claude mit Geisterhand verbinden"), Stil.Titel(17f), Stil.Tinte, x, y, breite, malen) + D(4);
            y += Zeichner.Absatz(g, Sprache.T("Das machst du ein einziges Mal. Danach kann Claude deine Programme bedienen, und du siehst im Verlauf jeden Schritt."), text, Stil.Blass, x, y, breite, malen) + D(24);

            float ex = x + D(46), eb = breite - D(46);

            if (malen) Nummer(g, 1, x, y);
            y += Zeichner.Absatz(g, Sprache.T("Befehl kopieren"), titel, Stil.Tinte, ex, y, eb, malen) + D(3);
            y += Zeichner.Absatz(g, Sprache.T("Der Befehl sagt Claude Code, wo Geisterhand auf deinem PC liegt."), text, Stil.Tinte, ex, y, eb, malen) + D(9);
            if (!malen)
            {
                kopieren.SetBounds((int)(ex + eb) - D(164), (int)y, D(164), D(34));
                LegeFeld(befehl, (int)ex, (int)y, (int)eb - D(172), D(34));
            }
            else MaleFeld(g, befehl);
            y += D(34) + D(26);

            if (malen) Nummer(g, 2, x, y);
            y += Zeichner.Absatz(g, Sprache.T("Im Terminal einfügen"), titel, Stil.Tinte, ex, y, eb, malen) + D(3);
            y += Zeichner.Absatz(g, Sprache.T("Drücke die Windows-Taste, tippe „Terminal“ und öffne es. Füge den Befehl mit Strg + V ein und drücke die Eingabetaste."), text, Stil.Tinte, ex, y, eb, malen) + D(26);

            if (malen) Nummer(g, 3, x, y);
            y += Zeichner.Absatz(g, Sprache.T("Claude neu starten und einen Auftrag geben"), titel, Stil.Tinte, ex, y, eb, malen) + D(3);
            y += Zeichner.Absatz(g, Sprache.T("Zum Beispiel: „Lies mit Geisterhand vor, welche Fenster gerade offen sind.“ Was Claude dabei tut, erscheint sofort im Verlauf."), text, Stil.Tinte, ex, y, eb, malen) + D(28);

            if (malen) using (var p = new Pen(Stil.Linie)) g.DrawLine(p, x, y, x + breite, y);
            y += D(22);
            y += Zeichner.Absatz(g, Sprache.T("Sieht Geisterhand deine Fenster?"), titel, Stil.Tinte, x, y, breite, malen) + D(3);
            y += Zeichner.Absatz(g, Sprache.T("Ein kurzer Test ohne KI. Er verändert nichts."), text, Stil.Blass, x, y, breite, malen) + D(10);
            if (!malen) pruefen.SetBounds((int)x, (int)y, D(140), D(34));
            float hoch = D(34);
            if (pruefText.Length > 0)
                hoch = Math.Max(hoch, Zeichner.Absatz(g, pruefText, text, pruefOk ? Stil.Bereit : Stil.Halt, x + D(158), y + D(6), breite - D(158), malen) + D(8));
            y += hoch + D(28);
            return y - schub;
        }

        void Pruefe()
        {
            try
            {
                var f = Win.Liste();
                var namen = f.Select(w => Eintrag.SchoenerName(w.Prozess, w.Titel)).Where(n => n.Length > 0 && n != "Geisterhand").Distinct().Take(3).ToList();
                if (f.Count == 0) { pruefOk = false; pruefText = Sprache.T("Geisterhand findet gerade kein einziges Fenster. Öffne ein Programm und prüfe noch einmal."); }
                else
                {
                    string bsp = namen.Count == 0 ? "" : Sprache.T(", zum Beispiel ") + (namen.Count == 1 ? namen[0] : string.Join(", ", namen.Take(namen.Count - 1)) + Sprache.T(" und ") + namen[namen.Count - 1]);
                    pruefOk = true;
                    pruefText = Sprache.T("Ja. Geisterhand sieht gerade ") + f.Count + (Sprache.Englisch ? "" : " Fenster") + bsp + ".";
                }
            }
            catch (Exception ex) { pruefOk = false; pruefText = Sprache.T("Der Test ist gescheitert: ") + ex.Message; }
            pruefen.AccessibleDescription = pruefText;
            OrdneVerbinden();
        }

        void BaueHilfe()
        {
            var seite = seiten[2] = new Panel { BackColor = Stil.Papier, Padding = new Padding(D(28), D(22), D(6), D(6)) };
            hilfe.Dock = DockStyle.Fill;
            hilfe.ReadOnly = true;
            hilfe.BorderStyle = BorderStyle.None;
            hilfe.BackColor = Stil.Papier;
            hilfe.ForeColor = Stil.Tinte;
            hilfe.DetectUrls = false;
            hilfe.ScrollBars = RichTextBoxScrollBars.Vertical;
            hilfe.RightMargin = D(700);
            seite.Controls.Add(hilfe);
        }

        bool hilfeVoll;

        void FuelleHilfe()
        {
            if (hilfeVoll) return;
            hilfeVoll = true;
            hilfe.Font = Stil.Schrift(10.5f);
            hilfe.Clear();
            hilfe.AppendText(Sprache.T("Fragen und Antworten\n\n"));
            hilfe.Select(0, 20);
            hilfe.SelectionFont = Stil.Titel(17f);
            hilfe.SelectionColor = Stil.Tinte;

            Frage(Sprache.T("Was macht Geisterhand?"),
                Sprache.T("Geisterhand lässt eine KI wie Claude deine Windows-Programme bedienen: Fenster lesen, Knöpfe drücken, Texte eintragen, Programme starten. ") +
                Sprache.T("Deine Maus und deine Tastatur bleiben dabei frei. Du kannst nebenher weiterarbeiten oder spielen."));
            Frage(Sprache.T("Von wem ist Geisterhand?"),
                Sprache.T("Geisterhand ist von Boschkoo. Der Code steht offen auf GitHub: github.com/Boschkoo/geisterhand. Du darfst ihn benutzen, verändern und weitergeben, solange der Vermerk auf Boschkoo dabeibleibt (MIT-Lizenz)."));
            Frage(Sprache.T("Wie halte ich die KI sofort an?"),
                Sprache.T("Mit dem Knopf „Anhalten“ oben oder mit Strg + Alt + Pause. Solange angehalten ist, kann die KI nichts lesen und nichts bedienen. ") +
                Sprache.T("Mit „Freigeben“ geht es weiter. Die Tastenkombination wirkt, solange dieses Fenster geöffnet ist. Minimiert reicht."));
            Frage(Sprache.T("Woran sehe ich, was die KI getan hat?"),
                Sprache.T("Im Verlauf steht jeder Schritt mit Uhrzeit und Programm. Ein Ring bedeutet: Die KI hat nur etwas angesehen. Ein gefüllter Punkt: Sie hat etwas bedient. ") +
                Sprache.T("Ein rotes Kreuz: Der Schritt hat nicht geklappt. Ein Fragezeichen: Es ist offen, ob der Schritt angekommen ist. ") +
                Sprache.T("Die KI soll ihn dann nicht wiederholen, sondern erst nachsehen. Ein Klick auf einen Schritt zeigt unten die Einzelheiten."));
            Frage(Sprache.T("Was liest die KI, und was nicht?"),
                Sprache.T("Sie liest Fenster als Text: Knöpfe, Felder, Beschriftungen und Inhalte. Passwortfelder werden weder gelesen noch ausgefüllt. ") +
                Sprache.T("Was die KI eintippt, steht im Verlauf nur als Länge, nie als Text."));
            Frage(Sprache.T("Wie halte ich die KI von einem Programm fern?"),
                Sprache.T("Trag es unter „Sperrliste“ ein, zum Beispiel WhatsApp. Die KI kann es dann weder lesen noch bedienen noch fotografieren. Ist die Liste leer, kommt sie überall heran."));
            Frage(Sprache.T("Was kann Geisterhand nicht bedienen?"),
                Sprache.T("Spiele und Programme, die nur auf die echte Maus reagieren. Programme, die als Administrator laufen, sind nur erreichbar, ") +
                Sprache.T("solange du unter „Rechte“ den Admin-Modus eingeschaltet hast."));
            Frage(Sprache.T("Was ist der versteckte Bildschirm?"),
                Sprache.T("Ein zusätzlicher Bildschirm, den es nur in diesem Programm gibt. Dort öffnet die KI Programme und arbeitet. ") +
                Sprache.T("Auf deinen echten Bildschirmen erscheint davon nichts, und nichts kann dir dort Maus, Tastatur oder Fokus nehmen. ") +
                Sprache.T("Auf der Seite Bildschirm siehst du live, was dort passiert. Der Edge dort ist von deinem eigenen Edge getrennt."));
            Frage(Sprache.T("Wie melde ich mich dort bei einer Website an?"),
                Sprache.T("Trag auf der Seite Bildschirm die Adresse ein und klick auf „Anmelden …“. Geisterhand öffnet den Edge des versteckten Bildschirms dann einmal sichtbar bei dir. ") +
                Sprache.T("Du meldest dich selbst an und schließt das Fenster wieder. Ab dann ist auch die KI dort angemeldet. ") +
                Sprache.T("Dein Passwort sieht Geisterhand dabei nicht, und die KI füllt nie Passwortfelder aus."));
            Frage(Sprache.T("Stört mich die KI beim Spielen oder im Vollbild?"),
                Sprache.T("Normalerweise nicht: Sie arbeitet im Hintergrund weiter, und drängt sich ein Programm nach vorn, bekommst du dein Fenster sofort zurück. ") +
                Sprache.T("Willst du ganz sicher Ruhe, schalte unter „Einstellungen“ ein, dass die KI im Vollbild stillhält. ") +
                Sprache.T("Was sie dann nicht tun darf, steht im Verlauf als aufgeschoben (zwei Balken)."));
            Frage(Sprache.T("Warum springt manchmal kurz ein Fenster nach vorn?"),
                Sprache.T("Einige Programme holen sich selbst nach vorn, wenn in ihnen ein Menü aufgeht. Geisterhand gibt dir das Fenster, in dem du gerade warst, sofort zurück."));
            Frage(Sprache.T("Muss dieses Fenster offen bleiben?"),
                Sprache.T("Nein. Die KI erreicht Geisterhand auch ohne dieses Fenster. Du brauchst es, um den Verlauf zu sehen und um mit Strg + Alt + Pause anzuhalten."));
            Frage(Sprache.T("Wird etwas ins Internet gesendet?"),
                Sprache.T("Verlauf und Fehlerberichte liegen nur auf deinem PC, im Ordner ") + Program.Ordner + ". " +
                Sprache.T("Fehlerberichte werden nur gesendet, wenn du dem zugestimmt hast, und sie enthalten nie Texte, Namen oder Titel aus deinen Fenstern."));
            Frage(Sprache.T("Etwas klappt nicht?"),
                Sprache.T("Unter „Fehler melden“ erstellst du mit einem Klick einen Bericht mit allen Technik-Angaben."));
            hilfe.Select(0, 0);
            hilfe.ScrollToCaret();
        }

        void Frage(string frageText, string antwort)
        {
            int ab = hilfe.TextLength;
            hilfe.AppendText(frageText + "\n");
            hilfe.Select(ab, frageText.Length);
            hilfe.SelectionFont = Stil.Schrift(11.5f, true);
            hilfe.SelectionColor = Stil.Tinte;
            ab = hilfe.TextLength;
            hilfe.AppendText(antwort + "\n\n");
            hilfe.Select(ab, antwort.Length + 2);
            hilfe.SelectionFont = Stil.Schrift(10.5f);
            hilfe.SelectionColor = Color.FromArgb(0x3A, 0x43, 0x55);
        }

        // ------------------------------------------------------------ Seite Sperrliste

        readonly TextBox sperrfeld = new TextBox();
        Button sperreSpeichern;
        string sperrMeldung = "";

        void BaueSperrliste()
        {
            var seite = seiten[5] = new Panel { BackColor = Stil.Papier, AutoScroll = true };
            sperrfeld.Multiline = true;
            sperrfeld.AcceptsReturn = true;
            sperrfeld.ScrollBars = ScrollBars.Vertical;
            sperrfeld.Font = Stil.Schrift(11f);
            sperrfeld.AccessibleName = Sprache.T("Gesperrte Programme, eines je Zeile");
            sperrfeld.Text = string.Join("\r\n", Sperre.Liste);
            RahmeFeld(sperrfeld);
            sperreSpeichern = Knopf(Sprache.T("Speichern"), true);
            sperreSpeichern.Click += (o, a) =>
            {
                Sperre.Setze(sperrfeld.Text);
                var l = Sperre.Liste;
                // Nachsehen, ob es wirklich auf der Platte steht: „Gespeichert“ darf hier nie falsch sein.
                string platte;
                if (!Einstellung.HoleSicher("gesperrt", out platte) || !Sperre.Zerlege(platte).SequenceEqual(l)) { SpeicherFehler(); return; }
                sperrfeld.Text = string.Join("\r\n", l);
                sperrMeldung = l.Length == 0 ? Sprache.T("Gespeichert. Es ist nichts gesperrt.") : l.Length == 1 ? Sprache.T("Gespeichert. 1 Eintrag ist gesperrt.") : Sprache.T("Gespeichert. ") + l.Length + Sprache.T(" Einträge sind gesperrt.");
                sperreSpeichern.AccessibleDescription = sperrMeldung;
                Program.Log("Nutzer hat die Sperrliste geändert: " + l.Length + " Einträge");
                seite.Invalidate();
            };
            sperrfeld.TextChanged += (o, a) => { if (sperrMeldung.Length > 0) { sperrMeldung = ""; seite.Invalidate(); } };
            seite.Controls.Add(sperrfeld);
            seite.Controls.Add(sperreSpeichern);
            seite.Resize += (o, a) => OrdneSperrliste();
            seite.Paint += (o, a) => { Zeichner.Fein(a.Graphics); LegeSperrliste(a.Graphics, true); };
            seite.Scroll += (o, a) => seite.Invalidate();
            seite.MouseWheel += (o, a) => seite.Invalidate();
        }

        void OrdneSperrliste()
        {
            var seite = seiten[5];
            if (!seite.IsHandleCreated || seite.Width < 50) return;
            using (var g = seite.CreateGraphics()) seite.AutoScrollMinSize = new Size(0, (int)LegeSperrliste(g, false));
            seite.Invalidate();
        }

        float LegeSperrliste(Graphics g, bool malen)
        {
            var seite = seiten[5];
            float schub = seite.AutoScrollPosition.Y;
            float x = D(28), y = D(26) + schub, breite = Math.Min(seite.ClientSize.Width - 2 * x, D(780));
            y += Zeichner.Absatz(g, Sprache.T("Sperrliste"), Stil.Titel(17f), Stil.Tinte, x, y, breite, malen) + D(4);
            y += Zeichner.Absatz(g, Sprache.T("An diese Programme kommt die KI nicht heran: Sie kann sie nicht lesen, nicht bedienen und kein Bild davon machen. Schreib in jede Zeile einen Namen, ") +
                                    Sprache.T("zum Beispiel WhatsApp. Er gilt für das Programm und für Browser-Fenster, in deren Titel er steht."), Stil.Schrift(10.5f), Stil.Blass, x, y, breite, malen) + D(14);
            if (!malen) LegeFeld(sperrfeld, (int)x, (int)y, (int)breite, D(190)); else MaleFeld(g, sperrfeld);
            y += D(190) + D(14);
            if (!malen) sperreSpeichern.SetBounds((int)x, (int)y, D(120), D(36));
            else if (sperrMeldung.Length > 0)
                using (var b = new SolidBrush(Stil.Bereit)) g.DrawString(sperrMeldung, Stil.Schrift(10.5f), b, x + D(134), y + D(8));
            y += D(36) + D(16);
            y += Zeichner.Absatz(g, Sprache.T("Leer heißt: nichts ist gesperrt. Sobald etwas eingetragen ist, kann die KI auch dieses Fenster nicht mehr bedienen, sonst könnte sie die Liste selbst ändern. ") +
                               Sprache.T("Die Liste ist ein Schutz gegen Versehen, keine vollständige Abschottung."), Stil.Schrift(9.5f), Stil.Blass, x, y, breite, malen) + D(24);
            return y - schub;
        }

        // ------------------------------------------------------------ Seite Rechte

        Button adminKnopf, leeren;
        string leerenMeldung = "";
        volatile int adminNoch = -1;
        volatile bool adminAn;
        bool adminFragt;
        string adminMeldung = "";

        void BaueRechte()
        {
            var seite = seiten[6] = new Panel { BackColor = Stil.Papier, AutoScroll = true };
            seite.AccessibleName = Sprache.T("Rechte. Hier schaltest du den Admin-Modus und löschst gespeicherte Anmeldungen.");
            adminKnopf = Knopf(Sprache.T("Einschalten"), true);
            adminKnopf.Enabled = !zweit;
            adminKnopf.Click += (o, a) => SchalteAdmin();
            seite.Controls.Add(adminKnopf);
            leeren = Knopf(Sprache.T("Löschen …"), false);
            leeren.AccessibleName = Sprache.T("Gespeicherte Anmeldungen löschen");
            leeren.Enabled = !zweit;
            leeren.Click += (o, a) => LeereEdge();
            seite.Controls.Add(leeren);
            seite.Resize += (o, a) => OrdneRechte();
            seite.Paint += (o, a) => { Zeichner.Fein(a.Graphics); LegeRechte(a.Graphics, true); };
            seite.Scroll += (o, a) => seite.Invalidate();
            seite.MouseWheel += (o, a) => seite.Invalidate();
        }

        int adminPrueft;

        /// <summary>Ist der Admin-Modus an? Zwischen zwei Aufträgen ist seine Leitung kurz weg: „aus“ gilt erst, wenn sie eine Weile fehlt.</summary>
        static bool AdminLaeuft()
        {
            for (int i = 0; i < 8; i++)
            {
                if (Admin.An) return true;
                Thread.Sleep(80);
            }
            return false;
        }

        void PruefeAdmin()
        {
            if (Interlocked.Exchange(ref adminPrueft, 1) == 1) return;      // die vorige Prüfung läuft noch
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    // Nur wenn er eben noch an war, lohnt das genaue Hinsehen.
                    bool an = adminAn ? AdminLaeuft() : Admin.An;
                    int noch = an ? Admin.NochMinuten : -1;
                    if (an == adminAn && noch == adminNoch) return;
                    bool gewechselt = an != adminAn;
                    adminAn = an;
                    adminNoch = noch;
                    BeginInvoke((Action)(() => { if (gewechselt && !adminFragt) adminMeldung = ""; OrdneRechte(); ZeigeZustand(); }));
                }
                catch { }
                finally { Interlocked.Exchange(ref adminPrueft, 0); }
            });
        }

        void SchalteAdmin()
        {
            if (adminFragt) return;
            bool aus = adminAn;
            adminFragt = true;
            adminMeldung = aus ? Sprache.T("Wird ausgeschaltet …") : Sprache.T("Warte auf Windows …");
            OrdneRechte();
            // Die Windows-Abfrage wartet auf den Nutzer: nicht auf dem Fenster-Faden, sonst friert Geisterhand so lange ein.
            var t = new Thread(() =>
            {
                string m = "";
                bool an = aus;
                try
                {
                    // Der Knopf bleibt gesperrt, bis der neue Stand wirklich gilt. Sonst startet ein zweiter Klick einen zweiten Admin-Prozess,
                    // und der liefe nach dem Ausschalten weiter.
                    if (aus)
                    {
                        try { Admin.Ausschalten(); }
                        catch (TimeoutException) { if (AdminLaeuft()) m = Sprache.T("Noch an: Die KI arbeitet dort gerade. Versuch es gleich noch einmal."); }
                        if (m.Length == 0)
                        {
                            for (int i = 0; i < 20 && Admin.An; i++) Thread.Sleep(100);
                            if (AdminLaeuft()) m = Sprache.T("Der Admin-Modus ist noch an. Versuch es gleich noch einmal.");
                        }
                        an = m.Length > 0;
                    }
                    else
                    {
                        if (!Admin.An)
                        {
                            Admin.Einschalten();
                            for (int i = 0; i < 100 && !Admin.An; i++) Thread.Sleep(100);
                        }
                        an = AdminLaeuft();
                        if (!an) m = Sprache.T("Der Admin-Modus ist nicht angesprungen. Versuch es noch einmal.");
                    }
                }
                catch (System.ComponentModel.Win32Exception ex) { an = false; m = ex.NativeErrorCode == 1223 ? Sprache.T("Nicht eingeschaltet: Die Windows-Abfrage wurde abgelehnt.") : ex.Message; }
                catch (Exception ex) { an = AdminLaeuft(); m = aus && !an ? "" : ex.Message; }
                int noch = an ? Admin.NochMinuten : -1;
                try { BeginInvoke((Action)(() => { adminFragt = false; adminAn = an; adminNoch = noch; adminMeldung = m; OrdneRechte(); ZeigeZustand(); })); } catch { }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
        }

        /// <summary>
        /// Ordner, die ein früheres Löschen nicht ganz geschafft hat (Schirm.LeereEdge benennt erst um). Darin können noch Anmeldungen liegen:
        /// Solange es sie gibt, darf hier nicht „nichts gespeichert“ stehen.
        /// </summary>
        static string[] EdgeReste()
        {
            try { return Directory.GetDirectories(Program.Ordner, Path.GetFileName(Schirm.EdgeOrdner) + "_weg_*"); } catch { return new string[0]; }
        }

        static bool AnmeldungenDa { get { return Schirm.HatEdgeDaten || EdgeReste().Length > 0; } }

        void LeereEdge()
        {
            if (!AnmeldungenDa) { leerenMeldung = Sprache.T("Es ist nichts gespeichert."); OrdneRechte(); return; }
            if (MessageBox.Show(this, Sprache.T("Alle Anmeldungen und Browserdaten von Geisterhand löschen?\n\nDer versteckte Bildschirm wird dafür geschlossen. Das lässt sich nicht rückgängig machen."), "Geisterhand",
                                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            leeren.Enabled = false;
            leerenMeldung = Sprache.T("Wird gelöscht …");
            OrdneRechte();
            System.Threading.Tasks.Task.Run(() =>
            {
                string m;
                try
                {
                    // Vorher fragen, nicht erst nach dem Schließen: Sonst wäre der versteckte Bildschirm umsonst geleert.
                    if (Schirm.EdgeSichtbar()) throw new Exception(Sprache.T("Der Edge zum Anmelden ist noch bei dir offen. Schließ ihn und versuch es noch einmal."));
                    m = Schirm.LeereEdge();
                    foreach (var rest in EdgeReste())
                    {
                        Directory.Delete(rest, true);
                        m = Sprache.T("Alle Anmeldungen und Browserdaten von Geisterhand sind gelöscht.");
                    }
                    Program.Log("Nutzer hat die Browserdaten von Geisterhand gelöscht");
                }
                catch (Exception ex) { m = ex.Message; }
                try { BeginInvoke((Action)(() => { leeren.Enabled = !zweit; leerenMeldung = m; OrdneRechte(); })); } catch { }
            });
        }

        string AdminStand()
        {
            return adminMeldung.Length > 0 ? adminMeldung : adminAn ? Sprache.T("Admin-Modus ist an") + (adminNoch > 0 ? Sprache.T(" · noch ") + adminNoch + " min" : "") : Sprache.T("Admin-Modus ist aus");
        }

        string leerenStand = "";

        void OrdneRechte()
        {
            var seite = seiten[6];
            adminKnopf.Text = adminAn ? Sprache.T("Ausschalten") : Sprache.T("Einschalten");
            adminKnopf.AccessibleName = adminAn ? Sprache.T("Admin-Modus ausschalten") : Sprache.T("Admin-Modus einschalten");
            adminKnopf.AccessibleDescription = AdminStand();
            adminKnopf.Enabled = !zweit && !adminFragt;
            leerenStand = leerenMeldung.Length > 0 ? leerenMeldung : AnmeldungenDa ? Sprache.T("Es sind Browserdaten gespeichert.") : Sprache.T("Es ist nichts gespeichert.");
            leeren.AccessibleDescription = leerenStand;
            if (!seite.IsHandleCreated || seite.Width < 50) return;
            using (var g = seite.CreateGraphics()) seite.AutoScrollMinSize = new Size(0, (int)LegeRechte(g, false));
            seite.Invalidate();
        }

        float LegeRechte(Graphics g, bool malen)
        {
            var seite = seiten[6];
            float schub = seite.AutoScrollPosition.Y;
            float x = D(28), y = D(26) + schub, breite = Math.Min(seite.ClientSize.Width - 2 * x, D(780));
            y += Zeichner.Absatz(g, Sprache.T("Admin-Modus"), Stil.Titel(17f), Stil.Tinte, x, y, breite, malen) + D(4);
            y += Zeichner.Absatz(g, Sprache.T("Manche Programme laufen mit Admin-Rechten, zum Beispiel viele Installationen und System-Werkzeuge. Windows lässt die KI dort nur heran, wenn du es hier einschaltest. ") +
                                    Sprache.T("Windows fragt dich dann einmal um Erlaubnis."), Stil.Schrift(10.5f), Stil.Blass, x, y, breite, malen) + D(12);
            y += Zeichner.Absatz(g, Sprache.T("Vorsicht: Solange der Admin-Modus an ist, kann die KI auch wichtige Einstellungen deines PCs ändern. Er geht nach einer Stunde von selbst aus, und sofort, wenn du Geisterhand schließt."), Stil.Schrift(10.5f), Stil.Tinte, x, y, breite, malen) + D(16);
            if (!malen) adminKnopf.SetBounds((int)x, (int)y, D(136), D(36));
            y += Math.Max(D(36), D(8) + Zeichner.Absatz(g, AdminStand(), Stil.Schrift(10.5f), adminAn ? Stil.Halt : Stil.Blass, x + D(150), y + D(8), breite - D(150), malen)) + D(18);
            y += Zeichner.Absatz(g, Sprache.T("Diesen Knopf kannst nur du drücken. Die KI kommt über Geisterhand nicht an dieses Fenster."), Stil.Schrift(9.5f), Stil.Blass, x, y, breite, malen) + D(30);

            y += Zeichner.Absatz(g, Sprache.T("Gespeicherte Anmeldungen"), Stil.Titel(17f), Stil.Tinte, x, y, breite, malen) + D(4);
            y += Zeichner.Absatz(g, Sprache.T("Der versteckte Bildschirm hat einen eigenen Edge. Wo du dich dort angemeldet hast, bleibt auch die KI angemeldet. Hier löschst du das alles auf einmal. Dein eigener Edge bleibt, wie er ist."), Stil.Schrift(10.5f), Stil.Blass, x, y, breite, malen) + D(12);
            if (!malen) leeren.SetBounds((int)x, (int)y, D(136), D(36));
            y += Math.Max(D(36), D(8) + Zeichner.Absatz(g, leerenStand, Stil.Schrift(10.5f), Stil.Blass, x + D(150), y + D(8), breite - D(150), malen)) + D(24);
            return y - schub;
        }

        // ------------------------------------------------------------ Seite Einstellungen

        Button ortAendern, spracheWechseln;
        readonly CheckBox stillhalten = new CheckBox(), mitWindows = new CheckBox();

        void BaueEinstellungen()
        {
            var seite = seiten[7] = new Panel { BackColor = Stil.Papier, AutoScroll = true };
            seite.AccessibleName = Sprache.T("Einstellungen");
            ortAendern = Knopf(Sprache.T("Ändern …"), false);
            ortAendern.AccessibleName = Sprache.T("Ändern, wo die KI arbeitet");
            ortAendern.Click += (o, a) => WaehleMonitor();
            stillhalten.Text = Sprache.T("Stillhalten, solange ich im Vollbild bin");
            mitWindows.Text = Sprache.T("Geisterhand mit Windows starten");
            mitWindows.Enabled = !zweit;
            senden.Text = Sprache.T("Fehlerberichte senden, um Geisterhand zu verbessern");
            foreach (var k in new[] { stillhalten, mitWindows, senden }) { k.AutoSize = true; k.Font = Stil.Schrift(10.5f); k.Cursor = Cursors.Hand; }
            stillhalten.AccessibleDescription = StillText;
            mitWindows.AccessibleDescription = StartText;
            senden.AccessibleDescription = SendenText;
            // Click statt CheckedChanged: So speichert nur, was der Nutzer selbst umstellt, nicht das Einlesen beim Öffnen der Seite.
            stillhalten.Click += (o, a) =>
            {
                if (Einstellung.Setze("vollbildschutz", stillhalten.Checked ? "an" : null)) ZeigeZustand();
                else { SpeicherFehler(); LiesEinstellungen(); }
            };
            mitWindows.Click += (o, a) =>
            {
                try { Autostart.Setze(mitWindows.Checked); }
                catch (Exception ex) { MessageBox.Show(this, Sprache.T("Windows hat das nicht zugelassen: ") + ex.Message, "Geisterhand"); }
                LiesEinstellungen();
            };
            senden.Click += (o, a) =>
            {
                if (Einstellung.Setze("berichte_senden", senden.Checked ? "ja" : "nein")) frage.Visible = false;
                else { SpeicherFehler(); LiesEinstellungen(); }
            };
            // Steht absichtlich in der anderen Sprache da: Wer sie sucht, versteht die eingestellte vielleicht nicht.
            spracheWechseln = Knopf(Sprache.Englisch ? "Auf Deutsch umstellen" : "Switch to English", false);
            spracheWechseln.Click += (o, a) => BeginInvoke(new Action(() => WechsleSprache(!Sprache.Englisch)));
            foreach (Control c in new Control[] { ortAendern, stillhalten, mitWindows, senden, spracheWechseln }) seite.Controls.Add(c);
            seite.Resize += (o, a) => OrdneEinstellungen();
            seite.Paint += (o, a) => { Zeichner.Fein(a.Graphics); LegeEinstellungen(a.Graphics, true); };
            seite.Scroll += (o, a) => seite.Invalidate();
            seite.MouseWheel += (o, a) => seite.Invalidate();
            if (!zweit) Autostart.Nachziehen();
            LiesEinstellungen();
        }

        static string StillText { get { return Sprache.T("Während du spielst, einen Film schaust oder etwas vorführst, öffnet die KI dann nichts bei dir. Auf dem versteckten Bildschirm arbeitet sie weiter."); } }
        static string StartText { get { return Sprache.T("Das Fenster liegt nach dem Anmelden in der Taskleiste. So geht Strg + Alt + Pause immer. Die KI kommt auch ohne das aus."); } }
        static string SendenText { get { return Sprache.T("Der automatische Versand kommt mit einer späteren Version. Deine Antwort ist gespeichert und gilt ab dann. Bis dahin bleiben alle Berichte auf deinem PC."); } }

        /// <summary>Holt den wirklichen Stand. Er kann sich außerhalb geändert haben, zum Beispiel der Autostart im Task-Manager.</summary>
        void LiesEinstellungen()
        {
            stillhalten.Checked = Win.SchutzAn;
            mitWindows.Checked = Autostart.An;
            senden.Checked = Einstellung.BerichteSenden == "ja";
        }

        void SpeicherFehler()
        {
            MessageBox.Show(this, Sprache.T("Das ließ sich nicht speichern. Versuch es bitte noch einmal."), "Geisterhand", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        string ortStand = "";

        void OrdneEinstellungen()
        {
            var seite = seiten[7];
            if (!seite.IsHandleCreated || seite.Width < 50) return;
            ortStand = Monitore.Stand();
            ortAendern.AccessibleDescription = ortStand;
            using (var g = seite.CreateGraphics()) seite.AutoScrollMinSize = new Size(0, (int)LegeEinstellungen(g, false));
            seite.Invalidate();
        }

        float LegeEinstellungen(Graphics g, bool malen)
        {
            var seite = seiten[7];
            float schub = seite.AutoScrollPosition.Y;
            float x = D(28), y = D(26) + schub, breite = Math.Min(seite.ClientSize.Width - 2 * x, D(780));
            Font titel = Stil.Schrift(11.5f, true), text = Stil.Schrift(10.5f), klein = Stil.Schrift(9.5f);

            y += Zeichner.Absatz(g, Sprache.T("Einstellungen"), Stil.Titel(17f), Stil.Tinte, x, y, breite, malen) + D(16);

            y += Zeichner.Absatz(g, Sprache.T("Wo die KI arbeitet"), titel, Stil.Tinte, x, y, breite, malen) + D(3);
            y += Zeichner.Absatz(g, ortStand, text, Stil.Tinte, x, y, breite, malen) + D(8);
            if (!malen) ortAendern.SetBounds((int)x, (int)y, D(136), D(34));
            y += D(34) + D(6);
            y += Zeichner.Absatz(g, Sprache.T("Eine KI, die schon läuft, richtet sich erst nach ihrem Neustart ganz danach."), klein, Stil.Blass, x, y, breite, malen) + D(22);

            y = LegeHaken(g, stillhalten, StillText, x, y, breite, malen);
            y = LegeHaken(g, mitWindows, StartText, x, y, breite, malen);
            y = LegeHaken(g, senden, SendenText, x, y, breite, malen);

            y += Zeichner.Absatz(g, Sprache.T("Sprache"), titel, Stil.Tinte, x, y, breite, malen) + D(8);
            if (!malen) spracheWechseln.SetBounds((int)x, (int)y, D(190), D(34));
            y += D(34) + D(28);
            return y - schub;
        }

        /// <summary>Ein Kästchen mit Erklärung darunter. Gibt zurück, wo es weitergeht.</summary>
        float LegeHaken(Graphics g, CheckBox k, string erklaerung, float x, float y, float breite, bool malen)
        {
            if (!malen) k.Location = new Point((int)x, (int)y);
            y += k.Height + D(2);
            return y + Zeichner.Absatz(g, erklaerung, Stil.Schrift(9.5f), Stil.Blass, x + D(20), y, breite - D(20), malen) + D(20);
        }

        void BaueMelden()
        {
            var seite = seiten[3] = new Panel { BackColor = Stil.Papier, AutoScroll = true };
            notiz.Multiline = true;
            RahmeFeld(notiz);
            notiz.Font = Stil.Schrift(10.5f);
            notiz.ScrollBars = ScrollBars.Vertical;
            notiz.AcceptsReturn = true;
            erstellen = Knopf(Sprache.T("Bericht erstellen"), true);
            erstellen.Click += (o, a) => ErstelleBericht();
            vorschau.Multiline = true;
            vorschau.ReadOnly = true;
            vorschau.WordWrap = false;
            vorschau.ScrollBars = ScrollBars.Both;
            vorschau.Font = Stil.Fest(9f);
            RahmeFeld(vorschau);
            vorschau.BackColor = Stil.Nebel;
            vorschau.ForeColor = Stil.Tinte;
            vorschau.Visible = false;
            berichtKopieren = Knopf(Sprache.T("Bericht kopieren"), false);
            berichtKopieren.Visible = false;
            berichtKopieren.Click += (o, a) => { try { Clipboard.SetText(vorschau.Text); berichtKopieren.Text = Sprache.T("Kopiert"); } catch { } };
            ordnerOeffnen = Knopf(Sprache.T("Im Ordner zeigen"), false);
            ordnerOeffnen.Visible = false;
            ordnerOeffnen.Click += (o, a) => { try { if (berichtPfad != null) Process.Start("explorer.exe", "/select,\"" + berichtPfad + "\""); } catch { } };
            notiz.AccessibleName = Sprache.T("Was hattest du vor, und was ist stattdessen passiert?");
            vorschau.AccessibleName = Sprache.T("Inhalt des Fehlerberichts");
            seite.AccessibleName = Sprache.T("Fehler melden. Im Bericht stehen Programmnamen, Fehlermeldungen und Technik-Angaben, aber keine Texte, Namen oder Titel aus deinen Fenstern.");
            foreach (Control c in new Control[] { notiz, erstellen, vorschau, berichtKopieren, ordnerOeffnen }) seite.Controls.Add(c);
            seite.Paint += (o, a) => { Zeichner.Fein(a.Graphics); LegeMelden(a.Graphics, true); };
            seite.Resize += (o, a) => OrdneMelden();
            seite.Scroll += (o, a) => seite.Invalidate();
            seite.MouseWheel += (o, a) => seite.Invalidate();
        }

        void OrdneMelden()
        {
            var seite = seiten[3];
            if (!seite.IsHandleCreated || seite.Width < 50) return;
            using (var g = seite.CreateGraphics())
            {
                float hoehe = LegeMelden(g, false);
                seite.AutoScrollMinSize = new Size(0, (int)hoehe);
            }
            seite.Invalidate();
        }

        float LegeMelden(Graphics g, bool malen)
        {
            var seite = seiten[3];
            float schub = seite.AutoScrollPosition.Y;
            float x = D(28), y = D(26) + schub;
            float breite = Math.Min(seite.ClientSize.Width - x - D(28), D(780));
            Font text = Stil.Schrift(10.5f), klein = Stil.Schrift(9.5f);

            y += Zeichner.Absatz(g, Sprache.T("Etwas hat nicht geklappt?"), Stil.Titel(17f), Stil.Tinte, x, y, breite, malen) + D(4);
            y += Zeichner.Absatz(g, Sprache.T("Schreib kurz auf, was du vorhattest und was stattdessen passiert ist. Geisterhand legt die Technik-Angaben zu den letzten Schritten dazu."), text, Stil.Blass, x, y, breite, malen) + D(12);
            if (!malen) LegeFeld(notiz, (int)x, (int)y, (int)breite, D(88)); else MaleFeld(g, notiz);
            y += D(88) + D(12);
            if (!malen) erstellen.SetBounds((int)x, (int)y, D(168), D(36));
            if (berichtPfad != null)
            {
                if (!malen)
                {
                    berichtKopieren.SetBounds((int)x + D(178), (int)y, D(156), D(36));
                    ordnerOeffnen.SetBounds((int)x + D(344), (int)y, D(156), D(36));
                }
                y += D(36) + D(14);
                y += Zeichner.Absatz(g, Sprache.T("Gespeichert als ") + berichtPfad + Sprache.T(". Das steht darin:"), klein, Stil.Tinte, x, y, breite, malen) + D(6);
                if (!malen) LegeFeld(vorschau, (int)x, (int)y, (int)breite, D(210)); else MaleFeld(g, vorschau);
                y += D(210) + D(10);
            }
            else y += D(36) + D(14);
            y += Zeichner.Absatz(g, Sprache.T("Im Bericht stehen Programmnamen, Fehlermeldungen und Technik-Angaben. Texte, Namen und Titel aus deinen Fenstern stehen nicht darin."), klein, Stil.Blass, x, y, breite, malen) + D(22);

            return y - schub;
        }

        void ErstelleBericht()
        {
            try
            {
                string t = Bericht.Text(notiz.Text);
                berichtPfad = Bericht.Speichern(t);
                vorschau.Text = t.Replace("\r\n", "\n").Replace("\n", "\r\n");
                vorschau.Visible = berichtKopieren.Visible = ordnerOeffnen.Visible = true;
                berichtKopieren.Text = Sprache.T("Bericht kopieren");
                erstellen.Text = Sprache.T("Neu erstellen");
            }
            catch (Exception ex) { MessageBox.Show(this, Sprache.T("Der Bericht konnte nicht gespeichert werden: ") + ex.Message, "Geisterhand"); }
            OrdneMelden();
        }

        void Antworte(string antwort)
        {
            if (!Einstellung.Setze("berichte_senden", antwort)) { SpeicherFehler(); return; }
            frage.Visible = false;
            senden.Checked = antwort == "ja";
        }

        void ZeigeSeite(int i)
        {
            for (int j = 0; j < seiten.Length; j++) seiten[j].Visible = j == i;
            seiteJetzt = i;
            bildSichtbar = i == 4 && WindowState != FormWindowState.Minimized;
            if (i == 1) OrdneVerbinden();
            if (i == 2) FuelleHilfe();
            if (i == 3) OrdneMelden();
            if (i == 4) OrdneBildschirm();
            if (i == 5) OrdneSperrliste();
            if (i == 6) { if (leeren.Enabled) leerenMeldung = ""; OrdneRechte(); }      // „gelöscht“ von vorhin kann überholt sein
            if (i == 7) { LiesEinstellungen(); OrdneEinstellungen(); }
        }

        // ------------------------------------------------------------ Fensterlage

        /// <summary>Kleinste Fenstergröße, aber nie größer als der kleinste Bildschirm: Bei 200 % wäre das Fenster sonst höher als ein Laptop-Schirm.</summary>
        Size Mindestmass()
        {
            var s = Screen.AllScreens;
            return new Size(Math.Min(D(880), s.Min(x => x.WorkingArea.Width)), Math.Min(D(600), s.Min(x => x.WorkingArea.Height)));
        }

        /// <summary>Das Fenster ist auf einen Bildschirm mit anderer Vergrößerung gewandert: selbst gelegte Seiten neu anordnen.</summary>
        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            BeginInvoke((Action)(() =>
            {
                MinimumSize = Mindestmass();
                liste.ItemHeight = D(34);
                if (seiteJetzt >= 0) ZeigeSeite(seiteJetzt);
            }));
        }

        /// <summary>
        /// Holt der Nutzer das leise gestartete Fenster selbst hervor, ist es mit dem leisen Betrieb vorbei. Sonst ginge
        /// zum Beispiel der Edge zum Anmelden nur minimiert auf, obwohl der Nutzer gerade darauf wartet.
        /// </summary>
        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (WindowState != FormWindowState.Minimized && !zweit) Environment.SetEnvironmentVariable("GEISTERHAND_LEISE", null);
        }

        void LageHolen()
        {
            try
            {
                string s = Einstellung.Hole("fenster");
                if (s == null) return;
                var t = s.Split(',').Select(int.Parse).ToArray();
                if (t.Length != 4 || t[2] < 300 || t[3] < 200) return;
                var r = new Rectangle(t[0], t[1], Math.Max(t[2], MinimumSize.Width), Math.Max(t[3], MinimumSize.Height));
                if (!Screen.AllScreens.Any(b => b.WorkingArea.IntersectsWith(r))) return;
                var platz = Screen.FromRectangle(r).WorkingArea;
                r.Width = Math.Min(r.Width, platz.Width);
                r.Height = Math.Min(r.Height, platz.Height);
                r.X = Math.Max(platz.Left, Math.Min(r.X, platz.Right - r.Width));
                r.Y = Math.Max(platz.Top, Math.Min(r.Y, platz.Bottom - r.Height));
                StartPosition = FormStartPosition.Manual;
                Bounds = r;
            }
            catch { }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            try
            {
                var r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                if (!zweit) Einstellung.Setze("fenster", r.X + "," + r.Y + "," + r.Width + "," + r.Height);
            }
            catch { }
            zu = true;
            base.OnFormClosing(e);
        }

        /// <summary>Das Fenster zeigt sich beim Start, ohne dem Nutzer den Fokus zu nehmen, wenn es so gestartet wurde.</summary>
        protected override bool ShowWithoutActivation { get { return Environment.GetEnvironmentVariable("GEISTERHAND_LEISE") == "1"; } }

        // ------------------------------------------------------------ Stopp-Schalter

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            RegisterHotKey(Handle, 1, 0x0001 | 0x0002, 0x13);     // Strg + Alt + Pause
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            UnregisterHotKey(Handle, 1);
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == 1) Umschalten();
            base.WndProc(ref m);
        }

        void Umschalten()
        {
            if (zweit) return;                      // ein Test-Fenster darf den echten Stopp-Schalter nicht lösen
            try
            {
                if (Program.Pause) { File.Delete(Program.PauseDatei); Program.Log("=== FREIGEGEBEN vom Nutzer"); }
                else { File.WriteAllText(Program.PauseDatei, DateTime.Now.ToString("s")); Program.Log("=== ANGEHALTEN vom Nutzer"); }
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, "Geisterhand"); }
            ZeigeZustand();
        }

        void ZeigeZustand()
        {
            bool pause = Program.Pause;
            Eintrag letzter = alle.Count > 0 ? alle[alle.Count - 1] : null;
            bool arbeitet = !pause && letzter != null && (DateTime.Now - letzter.Zeit).TotalSeconds < 4;
            string voll = pause || arbeitet || !Win.SchutzAn ? null : Win.Vollbild();
            string gross, klein;
            Color farbe;
            if (pause)
            {
                gross = Sprache.T("Angehalten");
                klein = Sprache.T("Die KI kann nichts lesen und nichts bedienen, bis du wieder freigibst.");
                farbe = Stil.Halt;
            }
            else if (arbeitet)
            {
                string wo = letzter.ProgrammName();
                gross = wo.Length > 0 ? Sprache.T("Die KI arbeitet in ") + wo : Sprache.T("Die KI arbeitet");
                klein = letzter.Satz();
                farbe = Stil.Geist;
            }
            else if (voll != null)
            {
                string wo = Eintrag.SchoenerName(voll, "");
                gross = Sprache.T("Hält still, solange du im Vollbild bist");
                klein = Sprache.T("Du bist in ") + (wo.Length > 0 ? wo : voll) + Sprache.T(". Die KI darf lesen, aber nichts öffnen und kein Fenster nach vorn holen.");
                farbe = Stil.Blass;
            }
            else
            {
                gross = Sprache.T("Bereit");
                klein = Sprache.T("Die KI darf Fenster lesen und bedienen. Jeder Schritt steht im Verlauf.");
                farbe = Stil.Bereit;
            }
            if (adminAn) gross += Sprache.T(" · Admin-Modus ist an") + (adminNoch > 0 ? Sprache.T(" · noch ") + adminNoch + " min" : "");
            string neu = gross + "|" + klein + "|" + pause;
            if (neu == zustand) return;
            zustand = neu;
            kopf.Gross = gross;
            kopf.Klein = klein;
            kopf.AccessibleName = Sprache.T("Zustand: ") + gross + ". " + klein;
            kopf.Farbe = farbe;
            kopf.BackColor = farbe == Stil.Bereit ? Stil.Papier : Color.FromArgb((farbe.R + 255 * 13) / 14, (farbe.G + 255 * 13) / 14, (farbe.B + 255 * 13) / 14);
            schalter.Text = pause ? Sprache.T("Freigeben") : Sprache.T("Anhalten");
            schalter.ForeColor = pause ? Stil.Bereit : Stil.Halt;
            schalter.FlatAppearance.BorderColor = schalter.ForeColor;
            kopf.Invalidate();
        }

        // ------------------------------------------------------------ Verlauf

        void Nachlesen()
        {
            try
            {
                if (!File.Exists(Verlauf.Datei)) return;
                var neu = new List<Eintrag>();
                using (var fs = new FileStream(Verlauf.Datei, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (erstesLesen) gelesen = Math.Max(0, fs.Length - 1500000);
                    if (fs.Length < gelesen) { gelesen = 0; alle.Clear(); liste.Items.Clear(); }
                    if (fs.Length == gelesen) { erstesLesen = false; return; }
                    fs.Seek(gelesen, SeekOrigin.Begin);
                    var puffer = new byte[fs.Length - gelesen];
                    int n = fs.Read(puffer, 0, puffer.Length);
                    int ende = n > 0 ? Array.LastIndexOf(puffer, (byte)'\n', n - 1) : -1;
                    if (ende < 0) return;
                    gelesen += ende + 1;
                    foreach (var z in Encoding.UTF8.GetString(puffer, 0, ende).Split('\n'))
                    {
                        if (z.Trim().Length == 0) continue;
                        var x = Eintrag.Aus(z);
                        if (x != null) neu.Add(x);
                    }
                }
                bool alles = erstesLesen;
                erstesLesen = false;
                if (neu.Count == 0) return;
                alle.AddRange(neu);
                if (alle.Count > 6000) alle.RemoveRange(0, alle.Count - 5000);
                if (alles) FuelleListe();
                else
                {
                    var passend = neu.Where(Passt).ToList();
                    if (passend.Count > 0)
                    {
                        int oben = liste.TopIndex;
                        liste.BeginUpdate();
                        foreach (var x in passend) liste.Items.Insert(0, x);       // Neuestes steht oben
                        while (liste.Items.Count > 3000) liste.Items.RemoveAt(liste.Items.Count - 1);
                        liste.EndUpdate();
                        if (oben > 0) liste.TopIndex = oben + passend.Count;
                    }
                    ZeigeLeer();
                }
                streifen.Invalidate();
            }
            catch { }
        }

        bool Passt(Eintrag x)
        {
            return !nurFehler.Checked || !x.Ok;
        }

        void FuelleListe()
        {
            liste.BeginUpdate();
            liste.Items.Clear();
            var l = alle.Where(Passt).ToList();
            if (l.Count > 3000) l.RemoveRange(0, l.Count - 3000);
            l.Reverse();
            liste.Items.AddRange(l.Cast<object>().ToArray());
            liste.EndUpdate();
            ZeigeLeer();
            ZeigeEinzelheiten();
        }

        void ZeigeLeer()
        {
            bool nichts = liste.Items.Count == 0;
            if (leer.Visible != nichts) { leer.Visible = nichts; liste.Visible = !nichts; detailRahmen.Visible = !nichts; }
            if (nichts) leer.Invalidate();
        }

        void MaleZeile(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= liste.Items.Count) return;
            var x = (Eintrag)liste.Items[e.Index];
            var g = e.Graphics;
            Zeichner.Fein(g);
            bool gewaehlt = (e.State & DrawItemState.Selected) != 0;
            using (var b = new SolidBrush(gewaehlt ? Stil.GeistHell : Stil.Papier)) g.FillRectangle(b, e.Bounds);

            Font normal = Stil.Schrift(10f), fett = Stil.Schrift(10f, true), klein = Stil.Schrift(9.5f);
            float fh = normal.GetHeight(g);
            float y = e.Bounds.Top + (e.Bounds.Height - fh) / 2f;
            float x0 = e.Bounds.Left + D(26), rechts = e.Bounds.Right - D(22);

            using (var blass = new SolidBrush(Stil.Blass))
            using (var tinte = new SolidBrush(Stil.Tinte))
            using (var rot = new SolidBrush(Stil.Halt))
            {
                g.DrawString(x.Zeit.ToString("HH:mm:ss"), klein, blass, x0, y + 0.5f);
                float cx = x0 + D(70);
                Zeichner.Marke(g, x.Art, cx + D(6), e.Bounds.Top + e.Bounds.Height / 2f, D(6));
                cx += D(26);
                g.DrawString(x.ProgrammName(), fett, tinte, new RectangleF(cx, y, D(124), fh + 2), Zeichner.EineZeile);
                cx += D(132);
                string dauer = x.Ms >= 100 ? (x.Ms / 1000.0).ToString("0.0", De) + " s" : "";
                if (dauer.Length > 0) g.DrawString(dauer, klein, blass, new RectangleF(rechts - D(64), y + 0.5f, D(64), fh + 2), Zeichner.Rechts);
                if (x.Teil != null) cx += D(16);        // Schritte eines Ablaufs stehen eingerückt
                g.DrawString(x.Satz(), normal, x.Ok ? tinte : rot, new RectangleF(cx, y, Math.Max(20, rechts - D(72) - cx), fh + 2), Zeichner.EineZeile);
            }
            using (var p = new Pen(Color.FromArgb(0xEC, 0xEF, 0xF4))) g.DrawLine(p, x0, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            if ((e.State & DrawItemState.Focus) != 0 && (e.State & DrawItemState.NoFocusRect) == 0) e.DrawFocusRectangle();
        }

        void ZeigeEinzelheiten()
        {
            var x = liste.SelectedItem as Eintrag;
            if (x == null)
            {
                detail.ScrollBars = ScrollBars.None;
                detailRahmen.Height = D(46);
                detail.Text = Sprache.T("Klick auf einen Schritt, dann steht hier genau, was passiert ist.");
                detail.ForeColor = Stil.Blass;
                return;
            }
            detailRahmen.Height = D(168);
            detail.ScrollBars = ScrollBars.Vertical;
            detail.ForeColor = Stil.Tinte;
            var sb = new StringBuilder();
            sb.Append(Sprache.T("Wann\t")).Append(x.Zeit.ToString("dd.MM.yyyy, HH:mm:ss"));
            if (x.Ms > 0) sb.Append(Sprache.T("   (hat ")).Append((x.Ms / 1000.0).ToString("0.00", De)).Append(Sprache.T(" Sekunden gedauert)"));
            sb.Append("\r\n");
            if (x.Programm.Length > 0) sb.Append(Sprache.T("Wo\t")).Append(x.ProgrammName()).Append(Sprache.T(", Fenster „")).Append(x.Titel).Append(Sprache.T("“\r\n"));
            sb.Append(Sprache.T("Was\t")).Append(x.Satz());
            if (x.Teil != null) sb.Append(Sprache.T("   (Schritt ")).Append(x.Teil.Replace("/", Sprache.T(" von "))).Append(Sprache.T(" eines Ablaufs)"));
            sb.Append("\r\n");
            sb.Append(Sprache.T("Ergebnis\t")).Append(x.Ok ? Sprache.T("hat geklappt") : x.Aufgeschoben ? Sprache.T("aufgeschoben, weil du gerade im Vollbild warst") : x.Ungewiss ? Sprache.T("ungewiss: kann trotzdem angekommen sein, bitte nachsehen") : Sprache.T("hat nicht geklappt")).Append("\r\n");
            if (!string.IsNullOrEmpty(x.Ergebnis)) sb.Append(Sprache.T("Antwort\t")).Append(x.Ergebnis.Replace("\n", "\r\n\t")).Append("\r\n");
            sb.Append(Sprache.T("Auftrag\t")).Append(x.Werkzeug);
            foreach (var kv in x.P) sb.Append("   ").Append(kv.Key).Append(" = ").Append(kv.Value);
            sb.Append("\r\n");
            if (!string.IsNullOrEmpty(x.Technik)) sb.Append(Sprache.T("Technik\t")).Append(x.Technik).Append("\r\n");
            sb.Append(Sprache.T("Kam über\t")).Append(x.Quelle == "mcp" ? Sprache.T("den KI-Anschluss (MCP)") : x.Quelle == "schirm" ? Sprache.T("den versteckten Bildschirm") : Sprache.T("die Kommandozeile"));
            detail.Text = sb.ToString();
            detail.Select(0, 0);
            detail.ScrollToCaret();
        }
    }

    static class Gui
    {
        /// <summary>Hält das Programm am Leben, solange das jeweils aktuelle Hauptfenster offen ist.</summary>
        public static ApplicationContext Rahmen;

        public static void Start()
        {
            bool neu;
            using (var m = new Mutex(true, "Geisterhand.Fenster", out neu))
            {
                try { Application.SetHighDpiMode(HighDpiMode.PerMonitorV2); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (!neu && Environment.GetEnvironmentVariable("GEISTERHAND_ZWEIT") != "1")
                {
                    // Läuft schon: das vorhandene Fenster zeigen statt nur einen Hinweis. Hat die KI gestartet, bleibt alles, wie es ist.
                    if (Environment.GetEnvironmentVariable("GEISTERHAND_LEISE") == "1") return;
                    var da = Win.Liste().FirstOrDefault(x => x.Prozess == "geisterhand" && x.Titel == "Geisterhand");
                    if (da != null && Win.NachVorn(da.H)) return;
                    MessageBox.Show(Sprache.T("Geisterhand läuft schon. Du findest das Fenster in der Taskleiste."), "Geisterhand");
                    return;
                }
                Rahmen = new ApplicationContext(new Hauptfenster());
                Application.Run(Rahmen);
            }
        }
    }
}
