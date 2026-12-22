// Welcher Bildschirm gehört Geisterhand? Der Nutzer wählt es einmal aus; danach geht dort alles auf, was er sehen soll.
// Zwei Arten: Die KI arbeitet unsichtbar und der Bildschirm zeigt nur, was sie tut – oder sie arbeitet offen auf diesem Bildschirm.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Geisterhand
{
    static class Monitore
    {
        /// <summary>Hat der Nutzer die Frage schon beantwortet (auch mit „keiner“)?</summary>
        public static bool Beantwortet { get { return Einstellung.Hole("monitor") != null; } }

        /// <summary>Soll die KI offen auf dem gewählten Bildschirm arbeiten statt auf dem versteckten?</summary>
        public static bool Offen { get { return Einstellung.Hole("arbeitsort") == "monitor" && Gewaehlt() != null; } }

        /// <summary>Der Bildschirm, der Geisterhand gehört, oder null. Wiedererkannt wird er an seiner Lage, sonst an seinem Windows-Namen.</summary>
        public static Screen Gewaehlt()
        {
            string s = Einstellung.Hole("monitor");
            if (string.IsNullOrEmpty(s) || s == "-") return null;
            var t = s.Split('|');
            var alle = Screen.AllScreens;
            return alle.FirstOrDefault(m => Lage(m) == t[0]) ?? alle.FirstOrDefault(m => t.Length > 1 && m.DeviceName == t[1]);
        }

        static string Lage(Screen m) { return m.Bounds.X + "," + m.Bounds.Y + "," + m.Bounds.Width + "," + m.Bounds.Height; }

        public static bool Setze(Screen m, bool offen)
        {
            return Einstellung.Setze(new Dictionary<string, string>
            {
                { "monitor", m == null ? "-" : Lage(m) + "|" + m.DeviceName },
                { "arbeitsort", m != null && offen ? "monitor" : null }
            });
        }

        /// <summary>Der jetzige Stand als Satz für die Seite „Einstellungen“.</summary>
        public static string Stand()
        {
            var m = Gewaehlt();
            if (m != null)
                return (Offen ? Sprache.T("Die KI arbeitet offen auf: ") : Sprache.T("Die KI arbeitet unsichtbar. Du kannst ihr zusehen auf: ")) + SchirmVollbild.MonitorName(m);
            string s = Einstellung.Hole("monitor");
            return string.IsNullOrEmpty(s) || s == "-"
                ? Sprache.T("Die KI arbeitet unsichtbar auf dem versteckten Bildschirm.")
                : Sprache.T("Dein gewählter Bildschirm ist gerade nicht angeschlossen. Solange arbeitet die KI unsichtbar.");
        }

        /// <summary>Zusatz zur Anleitung für die KI. Steht ganz vorn, damit er den allgemeinen Rat zum versteckten Bildschirm überstimmt und nie abgeschnitten wird.</summary>
        public static string Anweisung()
        {
            try
            {
                var m = Gewaehlt();
                if (m == null) return "";
                string platz = SchirmVollbild.MonitorName(m) + ", x " + m.Bounds.X + " bis " + m.Bounds.Right + ", y " + m.Bounds.Y + " bis " + m.Bounds.Bottom;
                if (Sprache.Englisch)
                    return Offen
                        ? " IMPORTANT: The user has given you a real screen (" + platz + ") and wants you to work there in the open instead of on the hidden screen. Open programs and pages with starten; their windows are placed there. Do not put windows on the other screens."
                        : " The user has given you a real screen (" + platz + ") for anything they should see: windows opened with starten are placed there. Work itself stays on the hidden screen.";
                return Offen
                    ? " WICHTIG: Der Nutzer hat dir einen echten Bildschirm gegeben (" + platz + ") und will, dass du offen dort arbeitest statt auf dem versteckten Bildschirm. Programme und Seiten mit starten öffnen, ihre Fenster kommen dorthin. Auf die anderen Bildschirme keine Fenster legen."
                    : " Der Nutzer hat dir einen echten Bildschirm gegeben (" + platz + ") für alles, was er sehen soll: Mit starten geöffnete Fenster kommen dorthin. Gearbeitet wird weiter auf dem versteckten Bildschirm.";
            }
            catch { return ""; }
        }

        /// <summary>Platz für ein Fenster dieser Größe auf dem gewählten Bildschirm: mittig, höchstens so groß wie die Arbeitsfläche.</summary>
        public static Rectangle Platz(Screen m, int b, int h)
        {
            var a = m.WorkingArea;
            b = Math.Min(b, a.Width); h = Math.Min(h, a.Height);
            return new Rectangle(a.X + (a.Width - b) / 2, a.Y + (a.Height - h) / 2, b, h);
        }
    }

    /// <summary>Ein Bildschirm in der Auswahl. Ein echter Auswahlpunkt, damit Pfeiltasten und Vorlese-Programme ihn erreichen.</summary>
    class SchirmFeld : RadioButton
    {
        bool drueber;
        readonly string name, groesse;

        public SchirmFeld(Screen s)
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            AutoSize = false;
            BackColor = Stil.Nebel;
            Cursor = Cursors.Hand;
            name = SchirmVollbild.MonitorName(s);
            groesse = "";
            AccessibleName = name;
            int k = name.LastIndexOf(" (", StringComparison.Ordinal);
            if (k > 0) { groesse = name.Substring(k + 2).TrimEnd(')'); name = name.Substring(0, k); }
        }

        int D(int v) { return (int)Math.Round(v * DeviceDpi / 96.0); }

        protected override void OnMouseEnter(EventArgs e) { drueber = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { drueber = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Zeichner.Fein(g);
            g.Clear(BackColor);
            var r = new RectangleF(D(2), D(2), Width - D(4) - 1, Height - D(4) - 1);
            if (r.Width < 4 || r.Height < 4) return;
            float rund = Math.Min(D(7), Math.Min(r.Width, r.Height) / 3f);
            using (var p = Zeichner.Rund(r, rund))
            {
                using (var b = new SolidBrush(Checked ? Stil.Geist : drueber ? Stil.GeistHell : Stil.Papier)) g.FillPath(b, p);
                using (var s = new Pen(Checked || drueber ? Stil.Geist : Stil.Linie, D(1))) g.DrawPath(s, p);
            }
            if (Focused && ShowFocusCues && r.Width > D(16) && r.Height > D(16))
                using (var p = Zeichner.Rund(RectangleF.Inflate(r, -D(4), -D(4)), rund))
                using (var s = new Pen(Checked ? Color.White : Stil.Geist, D(1)) { DashStyle = DashStyle.Dot }) g.DrawPath(s, p);
            Font f1 = Stil.Schrift(9.5f, true), f2 = Stil.Schrift(8.5f);
            float h1 = g.MeasureString(name, f1, (int)r.Width).Height, h2 = f2.GetHeight(g);
            float y = r.Y + Math.Max(0, (r.Height - h1 - h2) / 2f);
            using (var mitte = new StringFormat { Alignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter })
            using (var t = new SolidBrush(Checked ? Color.White : Stil.Tinte))
            using (var t2 = new SolidBrush(Checked ? Color.FromArgb(0xDD, 0xD8, 0xFF) : Stil.Blass))
            {
                g.DrawString(name, f1, t, new RectangleF(r.X, y, r.Width, Math.Min(h1 + 1, r.Height)), mitte);
                if (y + h1 + h2 <= r.Bottom) g.DrawString(groesse, f2, t2, new RectangleF(r.X, y + h1, r.Width, h2 + 2), mitte);
            }
        }
    }

    class MonitorWahl : Form
    {
        readonly Screen[] alle = Screen.AllScreens.OrderBy(s => s.Bounds.X).ThenBy(s => s.Bounds.Y).ToArray();
        readonly RadioButton unsichtbar = new RadioButton(), offen = new RadioButton();
        readonly Panel karte = new Panel();
        readonly SchirmFeld[] felder;
        readonly Button nehmen, keiner;

        int D(int v) { return (int)Math.Round(v * DeviceDpi / 96.0); }

        /// <param name="platz">Arbeitsfläche des Bildschirms, auf dem der Dialog aufgeht: Er darf nicht höher sein, sonst wären die Knöpfe unerreichbar.</param>
        public MonitorWahl(Func<string, bool, Button> knopf, Rectangle platz)
        {
            Text = Sprache.T("Bildschirm auswählen");
            try { Icon = Zeichner.Symbol(); } catch { }
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Stil.Papier;
            ForeColor = Stil.Tinte;
            Font = Stil.Schrift(10f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            DoubleBuffered = true;
            KeyPreview = true;
            // Bei wenig Platz (kleiner Schirm, 200 %) wird nur die Karte niedriger, alles andere rückt nach oben.
            int karteHoch = Math.Max(D(90), Math.Min(D(262), platz.Height - D(48) - D(298)));
            ClientSize = new Size(Math.Min(D(720), platz.Width - D(16)), D(298) + karteHoch);
            int unten = D(104) + karteHoch;

            bool einer = alle.Length == 1;
            var start = Monitore.Gewaehlt() ?? SchirmVollbild.Vorschlag();
            int wahl = Math.Max(0, Array.FindIndex(alle, s => s.DeviceName == start.DeviceName));

            // Eigene Fläche für die Bildschirme: Auswahlpunkte gehören je Fläche zusammen, so stören sich die beiden Fragen nicht.
            karte.BackColor = Stil.Nebel;
            karte.AccessibleName = Sprache.T("Welcher Bildschirm gehört Geisterhand?");
            karte.SetBounds(D(32), D(104), ClientSize.Width - D(64), karteHoch);
            var gesamt = alle.Select(s => s.Bounds).Aggregate(Rectangle.Union);
            float f = Math.Min((karte.Width - D(48)) / (float)gesamt.Width, (karte.Height - D(24)) / (float)gesamt.Height);
            float ox = (karte.Width - gesamt.Width * f) / 2, oy = (karte.Height - gesamt.Height * f) / 2;
            felder = new SchirmFeld[alle.Length];
            for (int i = 0; i < alle.Length; i++)
            {
                var m = alle[i].Bounds;
                felder[i] = new SchirmFeld(alle[i]) { Checked = i == wahl, TabIndex = i };
                felder[i].SetBounds((int)(ox + (m.X - gesamt.X) * f), (int)(oy + (m.Y - gesamt.Y) * f), Math.Max(D(20), (int)(m.Width * f)), Math.Max(D(20), (int)(m.Height * f)));
                karte.Controls.Add(felder[i]);
            }
            Controls.Add(karte);

            // Mit nur einem Bildschirm gäbe „hier zeigen“ bei jedem Start eine Ansicht über allem anderen: dann heißt unsichtbar einfach unsichtbar.
            unsichtbar.Text = einer ? Sprache.T("Unsichtbar arbeiten (empfohlen)") : Sprache.T("Unsichtbar arbeiten und hier nur zeigen, was passiert (empfohlen)");
            offen.Text = Sprache.T("Offen auf diesem Bildschirm arbeiten, wie ein Kollege am Nebentisch");
            foreach (var r in new[] { unsichtbar, offen }) { r.AutoSize = true; r.Font = Stil.Schrift(10.5f); r.Cursor = Cursors.Hand; Controls.Add(r); }
            unsichtbar.Checked = !Monitore.Offen;
            offen.Checked = Monitore.Offen;
            unsichtbar.Location = new Point(D(32), unten + D(22));
            offen.Location = new Point(D(32), unten + D(56));

            nehmen = knopf(einer ? Sprache.T("Speichern") : Sprache.T("Diesen nehmen"), true);
            keiner = knopf(Sprache.T("Keinen, nur unsichtbar"), false);
            keiner.Visible = !einer;
            nehmen.Size = new Size(D(150), D(38));
            keiner.Size = new Size(D(200), D(38));
            nehmen.Location = new Point(ClientSize.Width - D(32) - nehmen.Width, unten + D(128));
            keiner.Location = new Point(nehmen.Left - D(10) - keiner.Width, unten + D(128));
            nehmen.Click += (o, a) =>
            {
                int n = Math.Max(0, Array.FindIndex(felder, x => x.Checked));
                Speichere(einer && !offen.Checked ? null : alle[n], offen.Checked);
            };
            keiner.Click += (o, a) => Speichere(null, false);
            Controls.Add(nehmen);
            Controls.Add(keiner);
            AcceptButton = nehmen;
        }

        void Speichere(Screen m, bool offenDort)
        {
            if (Monitore.Setze(m, offenDort)) DialogResult = DialogResult.OK;
            else MessageBox.Show(this, Sprache.T("Das ließ sich nicht speichern. Versuch es bitte noch einmal."), "Geisterhand");
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Zeichner.Fein(g);
            float breite = ClientSize.Width - D(62);
            using (var t = new SolidBrush(Stil.Tinte)) g.DrawString(Sprache.T("Welcher Bildschirm gehört Geisterhand?"), Stil.Titel(17f), t, D(30), D(24));
            Zeichner.Absatz(g, Sprache.T("Dort geht künftig alles auf, was du von der KI sehen sollst. Die anderen lässt sie in Ruhe."), Stil.Schrift(10f), Stil.Blass, D(32), D(62), breite, true);
            Zeichner.Absatz(g, Sprache.T("Du kannst das jederzeit auf der Seite „Einstellungen“ ändern."), Stil.Schrift(9f), Stil.Blass, D(32), karte.Bottom + D(92), breite, true);
            base.OnPaint(e);
        }
    }
}
