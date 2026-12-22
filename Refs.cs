// Kurze Nummern für Elemente. Eine Nummer steht für: Fenster + Weg durch den Elementbaum + Prüfzeichen.
// So bleibt die Ausgabe klein, und eine Nummer gilt auch im nächsten Aufruf noch (wird in einer Datei gemerkt).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Geisterhand
{
    static class Refs
    {
        public class Eintrag
        {
            public long Hwnd;
            public int[] Pfad;
            public string Fp;
            /// <summary>Prüfzeichen der Umgebung (Zeile, Nachbarn): hält gleich beschriftete Knöpfe in Listen auseinander.</summary>
            public string Um = "";
            /// <summary>So viele Ebenen über dem Element liegt seine Zeile (0 = keine), und ob auch die Nachbarn in Um stecken.</summary>
            public int Hoehe;
            public bool Nachbarn;
            /// <summary>So viele Elemente mit diesem Prüfzeichen gab es beim Lesen (0 = nicht gezählt).</summary>
            public int Gleiche;
            /// <summary>Schon beim Lesen hatte ein anderes Element dieselbe Umgebung: Dann beweist sie nichts.</summary>
            public bool Doppelt;
            /// <summary>Beim Bedienen muss auch die Umgebung noch stimmen (gleich beschriftete Elemente, Zeilen einer Liste).</summary>
            public bool Fest = true;
            /// <summary>Mit unter gelesen: Was es sonst noch im Fenster gab, ist unbekannt.</summary>
            public bool Teil;
            /// <summary>Kennung, die das Programm dem Element für seine Lebensdauer gibt (RuntimeId). Leer = unbekannt.</summary>
            public string Id = "";
            /// <summary>Nur bei einmaligen Elementen in einer Listenzeile: die Namen der Zeile als Prüfzahlen.</summary>
            public int[] Namen;
        }

        static Dictionary<int, Eintrag> tab;
        static int naechste = 1;

        /// <summary>Jeder Geisterhand-Prozess vergibt Nummern aus einem eigenen Bereich. So ist an der Nummer zu sehen, wer sie kennt.</summary>
        public const int BasisSchirm = 30000, BasisAdmin = 60000;
        public static int Basis
        {
            set { basis = value; naechste = value + 1; }
        }
        static int basis;
        static bool geaendert;

        /// <summary>false im Dauerbetrieb (MCP): dann bleibt alles im Speicher.</summary>
        public static bool InDatei = true;

        static string Datei { get { return Path.Combine(Program.Ordner, "refs.txt"); } }

        static void Laden()
        {
            if (tab != null) return;
            tab = new Dictionary<int, Eintrag>();
            if (!InDatei) return;
            try
            {
                if (!File.Exists(Datei)) return;
                foreach (var z in File.ReadAllLines(Datei))
                {
                    if (z.StartsWith("next=")) { naechste = int.Parse(z.Substring(5)); continue; }
                    var t = z.Split('\t');
                    if (t.Length < 4) continue;
                    tab[int.Parse(t[0])] = new Eintrag
                    {
                        Hwnd = long.Parse(t[1]),
                        Pfad = t[2].Length == 0 ? new int[0] : Array.ConvertAll(t[2].Split('.'), int.Parse),
                        Fp = t[3],
                        Um = t.Length > 4 ? t[4] : ""
                    };
                    if (t.Length > 9)
                    {
                        var e = tab[int.Parse(t[0])];
                        e.Hoehe = int.Parse(t[5]);
                        e.Gleiche = int.Parse(t[6]);
                        e.Nachbarn = t[7].Contains('n'); e.Doppelt = t[7].Contains('d'); e.Fest = t[7].Contains('f'); e.Teil = t[7].Contains('t');
                        e.Id = t[8];
                        e.Namen = t[9].Length == 0 ? null : Array.ConvertAll(t[9].Split('.'), int.Parse);
                    }
                }
            }
            catch { tab = new Dictionary<int, Eintrag>(); naechste = 1; }
        }

        public static int Neu(IntPtr hwnd, List<int> pfad, string fp)
        {
            Laden();
            if (naechste > basis + 29999) naechste = basis + 1;
            int id = naechste++;
            tab[id] = new Eintrag { Hwnd = hwnd.ToInt64(), Pfad = pfad.ToArray(), Fp = fp };
            geaendert = true;
            return id;
        }

        public static Eintrag Hole(int id)
        {
            Laden();
            Eintrag e;
            if (!tab.TryGetValue(id, out e))
                throw new Exception("Die Nummer " + id + " kenne ich nicht (mehr). Bitte das Fenster neu lesen.");
            return e;
        }

        public static void Sichern()
        {
            if (!InDatei || !geaendert || tab == null) return;
            try
            {
                var sb = new StringBuilder();
                sb.Append("next=").Append(naechste).Append('\n');
                // Die zuletzt vergebenen zuerst, auch wenn die Zählung inzwischen wieder vorn angefangen hat.
                foreach (var kv in tab.OrderBy(k => (naechste - 1 - k.Key + 30000) % 30000).Take(6000))
                    sb.Append(kv.Key).Append('\t').Append(kv.Value.Hwnd).Append('\t')
                      .Append(string.Join(".", kv.Value.Pfad)).Append('\t').Append(kv.Value.Fp).Append('\t').Append(kv.Value.Um).Append('\t')
                      .Append(kv.Value.Hoehe).Append('\t').Append(kv.Value.Gleiche).Append('\t')
                      .Append(kv.Value.Nachbarn ? "n" : "").Append(kv.Value.Doppelt ? "d" : "").Append(kv.Value.Fest ? "f" : "").Append(kv.Value.Teil ? "t" : "").Append('\t')
                      .Append(kv.Value.Id).Append('\t').Append(kv.Value.Namen == null ? "" : string.Join(".", kv.Value.Namen)).Append('\n');
                File.WriteAllText(Datei, sb.ToString());
                geaendert = false;
            }
            catch { }
        }
    }
}
