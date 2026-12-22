// Fehlerbericht: technische Angaben zu den letzten Schritten – ohne Texte, Namen oder Titel aus den Fenstern des Nutzers.
// Der Bericht wird auf dem PC gespeichert. Der Versand an einen eigenen Empfangsserver kommt später dazu
// und läuft dann nur, wenn der Nutzer zugestimmt hat (Einstellung.BerichteSenden == "ja").
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Geisterhand
{
    static class Bericht
    {
        public static string OrdnerPfad { get { return Path.Combine(Program.Ordner, "berichte"); } }

        /// <summary>Angaben, deren Wert harmlos ist und beim Fehlersuchen hilft. Alle anderen Werte bleiben draußen.</summary>
        static readonly HashSet<string> Offen = new HashSet<string>
        {
            "typ", "aktion", "richtung", "taste", "weg", "sekunden", "max", "alles", "doppelt", "rechts",
            "nr", "unter", "x", "y", "b", "h", "breite", "vorn", "ms", "wartezeit", "halten", "zeit"
        };

        static bool IstAdmin()
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { return false; }
        }

        /// <summary>Nimmt alles heraus, was aus einem Fenster stammen kann: Inhalte in Anführungszeichen und Pfade.</summary>
        public static string Entschaerft(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, "\"[^\"\\n]*\"", "\"…\"");
            s = Regex.Replace(s, "„[^“\\n]*“", "„…“");
            // Ordner dürfen Leerzeichen haben (C:\Users\Vorname Nachname\…): bis zur Dateiendung alles weg, sonst bliebe ein Stück Name stehen.
            s = Regex.Replace(s, @"(?:[A-Za-z]:|\\)\\(?:[^\\/:*?""<>|\r\n]+\\)*(?:[^\\/:*?""<>|\r\n]*?\.\w{1,8}\b|[^\s""]*)", "‹Pfad›");
            return s;
        }

        public static List<Eintrag> LetzteSchritte(int anzahl)
        {
            var l = new List<Eintrag>();
            try
            {
                if (!File.Exists(Verlauf.Datei)) return l;
                using (var fs = new FileStream(Verlauf.Datei, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long ab = Math.Max(0, fs.Length - 400000);
                    fs.Seek(ab, SeekOrigin.Begin);
                    var puffer = new byte[fs.Length - ab];
                    int n = fs.Read(puffer, 0, puffer.Length);
                    foreach (var z in Encoding.UTF8.GetString(puffer, 0, n).Split('\n'))
                    {
                        if (z.Trim().Length == 0) continue;
                        var e = Eintrag.Aus(z);
                        if (e != null) l.Add(e);
                    }
                }
            }
            catch { }
            if (l.Count > anzahl) l.RemoveRange(0, l.Count - anzahl);
            return l;
        }

        public static string Text(string notiz)
        {
            var de = CultureInfo.GetCultureInfo("de-DE");
            var sb = new StringBuilder();
            sb.Append("Geisterhand-Fehlerbericht\n");
            sb.Append("Erstellt:     ").Append(DateTime.Now.ToString("dd.MM.yyyy HH:mm")).Append('\n');
            sb.Append("Version:      ").Append(Program.Version).Append('\n');
            sb.Append("Windows:      ").Append(Environment.OSVersion.Version).Append(Environment.Is64BitOperatingSystem ? ", 64 Bit" : ", 32 Bit")
              .Append(", Sprache ").Append(CultureInfo.CurrentUICulture.Name).Append('\n');
            sb.Append(".NET:         ").Append(Environment.Version).Append('\n');
            sb.Append("Rechte:       ").Append(IstAdmin() ? "Administrator" : "normal").Append('\n');
            try { sb.Append("Bildschirme:  ").Append(string.Join(", ", Screen.AllScreens.Select(s => s.Bounds.Width + "x" + s.Bounds.Height))).Append('\n'); } catch { }
            sb.Append('\n');
            sb.Append("Beschreibung des Nutzers:\n");
            sb.Append(string.IsNullOrWhiteSpace(notiz) ? "(keine)" : notiz.Trim()).Append("\n\n");

            var schritte = LetzteSchritte(60);
            int fehler = schritte.Count(x => !x.Ok);
            sb.Append("Die letzten ").Append(schritte.Count).Append(" Schritte, neueste zuerst (").Append(fehler).Append(" davon nicht geklappt).\n");
            sb.Append("Namen, Titel und Texte aus Fenstern sind entfernt.\n\n");
            for (int i = schritte.Count - 1; i >= 0; i--)
            {
                var x = schritte[i];
                sb.Append(x.Zeit.ToString("HH:mm:ss")).Append("  ").Append((x.Werkzeug + (x.Teil != null ? " " + x.Teil : "")).PadRight(15));
                sb.Append(x.Ok ? "ok      " : x.Ungewiss ? "UNGEWISS" : "FEHLER  ");
                sb.Append((x.Ms / 1000.0).ToString("0.00", de).PadLeft(6)).Append(" s  ");
                if (!string.IsNullOrEmpty(x.Programm)) sb.Append(x.Programm).Append(" / ").Append(x.Klasse).Append("  ");
                if (x.P.Count > 0)
                    sb.Append("Angaben: ").Append(string.Join(", ", x.P.Select(kv => Offen.Contains(kv.Key) ? kv.Key + "=" + kv.Value : kv.Key)));
                sb.Append('\n');
                if (!x.Ok)
                {
                    sb.Append("          Meldung: ").Append(Entschaerft((x.Ergebnis ?? "").Replace("\n", " / "))).Append('\n');
                    if (!string.IsNullOrEmpty(x.Technik)) sb.Append("          Technik: ").Append(x.Technik).Append('\n');
                }
            }
            return sb.ToString();
        }

        /// <summary>Speichert den Bericht im Datenordner und gibt den Pfad zurück.</summary>
        public static string Speichern(string text)
        {
            Directory.CreateDirectory(OrdnerPfad);
            string pfad = Path.Combine(OrdnerPfad, "bericht_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + ".txt");
            File.WriteAllText(pfad, text.Replace("\r\n", "\n").Replace("\n", "\r\n"), new UTF8Encoding(true));
            return pfad;
        }
    }
}
