// Admin-Modus: Programme mit Admin-Rechten bedienen. Nur der Nutzer schaltet ihn im Geisterhand-Fenster ein, befristet, von Haus aus aus.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;

namespace Geisterhand
{
    /// <summary>
    /// Windows lässt ein normales Programm keine Fenster von Admin-Programmen steuern. Im Admin-Modus läuft deshalb ein zweiter Geisterhand-Prozess
    /// mit Admin-Rechten, gestartet vom Nutzer über die Windows-Abfrage. Er nimmt nur Lesen und Bedienen an, keine Programmstarts.
    /// </summary>
    static class Admin
    {
        public const int Minuten = 60;

        static string BisDatei { get { return Path.Combine(Program.Ordner, "admin_bis"); } }

        /// <summary>So viele Minuten bleibt der Admin-Modus noch an (nur zur Anzeige, abgeschaltet wird im Admin-Prozess selbst). -1 = unbekannt.</summary>
        public static int NochMinuten
        {
            get
            {
                try
                {
                    var bis = DateTime.Parse(File.ReadAllText(BisDatei), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);
                    double m = (bis - DateTime.UtcNow).TotalMinutes;
                    return m < 0 || m > Minuten ? -1 : (int)Math.Ceiling(m);
                }
                catch { return -1; }
            }
        }
        const string Rohr = "geisterhand-admin-" + Program.Version;
        static readonly HashSet<string> Erlaubt = new HashSet<string> { "lesen", "text", "druecken", "schreiben", "tasten", "klick", "rollen", "bild", "fensteraktion", "menue" };

        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(uint recht, bool erben, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool OpenProcessToken(IntPtr p, uint recht, out IntPtr token);
        [DllImport("advapi32.dll", SetLastError = true)] static extern bool GetTokenInformation(IntPtr token, int art, out int wert, int laenge, out int zurueck);
        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetNamedPipeClientProcessId(IntPtr rohr, out uint pid);

        public static bool SelbstAdmin { get { try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; } } }

        /// <summary>Läuft das Programm hinter diesem Fenster mit Admin-Rechten (und Geisterhand nicht)?</summary>
        public static bool Betrifft(IntPtr h)
        {
            if (h == IntPtr.Zero || SelbstAdmin) return false;
            uint pid;
            Win.GetWindowThreadProcessId(h, out pid);
            if (pid == 0) return false;
            IntPtr p = OpenProcess(0x1000, false, pid), t = IntPtr.Zero;
            if (p == IntPtr.Zero) return Marshal.GetLastWin32Error() == 5;
            try
            {
                if (!OpenProcessToken(p, 8, out t)) return Marshal.GetLastWin32Error() == 5;      // Zugriff verweigert: höhere Rechte als wir
                int an, n;
                return GetTokenInformation(t, 20, out an, 4, out n) && an != 0;
            }
            finally { if (t != IntPtr.Zero) CloseHandle(t); CloseHandle(p); }
        }

        /// <summary>
        /// Eine Elementnummer genau so gelesen, wie die Werkzeuge sie lesen (auch „60001.0“). Läse diese Stelle anders, ginge der Auftrag
        /// an ein anderes Fenster als das hier geprüfte. 0 = keine.
        /// </summary>
        public static int Nummer(Dictionary<string, string> p, string k)
        {
            string v;
            double d;
            if (!p.TryGetValue(k, out v) || !double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) return 0;
            return d >= 1 && d < int.MaxValue ? (int)d : 0;
        }

        /// <summary>Das Fenster, um das es in diesem Aufruf geht (Zero, wenn sich das hier nicht klären lässt – dann meldet es das Werkzeug selbst).</summary>
        static IntPtr Ziel(Dictionary<string, string> p)
        {
            string v;
            foreach (var k in new[] { "nr", "unter" })
            {
                int nr = Nummer(p, k);
                if (nr > 0) { try { return (IntPtr)Refs.Hole(nr).Hwnd; } catch { return IntPtr.Zero; } }
            }
            if (p.TryGetValue("fenster", out v) && !string.IsNullOrWhiteSpace(v)) { try { return Win.Finde(v); } catch { } }
            return IntPtr.Zero;
        }

        /// <summary>Gibt das Ergebnis zurück, wenn der Auftrag ein Admin-Programm betrifft; sonst null (dann macht es dieser Prozess selbst).</summary>
        public static Ergebnis Vielleicht(string werkzeug, Dictionary<string, string> p)
        {
            if (Program.AmAdmin || Program.AmSchirm || !Erlaubt.Contains(werkzeug)) return null;
            bool nummer = false;
            foreach (var k in new[] { "nr", "unter" }) if (Nummer(p, k) > Refs.BasisAdmin) nummer = true;
            if (!nummer && !Betrifft(Ziel(p))) return null;
            // Zwischen zwei Aufträgen legt der Admin-Prozess seine Leitung neu an. Ist sie gerade nicht da, kurz nachfragen statt gleich „aus“ zu melden.
            for (int i = 0; i < 12 && !An; i++) Thread.Sleep(80);
            if (!An) throw new Exception("Dieses Programm läuft als Administrator. Windows lässt Geisterhand dort nicht heran, solange der Admin-Modus aus ist.");
            var po = new JsonObject();
            foreach (var kv in p) po[kv.Key] = kv.Value;
            string zeile;
            using (var c = new NamedPipeClientStream(".", Rohr, PipeDirection.InOut))
            {
                c.Connect(5000);
                if (!EchterDienst(c)) throw new Exception("Am Admin-Anschluss meldet sich ein fremdes Programm. Es wurde nichts übergeben.");
                var w = new StreamWriter(c, new UTF8Encoding(false)) { AutoFlush = true };
                var r = new StreamReader(c, new UTF8Encoding(false));
                w.WriteLine(new JsonObject { ["w"] = werkzeug, ["p"] = po }.ToJsonString(Werkzeuge.JsonOpt));
                Program.Unterwegs = true;
                zeile = r.ReadLine();
            }
            var o = string.IsNullOrEmpty(zeile) ? null : JsonNode.Parse(zeile) as JsonObject;
            if (o == null) throw new Exception("Der Admin-Prozess hat nicht geantwortet.");
            Program.Unterwegs = false;
            var e = new Ergebnis { Text = (string)o["t"] ?? "", Fehler = o["f"] != null && (bool)o["f"] };
            if (o["b"] != null) e.Bild = Convert.FromBase64String((string)o["b"]);
            return e;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool WaitNamedPipeW(string name, uint ms);

        public static bool An
        {
            // Nur nachsehen, nicht verbinden: File.Exists würde die einzige Leitung belegen und den nächsten Auftrag stören.
            get { return WaitNamedPipeW(@"\\.\pipe\" + Rohr, 1) || Marshal.GetLastWin32Error() == 121; }
        }

        /// <summary>Vom Nutzer im Fenster ausgelöst. Windows fragt nach; ohne sein Ja passiert nichts.</summary>
        public static void Einschalten()
        {
            using (Process.Start(new ProcessStartInfo { FileName = Environment.ProcessPath, Arguments = "admindienst " + Environment.ProcessId, Verb = "runas", UseShellExecute = true })) { }
            Program.Log("=== Admin-Modus vom Nutzer angefordert");
        }

        /// <summary>Wird beim Ausschalten berührt. Jeder Admin-Prozess achtet darauf, auch einer aus einer anderen Version, den die Leitung nicht erreicht.</summary>
        static string AusDatei { get { return Path.Combine(Program.Ordner, "admin_aus"); } }

        public static void Ausschalten()
        {
            bool gesagt = false;
            try { File.WriteAllText(AusDatei, DateTime.UtcNow.ToString("o")); gesagt = true; } catch { }
            try { SageEnde(); }
            catch when (gesagt) { }                                      // über die Datei geht er trotzdem aus, spätestens nach einer Sekunde
        }

        static void SageEnde()
        {
            using (var c = new NamedPipeClientStream(".", Rohr, PipeDirection.InOut))
            {
                c.Connect(1500);
                var w = new StreamWriter(c, new UTF8Encoding(false)) { AutoFlush = true };
                w.WriteLine("{\"w\":\"ende\"}");
                new StreamReader(c).ReadLine();
            }
        }

        /// <summary>
        /// Ist der Datenordner ein echter Ordner mit echten Dateien? Er gehört dem Nutzer, jedes seiner Programme darf darin schreiben. Eine
        /// Verknüpfung dort würde den Admin-Prozess dazu bringen, sein Protokoll in fremde Systemdateien zu schreiben.
        /// </summary>
        static bool OrdnerEcht()
        {
            try
            {
                var o = new DirectoryInfo(Program.Ordner);
                if (IstLink(o)) return false;
                foreach (var f in o.GetFileSystemInfos()) if (IstLink(f)) return false;
                return true;
            }
            catch { return false; }
        }

        static DateTime AusZeit() { try { return File.GetLastWriteTimeUtc(AusDatei); } catch { return DateTime.MinValue; } }

        static bool IstLink(FileSystemInfo f) { return (f.Attributes & FileAttributes.ReparsePoint) != 0 && f.LinkTarget != null; }

        /// <summary>Der Dauerlauf mit Admin-Rechten. Endet von selbst nach einer Stunde.</summary>
        public static int Dienst(string fenster)
        {
            // Ohne das Geisterhand-Fenster, aus dem er eingeschaltet wurde, gibt es keinen Admin-Modus: Geht es zu oder kommt eine neue Version, endet er mit.
            Process herr = null;
            try { int pid; if (int.TryParse(fenster, out pid)) herr = Process.GetProcessById(pid); if (herr != null && !string.Equals(herr.MainModule.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) herr = null; } catch { herr = null; }
            if (herr == null) { Program.Log("Admin-Prozess ohne Geisterhand-Fenster gestartet: beendet"); return 1; }
            if (!SelbstAdmin) { Program.Log("Admin-Prozess ohne Admin-Rechte gestartet: beendet"); return 1; }
            if (!OrdnerEcht())
            {
                System.Windows.Forms.MessageBox.Show(Sprache.T("Der Admin-Modus bleibt aus: Im Datenordner von Geisterhand liegt eine Verknüpfung, die dort nicht hingehört.") + "\n\n" + Program.Ordner, "Geisterhand");
                return 4;
            }
            // Nur ein Admin-Prozess: Ein zweiter würde warten und nach dem Ausschalten die Leitung übernehmen, der Admin-Modus wäre dann heimlich wieder an.
            bool erster;
            Mutex einer;
            try { einer = new Mutex(true, "Geisterhand.Admindienst." + Program.Version, out erster); } catch { return 2; }
            if (!erster) { Program.Log("Admin-Modus läuft schon: doppelten Start beendet"); return 2; }
            Program.AmAdmin = true;
            Refs.InDatei = false;
            Refs.Basis = Refs.BasisAdmin;
            Verlauf.Quelle = "admin";
            Program.Log("=== Admin-Modus AN für " + Minuten + " Minuten");
            var bis = DateTime.UtcNow.AddMinutes(Minuten);
            var uhr = Stopwatch.StartNew();
            try { File.WriteAllText(BisDatei, bis.ToString("o")); } catch { }
            // Nach der Uhrzeit und nach der Stoppuhr, was zuerst kommt: Ein einziges langes Sleep bliebe im Ruhezustand stehen, und der Admin-Modus
            // wäre am nächsten Morgen noch an. Die Stoppuhr zählt, falls jemand die Uhr zurückstellt.
            DateTime ausVorher = AusZeit();
            new Thread(() =>
            {
                string warum = "Zeit abgelaufen";
                while (DateTime.UtcNow < bis && uhr.Elapsed.TotalMinutes < Minuten)
                {
                    bool weg;
                    try { weg = herr.WaitForExit(1000); } catch { weg = true; }      // im Zweifel aus
                    if (weg) { warum = "Geisterhand wurde geschlossen"; break; }
                    if (AusZeit() != ausVorher) { warum = "ausgeschaltet"; break; }
                }
                Program.Log("=== Admin-Modus AUS (" + warum + ")");
                Environment.Exit(0);
            }) { IsBackground = true }.Start();
            var schutz = new PipeSecurity();
            schutz.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.ReadWrite | PipeAccessRights.CreateNewInstance, AccessControlType.Allow));
            schutz.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
            while (true)
            {
                GC.KeepAlive(einer);
                try
                {
                    using (var s = NamedPipeServerStreamAcl.Create(Rohr, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None, 0, 0, schutz))
                    {
                        s.WaitForConnection();
                        if (!Eigener(s)) { Program.Log("Admin-Modus: fremdes Programm abgewiesen"); continue; }
                        var r = new StreamReader(s, new UTF8Encoding(false));
                        var w = new StreamWriter(s, new UTF8Encoding(false)) { AutoFlush = true };
                        var o = JsonNode.Parse(r.ReadLine() ?? "{}") as JsonObject;
                        string name = o == null ? null : (string)o["w"];
                        if (name == "ende") { w.WriteLine("{}"); Program.Log("=== Admin-Modus AUS vom Nutzer"); return 0; }
                        var antwort = new JsonObject();
                        var wk = name != null && Erlaubt.Contains(name) ? Werkzeuge.Finde(name) : null;
                        var auftrag = Werkzeuge.AusJson(o["p"] as JsonObject);
                        if (wk == null) { antwort["t"] = "Im Admin-Modus nicht erlaubt: " + name; antwort["f"] = true; }
                        else
                        {
                            Sperre.Bedient = !(name == "lesen" || name == "text" || name == "bild" || name == "fensteraktion");
                            var e = Werkzeuge.Aufruf(wk, auftrag);
                            antwort["t"] = e.Text; antwort["f"] = e.Fehler;
                            if (e.Bild != null) antwort["b"] = Convert.ToBase64String(e.Bild);
                        }
                        w.WriteLine(antwort.ToJsonString(Werkzeuge.JsonOpt));
                        s.WaitForPipeDrain();
                    }
                }
                catch (Exception ex) { Program.Log("Admin-Prozess: " + ex.Message); Thread.Sleep(200); }
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetNamedPipeServerProcessId(IntPtr rohr, out uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool QueryFullProcessImageNameW(IntPtr p, int art, StringBuilder name, ref int laenge);

        /// <summary>
        /// Sitzt am anderen Ende wirklich der Admin-Prozess von Geisterhand? Ein Programm ohne Admin-Rechte könnte die Leitung vorher selbst anlegen und mitlesen.
        /// Lässt Windows den Blick auf den Prozess nicht zu, hat er höhere Rechte als wir oder gehört einem anderen Benutzer dieses PCs.
        /// Das entscheidet dann der Besitzer der Leitung.
        /// </summary>
        static bool EchterDienst(NamedPipeClientStream c)
        {
            uint pid;
            if (!GetNamedPipeServerProcessId(c.SafePipeHandle.DangerousGetHandle(), out pid)) return false;
            IntPtr p = OpenProcess(0x1000, false, pid);
            if (p == IntPtr.Zero) return Marshal.GetLastWin32Error() == 5 && EigeneLeitung(c);
            try
            {
                var sb = new StringBuilder(1024);
                int n = sb.Capacity;
                return QueryFullProcessImageNameW(p, 0, sb, ref n) && string.Equals(sb.ToString(), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
            }
            finally { CloseHandle(p); }
        }

        /// <summary>Gehört die Leitung diesem Benutzer oder den Administratoren?</summary>
        static bool EigeneLeitung(NamedPipeClientStream c)
        {
            try
            {
                var b = c.GetAccessControl().GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
                using (var ich = WindowsIdentity.GetCurrent())
                    return b != null && (b.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid) || b.Equals(ich.User));
            }
            catch { return false; }
        }

        /// <summary>Nur Geisterhand selbst (dieselbe exe) darf den Admin-Prozess beauftragen.</summary>
        static bool Eigener(NamedPipeServerStream s)
        {
            try
            {
                uint pid;
                if (!GetNamedPipeClientProcessId(s.SafePipeHandle.DangerousGetHandle(), out pid)) return false;
                using (var p = Process.GetProcessById((int)pid)) return string.Equals(p.MainModule.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }
}
