// Geisterhand – Windows-Programme für eine KI lesbar und bedienbar machen, ohne Maus und Fokus des Nutzers.
// Drei Startarten:  geisterhand.exe            -> Fenster mit Stopp-Schalter und Protokoll
//                   geisterhand.exe mcp        -> MCP-Anschluss (startet die KI-Anwendung selbst)
//                   geisterhand.exe <werkzeug> -> ein Werkzeug direkt ausführen, z. B.  geisterhand.exe fenster
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Geisterhand
{
    /// <summary>Schreibt jede Ausgabe zugleich an zwei Ziele (Konsole und Datei).</summary>
    class TeeWriter : TextWriter
    {
        readonly TextWriter a, b;
        public TeeWriter(TextWriter a, TextWriter b) { this.a = a; this.b = b; }
        public override Encoding Encoding { get { return b.Encoding; } }
        public override void Write(char c) { try { a.Write(c); } catch { } b.Write(c); }
        public override void Write(string s) { try { a.Write(s); } catch { } b.Write(s); }
        public override void Flush() { try { a.Flush(); } catch { } b.Flush(); }
    }

    static class Program
    {
        public const string Version = "0.13.5";

        public static readonly string Ordner =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Geisterhand");

        public static string LogDatei { get { return Path.Combine(Ordner, "protokoll.log"); } }
        public static string PauseDatei { get { return Path.Combine(Ordner, "pause"); } }

        /// <summary>Stopp-Schalter: solange diese Datei existiert, wird nichts gelesen und nichts bedient.</summary>
        public static bool Pause { get { return File.Exists(PauseDatei); } }

        /// <summary>Das Fenster, an dem zuletzt gearbeitet wurde (für den Fokus-Wächter).</summary>
        public static IntPtr Ziel = IntPtr.Zero;

        /// <summary>Hinweis aus dem laufenden Schritt, der an die Antwort gehört (zum Beispiel: mehrere Elemente heißen gleich).</summary>
        public static volatile string Notiz;

        /// <summary>Die KI-Anwendung hat den laufenden Auftrag zurückgenommen (der Nutzer hat dort auf Abbrechen gedrückt).</summary>
        public static volatile bool Abbruch;

        /// <summary>Soll der laufende Auftrag enden, durch Stopp-Schalter oder Abbruch?</summary>
        public static bool SollEnden { get { return Abbruch || Pause; } }

        /// <summary>In Warteschleifen: Drückt der Nutzer den Stopp-Schalter, hört auch ein laufendes Warten sofort auf.</summary>
        public static void StoppPruefen()
        {
            if (Abbruch) throw new Exception("Abgebrochen: Die KI-Anwendung hat diesen Auftrag zurückgenommen.");
            if (Pause) throw new Exception("Geisterhand ist angehalten (Stopp-Schalter). Nur der Nutzer kann es im Geisterhand-Fenster wieder freigeben.");
        }

        /// <summary>
        /// Ist bei diesem Schritt schon etwas an das Zielprogramm gegangen (Klick, Taste, Wert)? Scheitert er danach,
        /// ist offen, ob es angekommen ist: Der Schritt gilt dann als „ungewiss“ statt als Fehler und wird nicht blind wiederholt.
        /// </summary>
        public static volatile bool Unterwegs;

        /// <summary>Läuft dieser Prozess als Arbeitsprozess auf dem versteckten Bildschirm? Dann gilt kein Vollbild-Schutz und keine Fokus-Wache.</summary>
        public static bool AmSchirm = false;

        /// <summary>Läuft dieser Prozess als Admin-Prozess (Admin.cs)?</summary>
        public static bool AmAdmin = false;

        static readonly object logSperre = new object();

        /// <summary>Wird eine Protokolldatei zu groß, wandert sie zu „…_alt“ (die vorige alte fällt weg). So bleibt der Platzbedarf begrenzt.</summary>
        public static void Begrenze(string datei, long hoechstens)
        {
            try
            {
                var f = new FileInfo(datei);
                if (f.Exists && f.Length > hoechstens)
                    File.Move(datei, Path.Combine(f.DirectoryName, Path.GetFileNameWithoutExtension(datei) + "_alt" + f.Extension), true);
            }
            catch { }
        }

        static readonly System.Text.RegularExpressions.Regex adresse = new System.Text.RegularExpressions.Regex(@"(https?://)([^\s/""@]*@)?([^\s""?#]*)([?#][^\s""]*)?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        /// <summary>Kürzt Adressen für Protokoll und Verlauf: Zugangsdaten und alles hinter ? oder # (dort stehen oft Anmelde-Schlüssel) fallen weg.</summary>
        public static string OhneGeheimes(string s)
        {
            return string.IsNullOrEmpty(s) ? s : adresse.Replace(s, m => m.Groups[1].Value + m.Groups[3].Value + (m.Groups[4].Length > 0 ? "?…" : ""));
        }

        static int logZaehler;

        public static void Log(string s)
        {
            if (Interlocked.Increment(ref logZaehler) % 200 == 1) Begrenze(LogDatei, 5000000);
            s = OhneGeheimes(s);
            string zeile = DateTime.Now.ToString("dd.MM. HH:mm:ss") + " " + s.Replace("\r", " ").Replace("\n", " ") + "\n";
            lock (logSperre)
            {
                for (int versuch = 0; versuch < 4; versuch++)
                {
                    try { File.AppendAllText(LogDatei, zeile, new UTF8Encoding(false)); return; }
                    catch (IOException) { Thread.Sleep(15); }
                    catch { return; }
                }
            }
        }

        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

        static Dictionary<string, string> LiesArgumente(string[] a)
        {
            var d = new Dictionary<string, string>();
            for (int i = 0; i < a.Length; i++)
            {
                if (!a[i].StartsWith("--")) throw new Exception("Unerwartete Angabe \"" + a[i] + "\". Angaben haben die Form --name wert.");
                string k = a[i].Substring(2);
                int gleich = k.IndexOf('=');
                if (gleich > 0) d[k.Substring(0, gleich)] = k.Substring(gleich + 1);      // --name=wert, nötig für Werte, die selbst mit -- beginnen
                else if (i + 1 < a.Length && !a[i + 1].StartsWith("--")) { d[k] = a[i + 1]; i++; }
                else d[k] = "true";
            }
            return d;
        }

        static string Hilfe()
        {
            var sb = new StringBuilder();
            sb.Append("Geisterhand ").Append(Version).Append("\n\n");
            sb.Append("geisterhand.exe               Fenster mit Stopp-Schalter und Protokoll\n");
            sb.Append("geisterhand.exe vollbild      versteckter Bildschirm als Vollbild, mit Maus und Tastatur bedienbar\n");
            sb.Append("geisterhand.exe mcp           MCP-Anschluss für KI-Anwendungen\n");
            sb.Append("geisterhand.exe bericht       Fehlerbericht erstellen (optional --notiz \"...\")\n");
            sb.Append("geisterhand.exe <werkzeug> --name wert ...   (oder --name=wert, wenn der Wert selbst mit -- beginnt)\n\nWerkzeuge:\n");
            foreach (var w in Werkzeuge.Alle)
            {
                sb.Append("\n  ").Append(w.Name).Append("  –  ").Append(w.Text).Append('\n');
                foreach (var p in w.Params)
                    sb.Append("      --").Append(p.Name).Append(p.Pflicht ? " (Pflicht)" : "").Append(": ").Append(p.Text).Append('\n');
            }
            return sb.ToString();
        }

        [STAThread]
        static int Main(string[] args)
        {
            // Bedienen kann Geisterhand nur Windows. Auf anderen Systemen (zum Beispiel auf den Prüfservern von MCP-Verzeichnissen)
            // zeigt der MCP-Anschluss nur, welche Werkzeuge es gibt; jeder Aufruf antwortet, dass Windows nötig ist.
            // Dieser Teil darf nichts von Windows Forms erwähnen, sonst startet er dort nicht.
            if (!OperatingSystem.IsWindows())
            {
                if (args.Length == 0 || args[0] != "mcp") { Console.Error.WriteLine(Mcp.NurWindows); return 1; }
                Directory.CreateDirectory(Ordner);
                for (int i = 1; i < args.Length - 1; i++) if (args[i] == "--sprache") Sprache.Fest(args[i + 1] == "en");
                Mcp.Lauf();
                return 0;
            }
            return Windows(args);
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static int Windows(string[] args)
        {
            try { Win.SetProcessDpiAwarenessContext((IntPtr)(-4)); } catch { }
            Directory.CreateDirectory(Ordner);

            if (args.Length == 0) { Gui.Start(); return 0; }
            for (int i = 1; i < args.Length - 1; i++) if (args[i] == "--sprache") Sprache.Fest(args[i + 1] == "en");
            if (args[0] == "mcp") { Refs.InDatei = false; Verlauf.Quelle = "mcp"; Mcp.Lauf(); return 0; }
            if (args[0] == "vollbild")               // nur die Vollbild-Ansicht, zum Beispiel über eine Verknüpfung
            {
                System.Windows.Forms.Application.EnableVisualStyles();
                System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
                System.Windows.Forms.Application.Run(new SchirmVollbild(SchirmVollbild.Vorschlag()));
                return 0;
            }
            if (args[0] == "autostart") { Environment.SetEnvironmentVariable("GEISTERHAND_LEISE", "1"); Gui.Start(); return 0; }
            if (args[0] == "admindienst") return Admin.Dienst(args.Length > 1 ? args[1] : null);
            if (args[0] == "schirmdienst") { Schirm.Dienst(args.Length > 1 ? args[1] : null); return 0; }

            // Kommandozeile
            try { AttachConsole(-1); } catch { }
            TextWriter aus = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            // Als GUI-Programm (WinExe) ohne Konsole – etwa gestartet auf dem versteckten Bildschirm – landet stdout im Nichts.
            // Mit --aus <datei> oder der Umgebung GEISTERHAND_AUS wird die Ausgabe zusätzlich in eine Datei geschrieben.
            string ausDatei = Environment.GetEnvironmentVariable("GEISTERHAND_AUS");
            for (int i = 1; i < args.Length - 1; i++) if (args[i] == "--aus") ausDatei = args[i + 1];
            if (!string.IsNullOrEmpty(ausDatei))
            {
                try
                {
                    var datei = new StreamWriter(ausDatei, false, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
                    aus = TextWriter.Synchronized(new TeeWriter(aus, datei));
                }
                catch { }
            }
            int code = 0;
            try
            {
                if (args[0] == "hilfe" || args[0] == "--help" || args[0] == "-h") { aus.Write(Hilfe()); }
                else if (args[0] == "bericht")
                {
                    var p = LiesArgumente(args.Skip(1).ToArray());
                    string notiz;
                    p.TryGetValue("notiz", out notiz);
                    aus.WriteLine("Fehlerbericht gespeichert: " + Bericht.Speichern(Bericht.Text(notiz)));
                }
                else
                {
                    var w = Werkzeuge.Finde(args[0]);
                    if (w == null) { aus.WriteLine("Unbekanntes Werkzeug \"" + args[0] + "\". Mit \"geisterhand.exe hilfe\" gibt es die Liste."); code = 2; }
                    else
                    {
                        var p = LiesArgumente(args.Skip(1).ToArray());
                        var e = Werkzeuge.Aufruf(w, p);
                        aus.WriteLine(e.Text.TrimEnd('\n'));
                        if (e.Bild != null)
                        {
                            string datei;
                            if (!p.TryGetValue("datei", out datei) || string.IsNullOrWhiteSpace(datei))
                                datei = Path.Combine(Ordner, "bilder", "bild_" + DateTime.Now.ToString("HHmmss_fff") + ".jpg");
                            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(datei)));
                            File.WriteAllBytes(datei, e.Bild);
                            aus.WriteLine("Datei: " + datei);
                        }
                        Refs.Sichern();
                        code = e.Fehler ? 1 : 0;
                    }
                }
            }
            catch (Exception ex)
            {
                aus.WriteLine("Fehler: " + ex.Message);
                code = 2;
            }
            aus.Flush();
            Environment.Exit(code);      // beendet auch Hintergrundarbeit, die noch auf ein fremdes Programm wartet
            return code;
        }
    }
}
