// Der unsichtbare Bildschirm: ein eigener Windows-Desktop (ein "Desktop"-Objekt), den der Nutzer nie sieht.
// Edge und alle Aufgaben laufen dort. Fenster auf einem anderen Desktop können dem Nutzer prinzipbedingt
// nicht nach vorn springen und ihm weder Maus noch Tastatur noch Fokus nehmen. Kein Treiber, kein Fremd-Tool.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;

namespace Geisterhand
{
    static class Schirm
    {
        public const string Name = "Geisterhand";      // Name des versteckten Desktops in dieser Sitzung
        // Name der Leitung zum Arbeitsprozess auf dem versteckten Bildschirm. Mit Version: Läuft nach einem Update noch ein altes Fenster,
        // behält es seinen eigenen Arbeitsprozess und verdrängt den neuen nicht ständig.
        static string Rohr = "geisterhand-schirm-" + Program.Version;
        static string fuerVersion = Program.Version;

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr devmode, int flags, uint access, IntPtr sa);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr OpenDesktopW(string name, int flags, bool inherit, uint access);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool CloseDesktop(IntPtr h);
        [DllImport("user32.dll", SetLastError = true)]
        static extern bool EnumDesktopWindows(IntPtr desktop, EnumProc cb, IntPtr p);
        delegate bool EnumProc(IntPtr h, IntPtr p);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit,
                                          uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr h);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct STARTUPINFO
        {
            public int cb; public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

        [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] static extern int DwmRahmen(IntPtr hwnd, int attr, out RECT r, int size);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr FensterStil(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr hwnd, int cmd);
        [DllImport("user32.dll", EntryPoint = "GetSystemMetrics")] static extern int Metrik(int n);
        const uint DESKTOP_ALL = 0x01FF;
        const uint CREATE_NEW_PROCESS_GROUP = 0x00000200, DETACHED_PROCESS = 0x00000008;

        static IntPtr handle = IntPtr.Zero;
        static readonly object sperre = new object();

        /// <summary>
        /// Öffnet den versteckten Desktop. Mit anlegen=true wird er beim ersten Mal erzeugt, sonst nur geöffnet,
        /// falls er schon da ist (Windows hält ihn am Leben, solange ein Fenster darauf liegt). IntPtr.Zero, wenn es ihn nicht gibt.
        /// </summary>
        public static IntPtr Hole(bool anlegen)
        {
            lock (sperre)
            {
                if (handle != IntPtr.Zero) return handle;
                handle = OpenDesktopW(Name, 0, false, DESKTOP_ALL);
                if (handle == IntPtr.Zero && anlegen) handle = CreateDesktopW(Name, IntPtr.Zero, IntPtr.Zero, 0, DESKTOP_ALL, IntPtr.Zero);
                return handle;
            }
        }

        /// <summary>Gibt es den versteckten Bildschirm gerade? (ohne ihn anzulegen)</summary>
        public static bool Offen { get { return Hole(false) != IntPtr.Zero; } }

        /// <summary>Der eigene Edge-Benutzerordner für den versteckten Bildschirm (getrennt vom Edge des Nutzers).</summary>
        public static string EdgeOrdner { get { return Path.Combine(Program.Ordner, "edge"); } }

        static string EdgePfad()
        {
            foreach (var p in new[]
            {
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe"
            })
                if (File.Exists(p)) return p;
            foreach (var wo in new[] { Microsoft.Win32.Registry.LocalMachine, Microsoft.Win32.Registry.CurrentUser })
                try
                {
                    using (var k = wo.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe"))
                    {
                        string p = k == null ? null : (k.GetValue(null) as string ?? "").Trim('"');
                        if (!string.IsNullOrEmpty(p) && File.Exists(p)) return p;
                    }
                }
                catch { }
            return null;
        }

        /// <summary>
        /// Hat der Aufruf einen eigenen Profilordner? Der Ordner des Nutzers zählt nicht, ein leerer Wert auch nicht,
        /// und --profile-directory wählt nur ein Profil im Ordner des Nutzers.
        /// </summary>
        static bool EigenesProfil(string prog, string argumente)
        {
            string a = (argumente ?? "").Replace('/', '\\');
            var oic = StringComparison.OrdinalIgnoreCase;
            if (a.IndexOf("\\User Data", oic) >= 0 || a.IndexOf("\\Opera Software\\", oic) >= 0 || a.IndexOf("\\Mozilla\\Firefox\\", oic) >= 0) return false;
            return System.Text.RegularExpressions.Regex.IsMatch(a, prog == "firefox" ? "(^|\\s)--?profile[\\s=]+(\"[^\"]+\"|[^\\s\"-])" : "--user-data-dir=(\"[^\"]+\"|[^\\s\"])",
                                                                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }

        /// <summary>
        /// Eine Adresse, die auf der Befehlszeile von Edge auch eine Adresse bleibt: Mit einem Anführungszeichen oder einem Strich am Anfang
        /// ließen sich sonst Schalter unterschieben, zum Beispiel der Profilordner des Nutzers.
        /// </summary>
        static string SichereAdresse(string url, bool nurWeb)
        {
            url = (url ?? "").Trim();
            if (url.Length == 0) url = "about:blank";
            Uri u;
            if (url[0] == '-' || url[0] == '/' || url.Any(char.IsControl) ||
                (nurWeb && (!Uri.TryCreate(url, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https"))))
                throw new Exception(Sprache.T("Das ist keine gültige Adresse."));
            return url.Replace("\"", "%22");
        }

        /// <summary>Startet für die KI ein Programm auf dem versteckten Desktop. Gibt die PID zurück. Die Sperrliste gilt auch für die Zusätze.</summary>
        public static int Starte(string pfad, string argumente, string ordner)
        {
            Sperre.PruefeStart(pfad, argumente);
            return StarteDort(pfad, argumente, ordner);
        }

        /// <summary>Dasselbe ohne Sperrliste: für Geisterhand selbst und für das, was der Nutzer eintippt.</summary>
        static int StarteDort(string pfad, string argumente, string ordner)
        {
            pfad = (pfad ?? "").Trim().Trim('"');
            // Ein Browser ohne eigenen Profilordner würde das Profil des Nutzers auf den versteckten Bildschirm ziehen:
            // sein eigener Browser ginge danach scheinbar nicht mehr auf, weil jedes neue Fenster dort landet.
            string prog = Path.GetFileNameWithoutExtension(pfad).ToLowerInvariant();
            bool browser = prog == "msedge" || prog == "msedge_proxy" || prog == "chrome" || prog == "chrome_proxy" || prog == "brave" || prog == "vivaldi" || prog == "opera" || prog == "firefox";
            if (browser && !EigenesProfil(prog, argumente))
                throw new Exception("Einen Browser startet Geisterhand auf dem versteckten Bildschirm nur mit eigenem Profilordner, " +
                                    "sonst würde das Profil des Nutzers dorthin gezogen. Für Edge: schirm aktion=edge url=... benutzen.");
            if (Hole(true) == IntPtr.Zero) throw new Exception("Der versteckte Bildschirm ließ sich nicht anlegen (Windows hat es verweigert).");
            string voll;
            if (Konsole.Ist(pfad, ordner, out voll))             // sonst ginge das Textfenster als Windows-Terminal beim Nutzer auf
            {
                argumente = "\"" + voll + "\"" + (string.IsNullOrEmpty(argumente) ? "" : " " + argumente);
                pfad = Konsole.Conhost;
            }
            return StarteAuf(Name, pfad, argumente, ordner, 1);      // SW_SHOWNORMAL (auf dem versteckten Desktop, für den Nutzer unsichtbar)
        }

        /// <summary>
        /// Startet ein Programm auf dem genannten Desktop (null = dort, wo dieser Prozess selbst läuft).
        /// zeigen ist die Windows-Anzeigeart des ersten Fensters: 1 = normal, 7 = minimiert und ohne Fokus.
        /// </summary>
        /// <summary>
        /// Startet ein Programm mit Textfenster sichtbar, aber nur auf dem Bildschirm, der Geisterhand gehört. Ist keiner festgelegt, bleibt es
        /// minimiert in der Taskleiste. Den Fokus bekommt es nie.
        /// </summary>
        public static int StarteKonsole(string voll, string argumente, string ordner)
        {
            Sperre.PruefeStart(voll, argumente);
            var m = Monitore.Gewaehlt();
            Point? wo = m == null ? (Point?)null : new Point(m.WorkingArea.X + 60, m.WorkingArea.Y + 60);
            return StarteAuf(null, Konsole.Conhost, "\"" + voll + "\"" + (string.IsNullOrEmpty(argumente) ? "" : " " + argumente), ordner, (short)(m == null ? 7 : 4), wo);
        }

        static int StarteAuf(string desktop, string pfad, string argumente, string ordner, short zeigen, Point? wo = null)
        {
            // Ein Anführungszeichen im Pfad würde ihn vorzeitig beenden, und der Rest liefe an den Prüfungen vorbei. Echte Pfade haben keins.
            if (pfad.Contains("\"")) throw new Exception("Der Pfad enthält ein Anführungszeichen. Zusätze gehören in argumente.");
            var si = new STARTUPINFO();
            si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
            si.lpDesktop = desktop;              // <- mit dem Namen des versteckten Desktops landet das Programm dort
            si.dwFlags = 1;                      // STARTF_USESHOWWINDOW
            si.wShowWindow = zeigen;
            if (wo != null) { si.dwFlags |= 4; si.dwX = wo.Value.X; si.dwY = wo.Value.Y; }      // STARTF_USEPOSITION: gleich am richtigen Platz, nicht erst über dem Spiel
            var cmd = new StringBuilder("\"" + pfad + "\"" + (string.IsNullOrEmpty(argumente) ? "" : " " + argumente));
            // Probemodus für Prüfungen: es wird nichts gestartet, also kann auch kein Fenster beim Nutzer aufgehen.
            if (Environment.GetEnvironmentVariable("GEISTERHAND_PROBE") == "1")
                throw new Exception("Probelauf: würde starten" + (desktop == null ? " (sichtbar beim Nutzer)" : " (versteckt)") + ": " + Path.GetFileName(pfad));
            PROCESS_INFORMATION pi;
            if (!CreateProcessW(null, cmd, IntPtr.Zero, IntPtr.Zero, false, CREATE_NEW_PROCESS_GROUP,
                                IntPtr.Zero, string.IsNullOrEmpty(ordner) ? null : ordner, ref si, out pi))
            {
                int nr = Marshal.GetLastWin32Error();
                throw new Exception(nr == 2 || nr == 3 ? "Das Programm \"" + pfad + "\" wurde nicht gefunden."
                                                       : "Start auf dem versteckten Bildschirm fehlgeschlagen (Windows-Fehler " + nr + ").");
            }
            int id = pi.dwProcessId;
            CloseHandle(pi.hThread); CloseHandle(pi.hProcess);
            return id;
        }

        /// <summary>Öffnet eine Seite in Edge auf dem versteckten Bildschirm (eigener Edge, getrennt vom Edge des Nutzers).</summary>
        public static string EdgeStart(string url)
        {
            string edge = EdgePfad();
            if (edge == null) throw new Exception("Microsoft Edge wurde nicht gefunden.");
            url = SichereAdresse(url, false);
            if (EdgeSichtbar())
                throw new Exception("Der Edge des versteckten Bildschirms ist gerade sichtbar beim Nutzer geöffnet, weil er sich dort selbst anmeldet. " +
                                    "Erst weitermachen, wenn er dieses Edge-Fenster geschlossen hat.");
            if (ProfilBelegt() && !Fenster().Any(IstEdge))
            {
                // Entweder schließt oder startet gerade ein Edge (kurz warten) – oder er läuft sichtbar beim Nutzer. Dann würde eine neue
                // Seite bei ihm aufgehen statt auf dem versteckten Bildschirm: nicht starten.
                var w = DateTime.UtcNow.AddSeconds(3);
                while (DateTime.UtcNow < w && ProfilBelegt() && !Fenster().Any(IstEdge)) Thread.Sleep(200);
                if (ProfilBelegt() && !Fenster().Any(IstEdge))
                    throw new Exception("Der Edge des versteckten Bildschirms läuft gerade sichtbar beim Nutzer. Erst weitermachen, wenn er dieses Edge-Fenster geschlossen hat.");
            }
            Directory.CreateDirectory(EdgeOrdner);
            if (!Program.AmSchirm) StelleWorker();      // der Arbeitsprozess hält den versteckten Bildschirm am Leben
            // Eigener Benutzerordner = eigene Edge-Instanz, die wirklich auf unserem Desktop aufgeht (sonst meldet sich nur der Edge des Nutzers).
            // --disable-gpu: ohne sichtbaren Desktop ist die weiche Darstellung verlässlicher und mit bild abgreifbar.
            // Feste Lage: Sonst nimmt Edge die gemerkte Lage vom letzten Anmeldefenster. Lag das auf einem Nebenbildschirm,
            // ging er außerhalb des Gesamtbilds auf und das Live-Bild blieb schwarz.
            var gr = Win.Bildschirm();
            string lage = "--window-position=20,10 --window-size=" + Math.Max(400, gr.Width - 40) + "," + Math.Max(300, gr.Height - 60) + " ";
            string arg = "--user-data-dir=\"" + EdgeOrdner + "\" --no-first-run --no-default-browser-check --disable-gpu " + lage +
                         "--no-service-autorun --disable-background-mode --hide-crash-restore-bubble --disable-features=Translate --new-window \"" + url + "\"";
            int pid = StarteDort(edge, arg, null);
            // Den Desktop offen halten, bis Edge sein erstes Fenster darauf hat. Sonst wird der leere Desktop zerstört,
            // sobald dieser (kurzlebige) Aufruf endet, noch ehe Edge sein Fenster anlegt.
            var bis = DateTime.UtcNow.AddSeconds(12);
            while (DateTime.UtcNow < bis)
            {
                if (Fenster().Count > 0) return "Edge auf dem versteckten Bildschirm gestartet (PID " + pid + "), Fenster ist da. Wie gewohnt mit lesen und bedienen.";
                Thread.Sleep(250);
            }
            return "Edge auf dem versteckten Bildschirm gestartet (PID " + pid + "). Das Fenster ließ noch auf sich warten – mit warten oder schirm aktion=fenster nachsehen.";
        }

        static string SichtbarDatei { get { return Path.Combine(Program.Ordner, "edge_sichtbar.txt"); } }

        static bool Lebt(int id)
        {
            try { using (var pr = System.Diagnostics.Process.GetProcessById(id)) return !pr.HasExited; } catch { return false; }
        }

        static bool IstEdge(Fenster f)
        {
            return string.Equals(f.Prozess, "msedge", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Läuft gerade ein Edge mit dem Benutzerordner des versteckten Bildschirms? Edge hält dabei die Datei "lockfile" gesperrt.
        /// (Die Prozessnummer taugt dafür nicht: Edge startet sich teils selbst neu und der erste Prozess endet sofort.)
        /// </summary>
        static bool ProfilBelegt()
        {
            string f = Path.Combine(EdgeOrdner, "lockfile");
            try
            {
                if (!File.Exists(f)) return false;
                using (new FileStream(f, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) return false;
            }
            catch (FileNotFoundException) { return false; }
            catch { return true; }
        }

        /// <summary>Läuft der Edge des versteckten Bildschirms gerade sichtbar beim Nutzer (er meldet sich dort selbst an)?</summary>
        public static bool EdgeSichtbar()
        {
            try
            {
                if (!File.Exists(SichtbarDatei)) return false;
                int id = 0;
                var z = File.ReadAllLines(SichtbarDatei);
                if (z.Length > 0) int.TryParse(z[0].Trim(), out id);
                if (id > 0 && LebtEdge(id)) return true;          // genau dieser Edge läuft noch beim Nutzer
                // Direkt nach dem Start steht die Prozessnummer noch nicht fest: den Merker in den ersten Sekunden gelten lassen.
                if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(SichtbarDatei)).TotalSeconds < 15) return true;
                // Ohne Prozessnummer: gilt, solange jemand den Benutzerordner hält und auf dem versteckten Bildschirm kein Edge läuft.
                if (id <= 0 && ProfilBelegt() && !Fenster().Any(IstEdge)) return true;
            }
            catch { }
            try { File.Delete(SichtbarDatei); } catch { }
            return false;
        }

        static bool LebtEdge(int id)
        {
            try
            {
                using (var pr = System.Diagnostics.Process.GetProcessById(id))
                    return !pr.HasExited && string.Equals(pr.ProcessName, "msedge", StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        /// <summary>Schließt den Edge auf dem versteckten Bildschirm und wartet, bis er seinen Benutzerordner freigegeben hat.</summary>
        static void EdgeSchliessen()
        {
            var pids = new HashSet<int>();
            foreach (var f in Fenster())
                if (f.Pid != 0 && string.Equals(f.Prozess, "msedge", StringComparison.OrdinalIgnoreCase)) pids.Add((int)f.Pid);
            if (pids.Count == 0) return;
            if (!Program.AmSchirm && Verbindet(200))
            {
                try { Sende("{\"w\":\"schirmzu\",\"p\":{\"prozess\":\"msedge\"}}"); } catch { }
            }
            var bis = DateTime.UtcNow.AddSeconds(4);
            while (DateTime.UtcNow < bis && pids.Any(Lebt)) Thread.Sleep(150);
            foreach (var id in pids)
            {
                try { using (var pr = System.Diagnostics.Process.GetProcessById(id)) pr.Kill(true); } catch { }
            }
            Thread.Sleep(300);
        }

        /// <summary>
        /// Öffnet den Edge des versteckten Bildschirms einmal sichtbar beim Nutzer, damit er sich selbst bei einer Website anmelden kann.
        /// Geisterhand sieht dabei weder Passwort noch Eingaben; die Anmeldung bleibt im eigenen Edge-Benutzerordner gespeichert.
        /// </summary>
        public static string EdgeZumAnmelden(string url)
        {
            string edge = EdgePfad();
            if (edge == null) throw new Exception("Microsoft Edge wurde nicht gefunden.");
            if (string.IsNullOrWhiteSpace(url)) throw new Exception("Es fehlt die Adresse der Seite, bei der sich der Nutzer anmelden will.");
            url = SichereAdresse(url, true);
            // Ist der Nutzer gerade im Vollbild (Spiel, Film), geht bei ihm gar kein Fenster auf, auch kein minimiertes:
            // Edge holt sich beim Start kurz den Fokus und reißt ihn damit aus dem Spiel.
            Win.Schutz(IntPtr.Zero, "Das Anmeldefenster zu öffnen");
            if (EdgeSichtbar()) throw new Exception("Der Edge zum Anmelden ist schon offen. Du findest ihn in der Taskleiste.");
            // Nur für Tests auf dem versteckten Bildschirm: minimiert und ohne Fokus starten.
            bool leise = Environment.GetEnvironmentVariable("GEISTERHAND_LEISE") == "1";
            EdgeSchliessen();
            // Der Merker kann fehlen (ältere Fassung, Absturz). Hält nach dem Schließen des versteckten Edge noch jemand den
            // Benutzerordner, läuft dieser Edge schon sichtbar beim Nutzer: dann kein zweites Fenster vor seine Nase setzen.
            var frei = DateTime.UtcNow.AddSeconds(3);
            while (ProfilBelegt() && DateTime.UtcNow < frei) Thread.Sleep(200);
            if (ProfilBelegt())
            {
                try { File.WriteAllText(SichtbarDatei, "0\n" + DateTime.Now.ToString("s")); } catch { }
                throw new Exception("Der Edge zum Anmelden ist schon offen. Du findest ihn in der Taskleiste.");
            }
            Directory.CreateDirectory(EdgeOrdner);
            string arg = "--user-data-dir=\"" + EdgeOrdner + "\" --no-first-run --no-default-browser-check --disable-background-mode --hide-crash-restore-bubble " +
                         "--disable-features=Translate --new-window \"" + url + "\"";
            // Welche Edge-Fenster hat der Nutzer schon? Das neue erkennen wir daran, dass es vorher nicht da war.
            var vorher = new HashSet<IntPtr>();
            foreach (var f in Win.Liste()) if (IstEdge(f)) vorher.Add(f.H);
            File.WriteAllText(SichtbarDatei, "0\n" + DateTime.Now.ToString("s"));
            StarteAuf(null, edge, arg, null, (short)(leise ? 7 : 1));
            // Auf das neue Fenster warten: seine Prozessnummer kommt in den Merker. Daran erkennt Geisterhand später sicher, ob genau
            // dieser Edge noch beim Nutzer offen ist (Edge startet sich teils selbst neu, die Nummer vom Start stimmt dann nicht).
            var bis = DateTime.UtcNow.AddSeconds(8);
            while (DateTime.UtcNow < bis)
            {
                var neu = Win.Liste().Where(f => IstEdge(f) && !vorher.Contains(f.H) && f.Klasse == "Chrome_WidgetWin_1").ToList();
                if (neu.Count > 0)
                {
                    if (leise) foreach (var f in neu) if (!f.Mini) ShowWindowAsync(f.H, 7);      // SW_SHOWMINNOACTIVE
                    try { File.WriteAllText(SichtbarDatei, neu[0].Pid + "\n" + DateTime.Now.ToString("s")); } catch { }
                    break;
                }
                Thread.Sleep(150);
            }
            return leise ? "Der Edge zum Anmelden liegt minimiert in der Taskleiste. Öffne ihn, wenn es passt, melde dich an und schließe ihn wieder."
                         : "Edge ist bei dir geöffnet. Melde dich an und schließe das Fenster wieder.";
        }

        /// <summary>Alle sichtbaren Fenster, die auf dem versteckten Desktop liegen.</summary>
        public static List<Fenster> Fenster()
        {
            var l = new List<Fenster>();
            IntPtr h = Hole(false);
            if (h == IntPtr.Zero) return l;
            EnumDesktopWindows(h, (w, p) =>
            {
                if (!Win.IsWindowVisible(w)) return true;
                var f = Win.Info(w);
                if (string.IsNullOrEmpty(f.Titel) && f.Klasse != "Chrome_WidgetWin_1") return true;
                l.Add(f);
                return true;
            }, IntPtr.Zero);
            return l;
        }

        /// <summary>
        /// Alles, was auf dem versteckten Bildschirm zu sehen ist, von vorn nach hinten: die Fenster und dazu aufgeklappte Menüs und Listen.
        /// Ohne die eigene Vollbild-Ansicht (liegt nur bei Tests dort).
        /// </summary>
        public static List<Fenster> Gemalte()
        {
            var l = new List<Fenster>();
            IntPtr h = Hole(false);
            if (h == IntPtr.Zero) return l;
            EnumDesktopWindows(h, (w, p) =>
            {
                if (!Win.IsWindowVisible(w)) return true;
                var f = Win.Info(w);
                if (f.Titel == SchirmVollbild.Titel && f.Prozess == "geisterhand") return true;
                if (string.IsNullOrEmpty(f.Titel) && f.Klasse != "Chrome_WidgetWin_1" && f.Klasse != "#32768" && f.Klasse != "ComboLBox") return true;
                l.Add(f);
                return true;
            }, IntPtr.Zero);
            return l;
        }

        /// <summary>Öffnet, was der Nutzer eingetippt hat: eine Adresse in Edge, sonst ein Programm (mit Zusätzen).</summary>
        public static string Oeffne(string t)
        {
            var oic = StringComparison.OrdinalIgnoreCase;
            string meldung;
            bool web = t.StartsWith("http://", oic) || t.StartsWith("https://", oic) || t.StartsWith("www.", oic) ||
                       (!t.Contains(" ") && !t.Contains("\\") && t.Contains(".") && !t.EndsWith(".exe", oic) && !File.Exists(t));
            if (web)
            {
                EdgeStart(t.StartsWith("http", oic) ? t : "https://" + t);
                meldung = Sprache.T("In Edge auf dem versteckten Bildschirm geöffnet.");
            }
            else
            {
                string pfad = t, arg = null;
                if (t.StartsWith("\""))
                {
                    int z = t.IndexOf('"', 1);
                    if (z > 0) { pfad = t.Substring(1, z - 1); arg = t.Substring(z + 1).Trim(); }
                }
                else if (!File.Exists(t))
                {
                    int l = t.IndexOf(' ');
                    if (l > 0) { pfad = t.Substring(0, l); arg = t.Substring(l + 1).Trim(); }
                }
                Sichere();
                StarteDort(pfad, arg, null);
                meldung = Sprache.T("Auf dem versteckten Bildschirm gestartet.");
            }
            return meldung;
        }

        /// <summary>Reicht Maus und Tastatur des Nutzers aus der Vollbild-Ansicht an den Arbeitsprozess weiter.</summary>
        public static string EingabeSenden(List<JsonObject> ereignisse)
        {
            StelleWorker();
            var a = new JsonArray();
            foreach (var e in ereignisse) a.Add(e);
            var o = JsonNode.Parse(Sende(new JsonObject { ["w"] = "eingabe", ["e"] = a }.ToJsonString(Werkzeuge.JsonOpt))) as JsonObject;
            return o == null ? "" : (string)o["t"];
        }

        /// <summary>Schließt alle Fenster, die auf dem versteckten Desktop liegen (dort läuft nur, was Geisterhand gestartet hat).</summary>
        /// <summary>Gibt es im eigenen Edge-Ordner gespeicherte Daten (Anmeldungen, Verlauf, Cookies)? Hineingesehen wird nicht.</summary>
        public static bool HatEdgeDaten { get { try { return Directory.Exists(Path.Combine(EdgeOrdner, "Default")) || Reste().Length > 0; } catch { return false; } } }

        /// <summary>Beiseite gelegte Edge-Ordner, deren Löschen beim letzten Mal nicht ganz gelang. Darin können noch Anmeldungen stecken.</summary>
        static string[] Reste() { return Directory.GetDirectories(Program.Ordner, "edge_weg_*"); }

        /// <summary>Löscht den eigenen Edge-Ordner samt Anmeldungen. Nur für den Knopf im Geisterhand-Fenster, nie als Werkzeug für die KI.</summary>
        public static string LeereEdge()
        {
            bool da = Directory.Exists(EdgeOrdner);
            if (!da && Reste().Length == 0) return Sprache.T("Es ist nichts gespeichert.");
            // Zeigt der Ordner woandershin, liegen die Daten dort. Dort löscht Geisterhand nichts, und „alles gelöscht“ wäre gelogen.
            if (da && new DirectoryInfo(EdgeOrdner).LinkTarget != null)
                throw new Exception(Sprache.T("Der Browser-Ordner ist nur eine Verknüpfung auf einen anderen Ordner. Dort löscht Geisterhand nichts: ") + EdgeOrdner);
            if (da && Offen) Aufraeumen();
            string weg = EdgeOrdner + "_weg_" + DateTime.Now.ToString("yyyyMMddHHmmss");
            Exception letzter = null;
            for (int i = 0; da && i < 20; i++)
            {
                // Erst umbenennen: Das gelingt nur, wenn kein Edge mehr darin arbeitet, und dann ist der Ordner ganz oder gar nicht weg.
                try { Directory.Move(EdgeOrdner, weg); letzter = null; break; }
                catch (Exception ex) { letzter = ex; Thread.Sleep(300); }
            }
            if (letzter != null) throw new Exception(Sprache.T("Der Edge von Geisterhand ist noch offen. Schließ ihn und versuch es noch einmal."));
            // Verknüpfungen und Junctions im Ordner entfernt Directory.Delete nur selbst, ihr Ziel bleibt unberührt.
            foreach (string rest in Reste())
                for (int i = 0; ; i++)
                {
                    try { Directory.Delete(rest, true); break; }
                    catch (DirectoryNotFoundException) { break; }
                    catch (Exception ex) { if (i >= 10) throw new Exception(Sprache.T("Nicht alles ließ sich löschen. Übrig ist dieser Ordner: ") + rest + " (" + ex.Message + ")"); Thread.Sleep(300); }
                }
            return Sprache.T("Alle Anmeldungen und Browserdaten von Geisterhand sind gelöscht.");
        }

        public static string Aufraeumen()
        {
            int vorher = Fenster().Count;
            if (vorher == 0) return "Auf dem versteckten Bildschirm läuft gerade nichts.";
            // Erst höflich: der Arbeitsprozess schließt alle Fenster wie mit einem Klick aufs X und wartet kurz.
            if (!Program.AmSchirm)
            {
                try { StelleWorker(); Sende("{\"w\":\"schirmzu\",\"p\":{}}"); } catch { }
            }
            // Was dann noch ein Fenster zeigt (zum Beispiel eine Rückfrage "Speichern?"), wird beendet.
            var pids = new HashSet<int>();
            foreach (var f in Fenster())
                if (f.Pid != 0 && f.Pid != (uint)Environment.ProcessId) pids.Add((int)f.Pid);
            foreach (var id in pids)
            {
                try { using (var pr = System.Diagnostics.Process.GetProcessById(id)) pr.Kill(true); }
                catch { }
            }
            // Der Bildschirm ist leer: auch den Arbeitsprozess beenden, dann ist er ganz aus.
            if (!Program.AmSchirm)
            {
                try { if (Verbindet(200)) Sende("{\"w\":\"ende\",\"p\":{}}"); } catch { }
            }
            return vorher + " Fenster auf dem versteckten Bildschirm geschlossen.";
        }

        // ----------------------------------------------------------------------------------------------------
        // Arbeitsprozess auf dem versteckten Bildschirm. UIA und Fensternachrichten sind an den Desktop gebunden,
        // auf dem der Thread läuft: nur ein Prozess, der selbst auf dem versteckten Desktop läuft, kann dessen
        // Fenster lesen und bedienen. Der Hauptprozess (auf dem Desktop des Nutzers) reicht solche Aufträge
        // über eine Leitung (Named Pipe, desktop-übergreifend) an diesen Arbeitsprozess weiter.
        // ----------------------------------------------------------------------------------------------------

        /// <summary>Läuft dieser Aufruf (nr oder fenster) auf dem versteckten Bildschirm und muss weitergereicht werden?</summary>
        public static bool Betrifft(Dictionary<string, string> p)
        {
            if (Program.AmSchirm) return false;                 // wir sind schon der Arbeitsprozess
            if (p.TryGetValue("schirm", out var sv) && (sv == "true" || sv == "1" || sv == "ja")) return true;
            int nr = Admin.Nummer(p, "nr"), ur = Admin.Nummer(p, "unter");
            if (nr > Refs.BasisSchirm && nr <= Refs.BasisAdmin) return true;
            if (ur > Refs.BasisSchirm && ur <= Refs.BasisAdmin) return true;
            if (p.TryGetValue("fenster", out var spec) && !string.IsNullOrWhiteSpace(spec))
            {
                spec = spec.Trim();
                if (!Offen) return false;
                var hidden = Fenster();
                if (spec.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && long.TryParse(spec.Substring(2),
                        System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var hv))
                    return hidden.Any(f => f.H == (IntPtr)hv);
                // Name/Titel: nur weiterreichen, wenn der Treffer eindeutig auf dem versteckten Bildschirm liegt und nicht zugleich beim Nutzer.
                bool imSchirm = hidden.Any(f => Treffer(f, spec));
                bool beimNutzer = Win.Liste().Any(f => !hidden.Any(h => h.H == f.H) && Treffer(f, spec));
                return imSchirm && !beimNutzer;
            }
            return false;
        }

        static bool Treffer(Fenster f, string spec)
        {
            return (f.Titel != null && f.Titel.IndexOf(spec, StringComparison.OrdinalIgnoreCase) >= 0)
                || (f.Prozess != null && f.Prozess.IndexOf(spec, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        /// <summary>Reicht einen Werkzeugaufruf an den Arbeitsprozess auf dem versteckten Bildschirm weiter (startet ihn bei Bedarf).</summary>
        public static Ergebnis AnWorker(string werkzeug, Dictionary<string, string> p)
        {
            StelleWorker();
            string kennung = Guid.NewGuid().ToString("N");
            var anfrage = new JsonObject { ["w"] = werkzeug, ["id"] = kennung };
            var po = new JsonObject();
            foreach (var kv in p) po[kv.Key] = kv.Value;
            anfrage["p"] = po;
            // Reißt die Verbindung ab, nachdem ein bedienender Auftrag schon beim Arbeitsprozess war, ist offen, ob er noch ausgeführt wurde.
            var wk = Werkzeuge.Finde(werkzeug);
            bool wirkt = wk != null && wk.Wirkt;
            bool raus = false;
            var uhr = System.Diagnostics.Stopwatch.StartNew();
            string antwort = null;
            try { antwort = Sende(anfrage.ToJsonString(Werkzeuge.JsonOpt), out raus, kennung); }
            catch (Exception) when (raus) { }          // Leitung abgerissen: unten wird daraus „ungewiss“ oder „nicht geantwortet“
            if (antwort == null && wirkt)
            {
                string t = "Ungewiss: Der versteckte Bildschirm hat nicht mehr geantwortet, nachdem der Auftrag schon dort war." + Werkzeuge.UngewissHinweis;
                Program.Log("UNGEWISS " + werkzeug + " → keine Antwort vom versteckten Bildschirm");
                Verlauf.Schreibe(werkzeug, p, IntPtr.Zero, false, uhr.ElapsedMilliseconds, t, null, null);
                return new Ergebnis { Fehler = true, Text = Fehlerhilfe.Ergaenze(t, true) };
            }
            if (antwort == null) antwort = KeineAntwort;
            var o = JsonNode.Parse(antwort) as JsonObject;
            var e = new Ergebnis { Text = (string)(o["t"] ?? ""), Fehler = o["f"] != null && (bool)o["f"] };
            if (o["b"] != null) { try { e.Bild = Convert.FromBase64String((string)o["b"]); } catch { } }
            return e;
        }

        static string ExePfad()
        {
            try { return System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName; }
            catch { return Path.Combine(AppContext.BaseDirectory, "geisterhand.exe"); }
        }

        /// <summary>Sorgt dafür, dass der Arbeitsprozess läuft. Er hält den versteckten Bildschirm am Leben, auch wenn gerade kein Fenster darauf liegt.</summary>
        public static void Sichere() { if (!Program.AmSchirm) StelleWorker(); }

        static bool versionGeprueft;

        static void StelleWorker()
        {
            if (Verbindet(200))
            {
                if (versionGeprueft) return;
                // Läuft noch ein Arbeitsprozess aus einer älteren Version (nach einem Update)? Dann beenden und frisch starten.
                try
                {
                    var o = JsonNode.Parse(Sende("{\"w\":\"version\",\"p\":{}}")) as JsonObject;
                    if (o != null && (string)o["t"] == Program.Version) { versionGeprueft = true; return; }
                    Sende("{\"w\":\"ende\",\"p\":{}}");
                }
                catch { }
                var weg = DateTime.UtcNow.AddSeconds(3);
                while (DateTime.UtcNow < weg && Verbindet(100)) Thread.Sleep(100);
                if (Verbindet(100)) { versionGeprueft = true; return; }      // lässt sich nicht ablösen: weiter mit dem vorhandenen
            }
            // Mit der eigenen Version: Liegt am Platz der exe inzwischen eine neuere, hört auch deren Arbeitsprozess auf unsere Leitung.
            StarteDort(ExePfad(), "schirmdienst " + Program.Version, null);         // startet den Arbeitsprozess auf dem versteckten Bildschirm
            var bis = DateTime.UtcNow.AddSeconds(10);
            while (DateTime.UtcNow < bis) { if (Verbindet(200)) { versionGeprueft = true; return; } Thread.Sleep(150); }
            throw new Exception("Der Arbeitsprozess auf dem versteckten Bildschirm ließ sich nicht erreichen.");
        }

        static bool Verbindet(int ms)
        {
            try { using (var c = new NamedPipeClientStream(".", Rohr, PipeDirection.InOut, PipeOptions.CurrentUserOnly)) { c.Connect(ms); return true; } }
            catch { return false; }
        }

        const string KeineAntwort = "{\"t\":\"Der Arbeitsprozess hat nicht geantwortet.\",\"f\":true}";

        static string Sende(string anfrage)
        {
            bool raus;
            return Sende(anfrage, out raus) ?? KeineAntwort;
        }

        /// <summary>raus = der Auftrag ist schon beim Arbeitsprozess angekommen. Rückgabe null = die Leitung ging zu, bevor eine Antwort kam.</summary>
        static string Sende(string anfrage, out bool raus, string kennung = null)
        {
            raus = false;
            using (var c = new NamedPipeClientStream(".", Rohr, PipeDirection.InOut, PipeOptions.CurrentUserOnly))
            {
                c.Connect(20000);
                var w = new StreamWriter(c, new UTF8Encoding(false)) { AutoFlush = true };
                var r = new StreamReader(c, new UTF8Encoding(false));
                w.WriteLine(anfrage);
                raus = true;
                string zeile;
                if (kennung == null) zeile = r.ReadLine();
                else
                {
                    // Nimmt die KI-Anwendung den Auftrag zurück, erfährt es der Arbeitsprozess über eine zweite Leitung und antwortet dann sofort.
                    var lesen = r.ReadLineAsync();
                    bool gesagt = false;
                    while (System.Threading.Tasks.Task.WaitAny(new System.Threading.Tasks.Task[] { lesen }, 100) < 0)
                        if (Program.Abbruch && !gesagt)
                        {
                            try { Sende("{\"w\":\"abbruch\",\"p\":{\"id\":\"" + kennung + "\"}}"); gesagt = true; } catch { }      // nicht zugestellt: gleich noch einmal
                        }
                    zeile = lesen.GetAwaiter().GetResult();
                }
                return string.IsNullOrEmpty(zeile) ? null : zeile;
            }
        }

        /// <summary>
        /// Holt Fenster ins Bild, die ganz außerhalb des versteckten Bildschirms liegen (etwa weil sich ein Programm die Lage auf einem
        /// Nebenbildschirm gemerkt hat). Winzige Hilfsfenster bleiben, wo sie sind. Rückgabe: true, wenn etwas verschoben wurde.
        /// </summary>
        static bool HoleInsBild(List<Fenster> fs, Size gr)
        {
            bool bewegt = false;
            foreach (var f in fs)
            {
                if (f.Mini || f.R.Right - f.R.Left < 200 || f.R.Bottom - f.R.Top < 100) continue;
                if (f.R.Right > 0 && f.R.Bottom > 0 && f.R.Left < gr.Width && f.R.Top < gr.Height) continue;
                if (Win.SetWindowPos(f.H, IntPtr.Zero, 20, 10, 0, 0, 0x0001 | 0x0004 | 0x0010)) bewegt = true;      // Größe, Reihenfolge und Fokus bleiben
            }
            return bewegt;
        }

        /// <summary>Der sichtbare Teil eines Fensters (ohne den unsichtbaren Greifrand). false, wenn das Fenster keinen solchen Rand hat.</summary>
        static bool Sichtbar(Fenster f, out RECT s)
        {
            bool ok = DwmRahmen(f.H, 9, out s, 16) == 0 && s.Right > s.Left && s.Bottom > s.Top &&
                s.Left >= f.R.Left && s.Top >= f.R.Top && s.Right <= f.R.Right && s.Bottom <= f.R.Bottom &&
                (s.Left != f.R.Left || s.Right != f.R.Right || s.Bottom != f.R.Bottom);
            if (!ok && (FensterStil(f.H, -16).ToInt64() & 0x00040000) != 0 && !IsZoomed(f.H))
            {
                // Auf dem versteckten Bildschirm kennt Windows den sichtbaren Rahmen nicht: Greifrand größenveränderlicher Fenster selbst abziehen.
                int rand = Math.Max(0, Metrik(32) + Metrik(92) - 1);
                s = new RECT { Left = f.R.Left + rand, Top = f.R.Top, Right = f.R.Right - rand, Bottom = f.R.Bottom - rand };
                ok = s.Right > s.Left && s.Bottom > s.Top;
            }
            return ok;
        }

        /// <summary>
        /// Liegt der Punkt auf dem Rand, an dem man das Fenster größer und kleiner zieht? Rückgabe wie bei Windows: 10 links, 11 rechts, 12 oben,
        /// 13 oben links, 14 oben rechts, 15 unten, 16 unten links, 17 unten rechts; 0 = nein. Greift ein paar Punkte innen und außen am sichtbaren Rand.
        /// </summary>
        public static int Rand(Fenster f, POINT p)
        {
            if ((FensterStil(f.H, -16).ToInt64() & 0x00040000) == 0 || IsZoomed(f.H)) return 0;
            RECT s;
            if (!Sichtbar(f, out s)) s = f.R;
            const int innen = 5, ecke = 18;
            bool l = p.X < s.Left + innen, r = p.X >= s.Right - innen, o = p.Y < s.Top + innen, u = p.Y >= s.Bottom - innen;
            if (!l && !r && !o && !u) return 0;
            bool nl = p.X < s.Left + ecke, nr = p.X >= s.Right - ecke, no = p.Y < s.Top + ecke, nu = p.Y >= s.Bottom - ecke;
            if (no && nl) return 13;
            if (no && nr) return 14;
            if (nu && nl) return 16;
            if (nu && nr) return 17;
            return l ? 10 : r ? 11 : o ? 12 : 15;
        }

        /// <summary>
        /// Gesamtbild des versteckten Bildschirms, wie ein Foto von einem Monitor: alle Fenster an ihrem Platz auf dem gemalten Schreibtisch.
        /// Läuft im Arbeitsprozess (nur der kann die Fenster dort fotografieren).
        /// </summary>
        public static byte[] DesktopBild(int maxBreite, out int anzahl, bool fuerKi = false)
        {
            var gr = Win.Bildschirm();
            var fs = Gemalte();
            if (HoleInsBild(fs, gr)) { Thread.Sleep(150); fs = Gemalte(); }
            if (fuerKi) Sperre.Verdecke(fs);
            anzahl = 0;
            using (var leinwand = new Bitmap(gr.Width, gr.Height, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(leinwand))
                {
                    g.Clear(Color.FromArgb(0x12, 0x15, 0x1C));
                    try { Schreibtisch.Male(g, gr, fs); } catch (Exception ex) { Program.Log("Schreibtisch nicht gemalt: " + ex.Message); }
                    for (int i = fs.Count - 1; i >= 0; i--)          // von hinten nach vorn, damit das vorderste Fenster oben liegt
                    {
                        var f = fs[i];
                        if (f.Mini) continue;
                        if (fuerKi && (f.Titel == "‹gesperrt›" || Sperre.GiltBesitzer(f.H)))      // die KI sieht statt des Fensters nur eine graue Fläche
                        {
                            g.FillRectangle(Brushes.DimGray, f.R.Left, f.R.Top, f.R.Right - f.R.Left, f.R.Bottom - f.R.Top);
                            continue;
                        }
                        try
                        {
                            using (var b = Win.Aufnahme(f.H))
                            {
                                RECT s;
                                bool ok = Sichtbar(f, out s);
                                if (ok)
                                    g.DrawImage(b, new Rectangle(s.Left, s.Top, s.Right - s.Left, s.Bottom - s.Top),
                                                new Rectangle(s.Left - f.R.Left, s.Top - f.R.Top, s.Right - s.Left, s.Bottom - s.Top), GraphicsUnit.Pixel);
                                else g.DrawImageUnscaled(b, f.R.Left, f.R.Top);
                            }
                            if (f.Klasse != "#32768" && f.Klasse != "ComboLBox") anzahl++;
                        }
                        catch { }
                    }
                }
                Bitmap aus = leinwand;
                if (maxBreite > 0 && leinwand.Width > maxBreite)
                {
                    int h = Math.Max(1, (int)((long)leinwand.Height * maxBreite / leinwand.Width));
                    aus = new Bitmap(maxBreite, h, PixelFormat.Format32bppRgb);
                    using (var g = Graphics.FromImage(aus))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.DrawImage(leinwand, 0, 0, maxBreite, h);
                    }
                }
                try
                {
                    using (var ms = new MemoryStream())
                    {
                        var enc = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);
                        using (var ep = new EncoderParameters(1))
                        {
                            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 82L);
                            aus.Save(ms, enc, ep);
                        }
                        return ms.ToArray();
                    }
                }
                finally { if (!ReferenceEquals(aus, leinwand)) aus.Dispose(); }
            }
        }

        /// <summary>
        /// Für die Anzeige im Geisterhand-Fenster: holt das Gesamtbild vom Arbeitsprozess. Gibt null zurück, wenn es den
        /// versteckten Bildschirm gerade nicht gibt (er wird dafür nicht eigens angelegt).
        /// </summary>
        public static byte[] BildHolen(int maxBreite, out int anzahl, bool nurWennDa = false, bool fuerKi = false)
        {
            anzahl = 0;
            if (Program.AmSchirm) return DesktopBild(maxBreite, out anzahl, fuerKi);
            if (!Offen) return null;
            if (nurWennDa && !Verbindet(200)) return null;      // leerer Bildschirm, der gerade ausgeht: nicht wieder anwerfen
            StelleWorker();
            var anfrage = new JsonObject { ["w"] = "schirmbild", ["p"] = new JsonObject { ["max"] = maxBreite.ToString(), ["ki"] = fuerKi ? "1" : "0" } };
            var o = JsonNode.Parse(Sende(anfrage.ToJsonString(Werkzeuge.JsonOpt))) as JsonObject;
            if (o == null || o["b"] == null) return null;
            if (o["n"] != null) anzahl = (int)o["n"];
            return Convert.FromBase64String((string)o["b"]);
        }

        static DateTime letzterAuftrag = DateTime.UtcNow;
        static readonly object werkzeugSperre = new object();

        /// <summary>Der Dauerlauf des Arbeitsprozesses: nimmt Aufträge über die Leitung an und führt sie auf dem versteckten Bildschirm aus.</summary>
        public static void Dienst(string version)
        {
            if (!string.IsNullOrEmpty(version)) { fuerVersion = version; Rohr = "geisterhand-schirm-" + version; }
            // Nur ein Arbeitsprozess je Leitung. Ohne das sammelten sich nach Versionswechseln Dutzende an.
            bool erster;
            var einer = new Mutex(true, "Geisterhand.Schirmdienst." + fuerVersion, out erster);
            if (!erster) { Program.Log("Schirmdienst läuft schon: doppelten Start beendet"); return; }
            GC.KeepAlive(einer);
            Program.AmSchirm = true;                 // hier gilt kein Vollbild-Schutz und keine Fokus-Wache – der Desktop ist ohnehin unsichtbar
            Verlauf.Quelle = "schirm";
            Refs.Basis = Refs.BasisSchirm;
            Refs.InDatei = false;                    // eigene Nummern im Arbeitsspeicher, getrennt vom Hauptprozess
            Hole(false);                             // eigener Griff auf den Bildschirm: er bleibt, solange dieser Prozess läuft
            Program.Log("=== Schirmdienst gestartet auf dem versteckten Bildschirm");
            Bildquelle.Starte(fuerVersion);
            for (int i = 0; i < 4; i++)              // vier Leitungen: das Bild fürs Fenster stockt nicht, während ein Werkzeug wartet
            {
                var t = new Thread(Leitung) { IsBackground = true };
                t.Start();
            }
            while (true)
            {
                Thread.Sleep(30000);
                // Liegt hier seit zehn Minuten nichts mehr und kam kein Auftrag: Arbeitsprozess beenden.
                try { GC.KeepAlive(einer); if (laufend == null && Fenster().Count == 0 && (DateTime.UtcNow - letzterAuftrag).TotalMinutes > 10) { Program.Log("=== Schirmdienst beendet (nichts mehr zu tun)"); Environment.Exit(0); } }
                catch { }
            }
        }

        static volatile string letzteStoerung;

        /// <summary>Kennung des Auftrags, der gerade läuft (für einen Abbruch). null = es läuft keiner.</summary>
        static volatile string laufend;
        /// <summary>Abgebrochene Aufträge, die noch hinter einem anderen warten: Sie dürfen später nicht doch noch laufen.</summary>
        static readonly HashSet<string> vorab = new HashSet<string>();
        static readonly object standSperre = new object();
        static DateTime stoerungZeit;

        static void Leitung()
        {
            while (true)
            {
                try
                {
                    using (var s = new NamedPipeServerStream(Rohr, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly))
                    {
                        s.WaitForConnection();
                        var r = new StreamReader(s, new UTF8Encoding(false));
                        var w = new StreamWriter(s, new UTF8Encoding(false)) { AutoFlush = true };
                        string zeile = r.ReadLine();
                        if (string.IsNullOrEmpty(zeile)) continue;      // nur ein Erreichbarkeits-Test
                        var o = JsonNode.Parse(zeile) as JsonObject;
                        string name = (string)o["w"];
                        if (name != "schirmbild" && name != "version") letzterAuftrag = DateTime.UtcNow;      // Zusehen allein hält den leeren Bildschirm nicht wach
                        var p = Werkzeuge.AusJson(o["p"] as JsonObject);
                        var antwort = new JsonObject();
                        if (name == "schirmbild")
                        {
                            int max = 1200, n;
                            string mv;
                            if (p.TryGetValue("max", out mv)) int.TryParse(mv, out max);
                            antwort["b"] = Convert.ToBase64String(DesktopBild(max, out n, p.TryGetValue("ki", out mv) && mv == "1"));
                            antwort["n"] = n;
                            antwort["t"] = "";
                            antwort["f"] = false;
                        }
                        else if (name == "eingabe")
                        {
                            antwort["t"] = Eingabe.Verarbeite(o["e"] as JsonArray ?? new JsonArray());
                            antwort["f"] = false;
                        }
                        else if (name == "abbruch")
                        {
                            string wen;
                            if (p.TryGetValue("id", out wen))
                                lock (standSperre)
                                {
                                    if (wen == laufend) Program.Abbruch = true;
                                    else { if (vorab.Count >= 100) vorab.Clear(); vorab.Add(wen); }
                                }
                            antwort["t"] = "";
                            antwort["f"] = false;
                        }
                        else if (name == "version")
                        {
                            antwort["t"] = fuerVersion;
                            antwort["f"] = false;
                        }
                        else if (name == "ende")
                        {
                            antwort["t"] = "";
                            antwort["f"] = false;
                            w.WriteLine(antwort.ToJsonString(Werkzeuge.JsonOpt));
                            Program.Log("=== Schirmdienst beendet (auf Anforderung)");
                            Environment.Exit(0);
                        }
                        else if (name == "schirmzu")
                        {
                            // Alle Fenster höflich schließen (wie ein Klick aufs X) und kurz warten, bis sie weg sind.
                            string nur;
                            p.TryGetValue("prozess", out nur);
                            Func<Fenster, bool> gemeint = f => nur == null || string.Equals(f.Prozess, nur, StringComparison.OrdinalIgnoreCase);
                            foreach (var f in Fenster().Where(gemeint)) Win.PostMessageW(f.H, 0x0010, IntPtr.Zero, IntPtr.Zero);
                            var bis = DateTime.UtcNow.AddMilliseconds(2500);
                            while (DateTime.UtcNow < bis && Fenster().Any(gemeint)) Thread.Sleep(120);
                            antwort["t"] = "";
                            antwort["f"] = false;
                        }
                        else
                        {
                            var wk = Werkzeuge.Finde(name);
                            if (wk == null) { antwort["t"] = "Unbekanntes Werkzeug: " + name; antwort["f"] = true; }
                            else
                            {
                                Ergebnis e;
                                lock (werkzeugSperre)
                                {
                                    string id = (string)o["id"] ?? "";
                                    bool weg;
                                    lock (standSperre) { weg = vorab.Remove(id); Program.Abbruch = false; laufend = id; }
                                    try
                                    {
                                        e = weg ? new Ergebnis { Fehler = true, Text = Fehlerhilfe.Ergaenze("Abgebrochen, bevor es losging: Die KI-Anwendung hat diesen Auftrag zurückgenommen.", false) }
                                                : Werkzeuge.Aufruf(wk, p);
                                    }
                                    finally { lock (standSperre) { laufend = null; Program.Abbruch = false; } }
                                }      // Werkzeuge nacheinander, Bilder dürfen nebenher laufen
                                antwort["t"] = e.Text;
                                antwort["f"] = e.Fehler;
                                if (e.Bild != null) antwort["b"] = Convert.ToBase64String(e.Bild);
                            }
                        }
                        w.WriteLine(antwort.ToJsonString(Werkzeuge.JsonOpt));
                    }
                }
                catch (Exception ex)
                {
                    // Dieselbe Störung nur einmal je Minute aufschreiben und länger warten: Sonst füllt eine Dauerstörung die Platte.
                    if (ex.Message != letzteStoerung || (DateTime.UtcNow - stoerungZeit).TotalSeconds > 60) { letzteStoerung = ex.Message; stoerungZeit = DateTime.UtcNow; Program.Log("Schirmdienst-Fehler: " + ex.Message); }
                    Thread.Sleep(1000);
                }
            }
        }
    }
}
