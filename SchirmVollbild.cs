// Der versteckte Bildschirm als Vollbild auf einem echten Monitor: sieht aus wie ein eigener Bildschirm, und der Nutzer kann mit
// Maus und Tastatur hineingreifen. Die KI arbeitet dabei ungestört weiter. Eingaben gehen nur an den Arbeitsprozess und werden nicht protokolliert.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Windows.Forms;

namespace Geisterhand
{
    class SchirmVollbild : Form
    {
        public const string Titel = "Geisterhand Bildschirm";

        readonly Screen monitor;
        readonly BlockingCollection<JsonObject> post = new BlockingCollection<JsonObject>();
        readonly ContextMenuStrip menue = new ContextMenuStrip();
        readonly Bildleitung strom = new Bildleitung();
        readonly Bildtakt takt = new Bildtakt("Vollbild");
        readonly AutoResetEvent weck = new AutoResetEvent(false);      // weckt den Bildfaden vorzeitig
        volatile IntPtr griff;                                         // das Fenster, für den Bildfaden
        volatile int malMs;
        volatile bool zu;
        readonly DateTime seit = DateTime.Now;
        volatile bool hinweisWeg;
        volatile string fehler = "";
        readonly Randleiste rand;                                      // die minimierten Fenster am rechten Rand

        public SchirmVollbild(Screen wohin)
        {
            monitor = wohin;
            Text = Titel;
            try { Icon = Zeichner.Symbol(); } catch { }
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = monitor.Bounds;
            BackColor = Color.FromArgb(0x16, 0x1B, 0x36);
            KeyPreview = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque | ControlStyles.ResizeRedraw, true);
            // Ohne OptimizedDoubleBuffer: WinForms legte sonst für jedes Bild einen Zwischenspeicher in Bildschirmgröße an.
            // Das Bild geht in einem Zug auf den Schirm, da flackert nichts. Nur mit Hinweistext wird gepuffert (OnPaint).

            rand = new Randleiste(monitor, strom, Ziel, h => Rein(new JsonObject { ["a"] = "w", ["h"] = h.ToInt64() }), t => { fehler = t; Bildleitung.Auffrischen(griff, new Rectangle(0, 0, 32767, 32767)); });
            Controls.Add(rand);
            BaueMenue();
            leistenTakt.Tick += (o, a) => LeisteStellen(false);

            new Thread(BildFaden) { IsBackground = true }.Start();
            new Thread(EingabeFaden) { IsBackground = true }.Start();
        }

        /// <summary>Nach einem Sprachwechsel: nur die Beschriftungen erneuern, die Ansicht bleibt offen.</summary>
        public static void NeueSprache() { if (IstOffen) { offen.BaueMenue(); offen.rand.Beschrifte(); offen.Invalidate(); } }

        void BaueMenue()
        {
            menue.Items.Clear();
            menue.Font = Stil.Schrift(10.5f);
            menue.Items.Add(Sprache.T("Edge öffnen"), null, (o, a) => Neben(() => Schirm.EdgeStart("about:blank")));
            menue.Items.Add(Sprache.T("Programm oder Adresse öffnen …"), null, (o, a) => Frage());
            menue.Items.Add(Sprache.T("Alles schließen"), null, (o, a) => Neben(() => Schirm.Aufraeumen()));
            menue.Items.Add(new ToolStripSeparator());
            menue.Items.Add(Sprache.T("Vollbild beenden (F11)"), null, (o, a) => Close());
        }

        protected override bool ShowWithoutActivation { get { return Environment.GetEnvironmentVariable("GEISTERHAND_LEISE") == "1"; } }
        protected override void OnShown(EventArgs e) { base.OnShown(e); Bounds = monitor.Bounds; UeberDieLeiste(true); if (!monitor.Primary) leistenTakt.Start(); rand.Starte(); Wecke(); }
        protected override void OnResize(EventArgs e) { base.OnResize(e); if (rand != null && IsHandleCreated) rand.ElternGroesse(); }
        protected override void OnActivated(EventArgs e) { base.OnActivated(e); UeberDieLeiste(true); }

        /// <summary>Sagt Windows, dass dies ein Vollbild ist: Startleiste und Uhr dieses Monitors gehen dann dahinter. Die Leisten der anderen Monitore bleiben.</summary>
        void UeberDieLeiste(bool an)
        {
            if (!IsHandleCreated) return;
            object o = null;
            try
            {
                o = new TaskbarList();
                var leiste = (ITaskbarList2)o;
                leiste.HrInit();
                leiste.MarkFullscreenWindow(Handle, an);
            }
            catch (Exception ex) { Program.Log("Vollbild: Startleiste bleibt vorn: " + ex.Message); }
            finally { if (o != null) try { System.Runtime.InteropServices.Marshal.ReleaseComObject(o); } catch { } }
        }

        // Liegt ein anderes Fenster vor dem Vollbild, holt Windows die Leiste wieder nach vorn. Auf Nebenmonitoren geht sie dann
        // erneut dahinter. Auf dem Hauptmonitor nicht: Dort braucht der Nutzer sie, sobald er zu einem anderen Programm wechselt.
        readonly System.Windows.Forms.Timer leistenTakt = new System.Windows.Forms.Timer { Interval = 500 };

        /// <summary>Stellt die Startleiste dieses Nebenmonitors hinter das Vollbild (oder beim Beenden wieder nach vorn).</summary>
        void LeisteStellen(bool nachVorn)
        {
            if (monitor.Primary || !nachVorn && (!IsHandleCreated || !Visible || WindowState == FormWindowState.Minimized)) return;
            for (IntPtr l = IntPtr.Zero; (l = Win.FindWindowExW(IntPtr.Zero, l, "Shell_SecondaryTrayWnd", null)) != IntPtr.Zero; )
            {
                RECT r;
                if (!Win.GetWindowRect(l, out r) || !monitor.Bounds.Contains((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2)) continue;
                bool vorn = (Win.GetWindowLongW(l, -20) & 8) != 0;                          // WS_EX_TOPMOST
                if (vorn == nachVorn || !nachVorn && Win.GetForegroundWindow() == l) continue;      // der Nutzer ist gerade in der Leiste
                Win.SetWindowPos(l, nachVorn ? (IntPtr)(-1) : Handle, 0, 0, 0, 0, 0x4013);    // Lage und Größe bleiben, kein Fokus, nicht auf Windows warten
            }
        }

        [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
        class TaskbarList { }

        [System.Runtime.InteropServices.ComImport, System.Runtime.InteropServices.Guid("602D4995-B13A-429b-A66E-1935E44F4317"),
         System.Runtime.InteropServices.InterfaceType(System.Runtime.InteropServices.ComInterfaceType.InterfaceIsIUnknown)]
        interface ITaskbarList2
        {
            void HrInit();
            void AddTab(IntPtr h);
            void DeleteTab(IntPtr h);
            void ActivateTab(IntPtr h);
            void SetActiveAlt(IntPtr h);
            void MarkFullscreenWindow(IntPtr h, [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)] bool vollbild);
        }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); griff = Handle; }
        protected override void OnHandleDestroyed(EventArgs e) { griff = IntPtr.Zero; base.OnHandleDestroyed(e); }
        protected override void OnDpiChanged(DpiChangedEventArgs e) { e.Cancel = true; base.OnDpiChanged(e); }
        protected override void OnFormClosed(FormClosedEventArgs e) { zu = true; leistenTakt.Dispose(); LeisteStellen(true); strom.Beende(); Wecke(); post.CompleteAdding(); base.OnFormClosed(e); }
        protected override void Dispose(bool disposing) { if (disposing) menue.Dispose(); base.Dispose(disposing); }

        void Wecke() { try { weck.Set(); } catch (ObjectDisposedException) { } }

        /// <summary>Kleines Eingabefeld über dem Geist: Adresse oder Programm, Eingabetaste öffnet, Esc bricht ab.</summary>
        void Frage()
        {
            float d = DeviceDpi / 96f;
            var feld = new TextBox { Font = Stil.Schrift(12f), Width = (int)(420 * d), BorderStyle = BorderStyle.FixedSingle, PlaceholderText = Sprache.T("Adresse oder Programm, zum Beispiel youtube.com") };
            feld.AccessibleName = Sprache.T("Adresse oder Programm für den versteckten Bildschirm");
            feld.Location = new Point((int)Flaeche().X + 12, (int)Flaeche().Bottom - Schreibtisch.Leiste - feld.PreferredHeight - 14);
            bool weg = false;
            Action zumachen = () => { if (weg) return; weg = true; frage = null; Controls.Remove(feld); feld.Dispose(); Focus(); };
            feld.KeyDown += (o, a) =>
            {
                if (a.KeyCode == Keys.Escape) { a.SuppressKeyPress = true; BeginInvoke(zumachen); }
                else if (a.KeyCode == Keys.Enter)
                {
                    a.SuppressKeyPress = true;
                    string t = feld.Text.Trim();
                    BeginInvoke(zumachen);
                    if (t.Length > 0) Neben(() => Schirm.Oeffne(t));
                }
            };
            feld.LostFocus += (o, a) => { if (!weg && IsHandleCreated) BeginInvoke(zumachen); };
            frage = feld;
            Controls.Add(feld);
            feld.Focus();
        }

        TextBox frage;      // offen = die Tasten gehören dem Eingabefeld, nicht dem versteckten Bildschirm

        void Neben(Action was)
        {
            System.Threading.Tasks.Task.Run(() => { try { was(); fehler = ""; } catch (Exception ex) { fehler = ex.Message; } Bildleitung.Auffrischen(griff, new Rectangle(0, 0, 32767, 32767)); takt.Eingabe(); Wecke(); });
        }

        // ------------------------------------------------------------ Bild

        void BildFaden()
        {
            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;      // ein Spiel nebenan geht vor
            string letzteStoerung = null;
            try
            {
                while (!zu)
                {
                    if (!Bildtakt.Sichtbar(griff)) { takt.Unsichtbar(strom); weck.WaitOne(300); continue; }
                    long start = Environment.TickCount64;
                    try
                    {
                        Rectangle neu;
                        if (!strom.Hole(Math.Max(320, Ziel().Width), false, out neu) && !zu) { Schirm.Hole(true); Schirm.Sichere(); }      // es gibt ihn noch nicht: anlegen
                        int hoehe = strom.Hoehe;
                        takt.Ergebnis(hoehe == 0 ? 0 : (double)neu.Height / hoehe, strom.KostenMs + malMs);
                        if (!neu.IsEmpty) Zeige(neu, hoehe);
                        rand.BildDa(!neu.IsEmpty, start);
                        if (!hinweisWeg && (DateTime.Now - seit).TotalSeconds > 6) { hinweisWeg = true; Bildleitung.Auffrischen(griff, new Rectangle(Point.Empty, ClientSize)); }
                        letzteStoerung = null;
                    }
                    catch (Exception ex)
                    {
                        if (!zu && ex.Message != letzteStoerung) { letzteStoerung = ex.Message; Program.Log("Vollbild: Bild nicht geholt: " + ex.Message); }
                        weck.WaitOne(500);
                    }
                    // Nach jedem Wecken neu rechnen: Eine Eingabe verkürzt den Abstand, die Obergrenze für die Last gilt trotzdem.
                    while (!zu)
                    {
                        long rest = start + takt.Abstand(false) - Environment.TickCount64;
                        if (rest <= 0) break;
                        weck.WaitOne((int)Math.Min(rest, 250));
                    }
                }
            }
            finally { strom.Dispose(); weck.Dispose(); }
        }

        /// <summary>Meldet nur den geänderten Streifen zum Neuzeichnen.</summary>
        void Zeige(Rectangle neu, int hoehe)
        {
            var z = Ziel();
            if (neu.Height >= hoehe) { Bildleitung.Auffrischen(griff, new Rectangle(Point.Empty, ClientSize)); return; }
            int ab = (int)((long)neu.Top * z.Height / hoehe) - 2, bis = (int)((long)neu.Bottom * z.Height / hoehe) + 3;      // etwas Rand fürs Skalieren
            Bildleitung.Auffrischen(griff, new Rectangle(z.X, z.Y + ab, z.Width, bis - ab));
        }

        Rectangle Ziel()
        {
            var r = Flaeche();
            return new Rectangle((int)r.X, (int)r.Y, (int)Math.Round(r.Width), (int)Math.Round(r.Height));
        }

        RectangleF Flaeche()
        {
            var gr = Win.Bildschirm();
            float f = Math.Min((float)ClientSize.Width / gr.Width, (float)ClientSize.Height / gr.Height);
            float w = gr.Width * f, h = gr.Height * f;
            return new RectangleF((ClientSize.Width - w) / 2f, (ClientSize.Height - h) / 2f, w, h);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (ClientSize.Width < 1 || ClientSize.Height < 1) return;
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            string t = fehler.Length > 0 ? fehler : hinweisWeg ? "" : Sprache.T("F11 beendet das Vollbild. Weitere Knöpfe findest du beim Geist unten links.");
            if (t.Length == 0) MaleBild(e.Graphics);
            else
                using (var puffer = BufferedGraphicsManager.Current.Allocate(e.Graphics, ClientRectangle))      // Text über dem Bild: sonst flackerte er
                {
                    MaleBild(puffer.Graphics);
                    MaleHinweis(puffer.Graphics, t);
                    puffer.Render(e.Graphics);
                }
            malMs = (int)Math.Ceiling(System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }

        void MaleBild(Graphics g)
        {
            var z = Ziel();
            if (!strom.Male(g, z)) { g.Clear(BackColor); return; }
            int b = ClientSize.Width, h = ClientSize.Height;
            if (z.Top > 0) g.FillRectangle(Brushes.Black, 0, 0, b, z.Top);
            if (z.Bottom < h) g.FillRectangle(Brushes.Black, 0, z.Bottom, b, h - z.Bottom);
            if (z.Left > 0) g.FillRectangle(Brushes.Black, 0, z.Top, z.Left, z.Height);
            if (z.Right < b) g.FillRectangle(Brushes.Black, z.Right, z.Top, b - z.Right, z.Height);
        }

        void MaleHinweis(Graphics g, string t)
        {
            var r = Flaeche();
            Zeichner.Fein(g);
            var f = Stil.Schrift(11f);
            var m = g.MeasureString(t, f, (int)(r.Width * 0.7f));
            var feld = new RectangleF(r.X + (r.Width - m.Width) / 2f - 18, r.Y + 28, m.Width + 36, m.Height + 20);
            using (var p = Zeichner.Rund(feld, 12)) using (var b = new SolidBrush(Color.FromArgb(230, 0x17, 0x1A, 0x2B))) g.FillPath(b, p);
            using (var b = new SolidBrush(Color.White)) g.DrawString(t, f, b, new RectangleF(feld.X + 18, feld.Y + 10, m.Width + 4, m.Height + 2));
        }

        // ------------------------------------------------------------ Eingaben

        void Rein(JsonObject o)
        {
            takt.Eingabe();
            Wecke();
            try { if (!post.IsAddingCompleted) post.Add(o); } catch (InvalidOperationException) { }
        }

        void EingabeFaden()
        {
            try
            {
                foreach (var erstes in post.GetConsumingEnumerable())
                {
                    var alle = new List<JsonObject> { erstes };
                    JsonObject o;
                    while (alle.Count < 200 && post.TryTake(out o)) 
                    {
                        // Mehrere Bewegungen hintereinander: nur die letzte zählt.
                        if ((string)o["a"] == "m" && (string)alle[alle.Count - 1]["a"] == "m") alle[alle.Count - 1] = o; else alle.Add(o);
                    }
                    try
                    {
                        string antwort = Schirm.EingabeSenden(alle);
                        if (antwort != null && antwort.StartsWith("z") && antwort != zeiger && IsHandleCreated)
                        {
                            zeiger = antwort;
                            BeginInvoke((Action)(() => Cursor = Pfeil(antwort)));
                        }
                        if (antwort == "menue" && IsHandleCreated)
                            BeginInvoke((Action)(() => menue.Show(this, new Point((int)Flaeche().X + 8, (int)Flaeche().Bottom - Schreibtisch.Leiste - 4), ToolStripDropDownDirection.AboveRight)));
                    }
                    catch (Exception ex) { Program.Log("Vollbild: Eingabe nicht zugestellt: " + ex.GetType().Name); }
                }
            }
            catch (ObjectDisposedException) { }
            finally { post.Dispose(); }
        }

        string zeiger = "z0";

        static Cursor Pfeil(string z)
        {
            switch (z)
            {
                case "z10": case "z11": return Cursors.SizeWE;
                case "z12": case "z15": return Cursors.SizeNS;
                case "z13": case "z17": return Cursors.SizeNWSE;
                case "z14": case "z16": return Cursors.SizeNESW;
                default: return Cursors.Default;
            }
        }

        JsonObject Maus(string art, MouseEventArgs e)
        {
            var r = Flaeche();
            var gr = Win.Bildschirm();
            int b = e.Button == MouseButtons.Left ? 1 : e.Button == MouseButtons.Right ? 2 : e.Button == MouseButtons.Middle ? 4 : 0;
            return new JsonObject
            {
                ["a"] = art, ["b"] = b,
                ["x"] = Math.Max(0, Math.Min(gr.Width - 1, (int)((e.X - r.X) * gr.Width / r.Width))),
                ["y"] = Math.Max(0, Math.Min(gr.Height - 1, (int)((e.Y - r.Y) * gr.Height / r.Height)))
            };
        }

        Point letzterPunkt = new Point(-1, -1);
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (e.Location == letzterPunkt) return;          // Windows schickt auch ohne Bewegung welche
            letzterPunkt = e.Location;
            Rein(Maus("m", e));
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (frage != null) { Focus(); return; }
            if (fehler.Length > 0) { fehler = ""; Invalidate(); }
            var o = Maus("d", e);
            if ((int)o["b"] == 0) return;
            o["n"] = e.Clicks;
            Rein(o);
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); var o = Maus("u", e); if ((int)o["b"] != 0) Rein(o); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); var o = Maus("r", e); o["n"] = e.Delta; Rein(o); }

        protected override bool ProcessDialogKey(Keys k) { return frage != null && base.ProcessDialogKey(k); }            // Tab, Pfeile, Eingabe nicht selbst verbrauchen

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (frage != null) return;
            var k = e.KeyCode;
            if (k == Keys.F11 || (e.Alt && k == Keys.F4)) { e.Handled = e.SuppressKeyPress = true; Close(); return; }
            if (k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin || k == Keys.ProcessKey || k == Keys.Packet) return;
            bool strg = e.Control, alt = e.Alt;
            bool steuer = k == Keys.Enter || k == Keys.Tab || k == Keys.Escape || k == Keys.Back || k == Keys.Delete || k == Keys.Insert ||
                          (k >= Keys.PageUp && k <= Keys.Down) || (k >= Keys.F1 && k <= Keys.F24);
            if (strg && alt && !steuer) return;              // AltGr: das fertige Zeichen (@, €, …) kommt über OnKeyPress
            if (!steuer && !strg && !alt) return;            // gewöhnliche Zeichen ebenso
            Rein(new JsonObject { ["a"] = "k", ["v"] = (int)k, ["s"] = strg ? 1 : 0, ["l"] = alt ? 1 : 0, ["g"] = e.Shift ? 1 : 0 });
            e.Handled = e.SuppressKeyPress = true;
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (frage != null) return;
            if (e.KeyChar >= 32 && e.KeyChar != 127) Rein(new JsonObject { ["a"] = "c", ["t"] = e.KeyChar.ToString() });
            e.Handled = true;
        }

        // ------------------------------------------------------------ Öffnen

        static SchirmVollbild offen;

        public static void Oeffne(Screen wohin)
        {
            if (offen != null && !offen.IsDisposed) { offen.Close(); }
            offen = new SchirmVollbild(wohin);
            offen.Show();
        }

        public static bool IstOffen { get { return offen != null && !offen.IsDisposed; } }
        public static void Schliesse() { if (offen != null && !offen.IsDisposed) offen.Close(); }

        /// <summary>Verständlicher Name je Monitor nach seiner Lage: „Oberer Bildschirm“, „Linker Bildschirm“ …</summary>
        public static string MonitorName(Screen s)
        {
            var h = Screen.PrimaryScreen.Bounds;
            string n = s.Primary ? Sprache.T("Hauptbildschirm") : s.Bounds.Bottom <= h.Top ? Sprache.T("Oberer Bildschirm") : s.Bounds.Top >= h.Bottom ? Sprache.T("Unterer Bildschirm") :
                       s.Bounds.Right <= h.Left ? Sprache.T("Linker Bildschirm") : s.Bounds.Left >= h.Right ? Sprache.T("Rechter Bildschirm") : Sprache.T("Weiterer Bildschirm");
            return n + " (" + s.Bounds.Width + " × " + s.Bounds.Height + ")";
        }

        /// <summary>Der beste Platz ohne Nachfrage: der obere Bildschirm, sonst irgendein Nebenbildschirm, sonst der Hauptbildschirm.</summary>
        public static Screen Vorschlag()
        {
            var fest = Monitore.Gewaehlt();
            if (fest != null) return fest;
            var alle = Screen.AllScreens;
            return alle.FirstOrDefault(s => !s.Primary && s.Bounds.Bottom <= Screen.PrimaryScreen.Bounds.Top) ?? alle.FirstOrDefault(s => !s.Primary) ?? Screen.PrimaryScreen;
        }
    }
}
