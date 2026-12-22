// Lesen und Bedienen über die Windows-Schnittstelle "UI Automation":
// Fenster kommen als Textliste (Knöpfe, Felder, Beschriftungen) statt als Bild, bedient wird ohne Mauszeiger.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace Geisterhand
{
    static class Uia
    {
        // ---------------------------------------------------------------- Hilfen

        static T MitZeit<T>(Func<T> f, int ms, string was)
        {
            var t = Task.Run(f);
            bool fertig;
            try { fertig = t.Wait(ms); }
            catch (AggregateException ae) { ExceptionDispatchInfo.Capture(ae.InnerException ?? ae).Throw(); throw; }
            if (!fertig) throw new TimeoutException(was + ": keine Antwort nach " + (ms / 1000.0).ToString("0.#") + " s.");
            return t.Result;
        }

        /// <summary>Führt etwas aus und wartet höchstens ms. false = läuft noch (z. B. weil ein Dialog aufging).</summary>
        static bool Mach(Action a, int ms)
        {
            var t = Task.Run(a);
            try { return t.Wait(ms); }
            catch (AggregateException ae) { ExceptionDispatchInfo.Capture(ae.InnerException ?? ae).Throw(); throw; }
        }

        /// <summary>
        /// Schickt eine Bedienung los. Ab hier gilt: Scheitert der Schritt noch, ist offen, ob er beim Programm angekommen ist.
        /// Er wird dann als „ungewiss“ gemeldet statt als Fehler, damit ihn niemand blind wiederholt und etwas doppelt auslöst.
        /// Sagt das Programm dagegen sofort klar ab (Zustand passt nicht, Element deaktiviert), ist nichts angekommen: Das bleibt ein Fehler.
        /// </summary>
        static bool Wirk(Action a, int ms)
        {
            bool schonWas = Program.Unterwegs;
            Program.Unterwegs = true;
            try { return Mach(a, ms); }
            catch (Exception x) when (x is InvalidOperationException || x is ElementNotEnabledException || x is ArgumentException)
            {
                Program.Unterwegs = schonWas;
                throw;
            }
        }

        static Exception KeineAntwort(string wer, int ms)
        {
            return new TimeoutException(wer + ": Das Programm hat nach " + (ms / 1000.0).ToString("0.#", CultureInfo.InvariantCulture).Replace('.', ',') + " s noch nicht geantwortet.");
        }

        /// <summary>Zusatz, wenn ein Programm den Schritt angenommen, aber noch nicht bestätigt hat (üblich, wenn dabei ein Fenster aufgeht).</summary>
        const string NochOffen = " Das Programm antwortet noch nicht, meist ist dabei ein Fenster aufgegangen. Nicht wiederholen, sondern erst mit fenster nachsehen.";

        static string Zahl(double d)
        {
            return d.ToString("0.###", CultureInfo.InvariantCulture);
        }

        /// <summary>0 = kein Passwortfeld, 1 = Passwortfeld, 2 = ließ sich nicht feststellen (wird wie ein Passwortfeld behandelt).</summary>
        static int Passwort(AutomationElement e)
        {
            try
            {
                var c = e.Current;
                if (c.IsPassword) return 1;
                int h = c.NativeWindowHandle;
                if (h != 0 && Win.PasswortStil((IntPtr)h)) return 1;
                return 0;
            }
            catch (ElementNotAvailableException) { throw; }
            catch { return 2; }
        }

        /// <summary>Im Zweifel geschützt: Passwortfelder und Felder, bei denen sich das nicht klären lässt, werden nicht angefasst.</summary>
        static void PasswortSperre(AutomationElement e, string meldung)
        {
            int pw = Passwort(e);
            if (pw == 1) throw new Exception(meldung);
            if (pw == 2) throw new Exception("Ob das ein Passwortfeld ist, ließ sich nicht feststellen. Im Zweifel fasse ich das Feld nicht an.");
        }

        /// <summary>
        /// Browser-Fenster geben getippte Zeichen an das Feld weiter, in dem die Schreibmarke steht – das kann ein anderes sein als das Ziel.
        /// Steht sie in einem Passwortfeld, wird nicht getippt. Lässt sich das nicht prüfen, ebenfalls nicht.
        /// </summary>
        static void KeinPasswortFokus(IntPtr top)
        {
            bool drin;
            try
            {
                drin = MitZeit(() =>
                {
                    var wurzel = AutomationElement.FromHandle(top);
                    var bed = new AndCondition(
                        new PropertyCondition(AutomationElement.HasKeyboardFocusProperty, true),
                        new PropertyCondition(AutomationElement.IsPasswordProperty, true));
                    return wurzel.FindFirst(TreeScope.Descendants, bed) != null;
                }, 5000, "Passwort-Prüfung");
            }
            catch (Exception)
            {
                throw new Exception("Ich konnte nicht prüfen, ob die Schreibmarke gerade in einem Passwortfeld steht. Im Zweifel tippe ich nicht. " +
                                    "Ausweg: das gewünschte Eingabefeld mit nr angeben.");
            }
            if (drin) throw new Exception("Die Schreibmarke steht in einem Passwortfeld. Dort tippe ich nicht.");
        }

        public static string TypName(ControlType ct)
        {
            if (ct == null) return "?";
            string n = ct.ProgrammaticName ?? "?";
            int i = n.IndexOf('.');
            return i >= 0 ? n.Substring(i + 1) : n;
        }

        public static string Kurz(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace("\r\n", " ⏎ ").Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ').Trim();
            if (s.Length <= max) return s;
            if (max > 0 && char.IsHighSurrogate(s[max - 1])) max--;      // kein halbes Emoji
            return s.Substring(0, max) + "…";
        }

        static bool Enthaelt(string text, string teil)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf(teil, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Prüfzeichen eines Elements: merkt, wenn an derselben Stelle inzwischen etwas anderes sitzt.</summary>
        static string Fp(ControlType ct, string autoId, string name)
        {
            string kern = string.IsNullOrEmpty(autoId) ? (name ?? "") : autoId;
            if (kern.Length > 60) kern = kern.Substring(0, 60);
            string s = (ct == null ? 0 : ct.Id) + "|" + kern;
            return Pruefzeichen(s);
        }

        static string Pruefzeichen(string s)
        {
            ulong h = 14695981039346656037;
            foreach (char c in s) { h ^= c; h *= 1099511628211; }
            return h.ToString("x");
        }

        static string Zeichen(Elem e) { return e.F ?? (e.F = Fp(e.Ct, e.AutoId, e.Name)); }

        // Woran ein Element wiedererkannt wird: an seinem Prüfzeichen (Art und Name), an der Kennung, die ihm das Programm gibt (RuntimeId),
        // und an seiner Umgebung. Die Kennung allein genügt nicht: Lange Listen verwenden ihre Zeilen wieder, dann steht im selben Knopf „Löschen“
        // plötzlich eine andere Rechnung daneben. Die Umgebung allein genügt nicht, wenn zwei Zeilen gleich aussehen.

        const int ZeileHoechstens = 80;      // so viele Namen darf eine Zeile haben; was größer ist, ist keine Zeile, sondern ein Bereich

        static bool IstZeile(ControlType ct) { return ct == ControlType.ListItem || ct == ControlType.DataItem; }

        /// <summary>Die Elemente vom Start bis zum Ziel. null, wenn es den Weg nicht gibt.</summary>
        static Elem[] Kette(Elem start, int[] weg)
        {
            var k = new Elem[weg.Length + 1];
            k[0] = start;
            for (int i = 0; i < weg.Length; i++)
            {
                if (weg[i] >= k[i].Kinder.Length) return null;
                k[i + 1] = k[i].Kinder[weg[i]];
            }
            return k;
        }

        /// <summary>Alle Namen eines Teilbaums der Reihe nach, höchstens so viele, wie frei angibt.</summary>
        static void Namen(Elem e, List<string> aus, int hoechstens)
        {
            if (aus.Count >= hoechstens) return;
            if (e.Name.Length > 0) aus.Add(e.Name);
            foreach (var k in e.Kinder) { if (aus.Count >= hoechstens) return; Namen(k, aus, hoechstens); }
        }

        static bool PasstAlsZeile(Elem e)
        {
            var l = new List<string>();
            Namen(e, l, ZeileHoechstens + 1);
            return l.Count <= ZeileHoechstens;
        }

        static bool Hat(Elem e, string fp)
        {
            if (Zeichen(e) == fp) return true;
            foreach (var k in e.Kinder) if (Hat(k, fp)) return true;
            return false;
        }

        /// <summary>
        /// Prüfzeichen der Umgebung. kette = die Eltern von oben nach unten und zuletzt das Element selbst, stelle = sein Platz unter den Geschwistern.
        /// hoehe = so viele Ebenen darüber liegt die Zeile; nachbarn = auch die Geschwister davor und danach, jeweils bis zum nächsten gleichen Element.
        /// </summary>
        static string Merkmal(Elem[] kette, int stelle, string fp, int hoehe, bool nachbarn)
        {
            int n = kette.Length - 1;
            var sb = new StringBuilder();
            if (nachbarn && n > 0)
            {
                var g = kette[n - 1].Kinder;
                for (int schritt = -1; schritt <= 1; schritt += 2)
                {
                    var l = new List<string>();
                    for (int i = stelle + schritt; i >= 0 && i < g.Length && l.Count < 8 && !Hat(g[i], fp); i += schritt) Namen(g[i], l, 8);
                    foreach (var s in l) sb.Append(s).Append('\n');
                    sb.Append('\r');
                }
            }
            if (hoehe > n) sb.Append("zu flach");
            else if (hoehe > 0) sb.Append(ZeilenText(kette[n - hoehe]));
            return Pruefzeichen(sb.ToString());
        }

        static string ZeilenText(Elem zeile)
        {
            var l = new List<string>();
            Namen(zeile, l, 200);
            return string.Concat(l.Select(s => s + "\n"));
        }

        static bool HatText(Elem e)
        {
            return (e.Ct == ControlType.Text && e.Name.Length > 0) || e.Kinder.Any(HatText);
        }

        static int[] NamenZahlen(Elem zeile)
        {
            var l = new List<string>();
            Namen(zeile, l, 200);
            return l.Select(s => { uint h = 2166136261; foreach (char c in s) { h ^= c; h *= 16777619; } return unchecked((int)h); }).Distinct().ToArray();
        }

        static string IdText(int[] id) { return id == null || id.Length == 0 ? "" : string.Join(".", id); }

        static string IdVon(AutomationElement e)
        {
            try { return IdText(e.GetRuntimeId()); }
            catch (ElementNotAvailableException) { throw; }
            catch { return ""; }
        }

        class Fund
        {
            public int[] Pfad;
            public string Um, Id;
            public Elem[] Kette;
            public AutomationElement E;
            public AutomationElement Vater;
            public IntPtr Teilfenster;               // das innerste Fenster, in dem das Element steckt (Null = nur das Hauptfenster)
        }

        static void SucheFp(Elem e, List<int> pfad, List<Elem> kette, Refs.Eintrag r, List<Fund> funde)
        {
            kette.Add(e);
            if (Zeichen(e) == r.Fp && pfad.Count > 0)
            {
                var k = kette.ToArray();
                funde.Add(new Fund { Pfad = pfad.ToArray(), Kette = k, Id = IdText(e.Id), Um = Merkmal(k, pfad[pfad.Count - 1], r.Fp, r.Hoehe, r.Nachbarn) });
            }
            for (int i = 0; i < e.Kinder.Length; i++)
            {
                pfad.Add(i);
                SucheFp(e.Kinder[i], pfad, kette, r, funde);
                pfad.RemoveAt(pfad.Count - 1);
            }
            kette.RemoveAt(kette.Count - 1);
        }

        static void SammleStellen(Elem e, List<int> pfad, HashSet<string> gesucht, Dictionary<string, List<int[]>> stellen)
        {
            string f = Zeichen(e);
            if (gesucht.Contains(f))
            {
                List<int[]> l;
                if (!stellen.TryGetValue(f, out l)) stellen[f] = l = new List<int[]>();
                l.Add(pfad.ToArray());
            }
            for (int i = 0; i < e.Kinder.Length; i++)
            {
                pfad.Add(i);
                SammleStellen(e.Kinder[i], pfad, gesucht, stellen);
                pfad.RemoveAt(pfad.Count - 1);
            }
        }

        static int Gemeinsam(int[] a, int[] b)
        {
            int i = 0;
            while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
            return i;
        }

        /// <summary>Merkt sich zu jeder neuen Nummer, woran das Element später wiederzuerkennen ist. unter = Nummer, ab der gelesen wurde (0 = ganzes Fenster), vater = das Element darüber.</summary>
        static void Merke(Elem baum, List<int> nummern, int unter, AutomationElement vater = null)
        {
            if (nummern.Count == 0) return;
            var u = unter > 0 ? Refs.Hole(unter) : null;
            int vorn = u == null ? 0 : u.Pfad.Length;
            var stellen = new Dictionary<string, List<int[]>>();
            SammleStellen(baum, new List<int>(), new HashSet<string>(nummern.Select(n => Refs.Hole(n).Fp)), stellen);
            var zaehler = new Dictionary<string, Dictionary<string, int>>();
            // Nur die Knopfspalte einer Zeile gelesen („Bearbeiten“, „Löschen“)? Wovon die Zeile handelt, steht dann daneben, also eine Ebene höher.
            string daneben = null;
            if (u != null && u.Fest && u.Nachbarn && !HatText(baum) && vater != null)
            {
                try
                {
                    var v = MitZeit(() => Baue(vater, LeseAnfrage(), EbeneAnfrage(), 0, new int[1]), 5000, "Zeile lesen");
                    if (PasstAlsZeile(v)) daneben = Pruefzeichen(ZeilenText(v));
                }
                catch { }
            }
            foreach (int nr in nummern)
            {
                var r = Refs.Hole(nr);
                int[] weg = r.Pfad.Skip(vorn).ToArray();
                int l = weg.Length;
                var kette = Kette(baum, weg);
                List<int[]> alle;
                if (kette == null || !stellen.TryGetValue(r.Fp, out alle)) continue;
                r.Id = IdText(kette[l].Id);
                r.Teil = u != null;
                if (l == 0)
                {
                    // Der Anfang des Teilbaums ist das Element von unter selbst: Von ihm ist schon alles bekannt.
                    if (u != null) { r.Um = u.Um; r.Hoehe = u.Hoehe; r.Nachbarn = u.Nachbarn; r.Gleiche = u.Gleiche; r.Doppelt = u.Doppelt; r.Fest = u.Fest; r.Teil = u.Teil; r.Namen = u.Namen; }
                    continue;
                }
                r.Gleiche = alle.Count;
                bool mehrere = alle.Count > 1;
                int einzeln = 0;                     // ab dieser Tiefe umschließt ein Elternteil nur noch dieses eine der gleichen Elemente
                foreach (var a in alle)
                {
                    int g = Gemeinsam(a, weg);
                    if (g < l || a.Length != l) einzeln = Math.Max(einzeln, g + 1);
                }
                int zeile = -1;
                for (int t = u != null ? 0 : 1; t < l && zeile < 0; t++) if (IstZeile(kette[t].Ct) && PasstAlsZeile(kette[t])) zeile = t;
                r.Fest = mehrere || zeile >= 0;
                if (zeile < 0 && u != null && u.Fest && u.Hoehe > 0 && !u.Nachbarn)
                {
                    // Gelesen wurde ein Stück innerhalb einer Zeile: Dann gehört auch dieses Element zu ihr.
                    r.Um = u.Um; r.Hoehe = l + u.Hoehe; r.Nachbarn = false; r.Doppelt = mehrere; r.Fest = true;
                    continue;
                }
                if (zeile < 0 && daneben != null)
                {
                    r.Um = daneben; r.Hoehe = l + 1; r.Nachbarn = false; r.Doppelt = mehrere; r.Fest = true;
                    continue;
                }
                if (r.Fest && !mehrere && u == null) r.Namen = NamenZahlen(kette[zeile]);
                if (zeile < 0)
                    for (int t = Math.Max(einzeln, u != null ? 0 : 1); t < l && zeile < 0; t++) if (PasstAlsZeile(kette[t])) zeile = t;
                r.Hoehe = zeile >= 0 ? l - zeile : 0;
                r.Nachbarn = zeile < 0 || zeile < einzeln;
                r.Um = Merkmal(kette, weg[l - 1], r.Fp, r.Hoehe, r.Nachbarn);
                if (!mehrere) continue;
                string art = r.Fp + "|" + r.Hoehe + "|" + r.Nachbarn;
                Dictionary<string, int> z;
                if (!zaehler.TryGetValue(art, out z))
                {
                    zaehler[art] = z = new Dictionary<string, int>();
                    foreach (var a in alle)
                    {
                        if (a.Length == 0) continue;
                        string m = Merkmal(Kette(baum, a), a[a.Length - 1], r.Fp, r.Hoehe, r.Nachbarn);
                        int n;
                        z.TryGetValue(m, out n);
                        z[m] = n + 1;
                    }
                }
                int gleich;
                r.Doppelt = z.TryGetValue(r.Um, out gleich) && gleich > 1;
            }
        }

        static CacheRequest LeseAnfrage()
        {
            var cr = new CacheRequest();
            cr.TreeScope = TreeScope.Subtree;
            cr.AutomationElementMode = AutomationElementMode.None;
            cr.TreeFilter = Automation.ControlViewCondition;
            cr.Add(AutomationElement.NameProperty);
            cr.Add(AutomationElement.ControlTypeProperty);
            cr.Add(AutomationElement.AutomationIdProperty);
            cr.Add(AutomationElement.IsEnabledProperty);
            cr.Add(AutomationElement.IsOffscreenProperty);
            cr.Add(AutomationElement.IsPasswordProperty);
            cr.Add(AutomationElement.LocalizedControlTypeProperty);
            cr.Add(AutomationElement.HasKeyboardFocusProperty);
            cr.Add(AutomationElement.HeadingLevelProperty);
            cr.Add(ValuePattern.ValueProperty);
            cr.Add(TogglePattern.ToggleStateProperty);
            cr.Add(SelectionItemPattern.IsSelectedProperty);
            cr.Add(ExpandCollapsePattern.ExpandCollapseStateProperty);
            cr.Add(RangeValuePattern.ValueProperty);
            cr.Add(RangeValuePattern.MinimumProperty);
            cr.Add(RangeValuePattern.MaximumProperty);
            return cr;
        }

        static CacheRequest KinderAnfrage()
        {
            var cr = new CacheRequest();
            cr.TreeScope = TreeScope.Element | TreeScope.Children;
            cr.AutomationElementMode = AutomationElementMode.Full;
            cr.TreeFilter = Automation.ControlViewCondition;
            cr.Add(AutomationElement.ControlTypeProperty);
            cr.Add(AutomationElement.NativeWindowHandleProperty);
            return cr;
        }

        // ---------------------------------------------------------------- Nummer -> Element

        static string Veraltet(int nr)
        {
            return "Die Nummer " + nr + " passt nicht mehr, das Fenster hat sich verändert. Bitte neu lesen.";
        }

        /// <summary>Sucht das Element zu einer Nummer wieder auf (über den gemerkten Weg) und prüft, ob es noch dasselbe ist.</summary>
        public static AutomationElement Loese(int nr, out IntPtr hwnd)
        {
            AutomationElement vater;
            return Loese(nr, out hwnd, out vater);
        }

        static AutomationElement Loese(int nr, out IntPtr hwnd, out AutomationElement vater)
        {
            if (nr <= 0) throw new Exception("Es fehlt die Angabe nr (Nummer aus der Ausgabe von lesen).");
            var r = Refs.Hole(nr);
            var h = (IntPtr)r.Hwnd;
            hwnd = h;
            if (!Win.IsWindow(h)) throw new Exception("Das Fenster zu Nummer " + nr + " gibt es nicht mehr.");
            Sperre.Pruefe(h);
            Program.Ziel = h;
            var f = MitZeit(() => Finden(h, nr, r), 9000, "Element suchen");
            // Im Fenster kann ein Teil eines anderen Programms stecken: Auch für den gilt die Sperrliste.
            if (f.Teilfenster != IntPtr.Zero && f.Teilfenster != h) Sperre.Pruefe(f.Teilfenster);
            // Erst hier merken, nicht im Hintergrund-Ablauf: Der kann nach einer Zeitüberschreitung noch weiterlaufen.
            if (f.Pfad != null)
            {
                r.Pfad = f.Pfad;
                r.Um = f.Um;
                r.Id = f.Id;
                if (r.Namen != null) r.Namen = NamenZahlen(f.Kette[f.Kette.Length - 1 - r.Hoehe]);
            }
            vater = f.Vater;
            return f.E;
        }

        /// <summary>
        /// Der schnelle Weg: Am alten Platz steht noch dasselbe Element (gleiche Kennung) und, wo es darauf ankommt, in derselben Zeile.
        /// Dafür wird nur der Weg dorthin und diese eine Zeile gelesen. Erst wenn das nicht passt, kommt das ganze Fenster dran.
        /// Genommen wird nur, was nachweislich dasselbe ist, nie ein bloß gleich aussehender Nachbar. Pfad = null: Es hat sich nichts geändert.
        /// </summary>
        static Fund Finden(IntPtr h, int nr, Refs.Eintrag r)
        {
            var wurzel = AutomationElement.FromHandle(h);
            if (r.Pfad.Length == 0) return new Fund { E = wurzel };      // das Fenster selbst, auch wenn sein Titel inzwischen anders lautet
            var weg = new List<AutomationElement>();
            var da = Gehe(wurzel, r.Pfad, r.Fp, weg);
            if (da != null && r.Id.Length > 0 && IdVon(da) == r.Id && ((!r.Fest && !r.Teil) || UmStimmt(weg, r))) return new Fund { E = da, Vater = weg[weg.Count - 2], Teilfenster = Teilfenster(weg) };

            var baum = Baue(wurzel, LeseAnfrage(), EbeneAnfrage(), 0, new int[1]);
            var funde = new List<Fund>();
            SucheFp(baum, new List<int>(), new List<Elem>(), r, funde);
            var f = Waehle(funde, r);
            if (f == null) throw new Exception(Veraltet(nr));
            weg.Clear();
            f.E = Gehe(wurzel, f.Pfad, r.Fp, weg);
            if (f.E == null || (f.Id.Length > 0 && IdVon(f.E) != f.Id)) throw new Exception(Veraltet(nr));      // hat sich zwischen Lesen und Hingehen noch einmal verschoben
            f.Teilfenster = Teilfenster(weg);
            f.Vater = weg[weg.Count - 2];
            return f;
        }

        static IntPtr Teilfenster(List<AutomationElement> weg)
        {
            for (int i = weg.Count - 1; i > 0; i--)
            {
                int t = weg[i].Cached.NativeWindowHandle;
                if (t != 0) return (IntPtr)t;
            }
            return IntPtr.Zero;
        }

        /// <summary>Welcher der gleich beschrifteten Funde ist das gemeinte Element? null, wenn es sich nicht sicher sagen lässt.</summary>
        static Fund Waehle(List<Fund> funde, Refs.Eintrag r)
        {
            if (r.Id.Length > 0)
            {
                var selbe = funde.Where(x => x.Id == r.Id).ToList();
                if (selbe.Count == 1)
                {
                    var s = selbe[0];
                    if (s.Um == r.Um || (!r.Fest && (!r.Teil || funde.Count == 1))) return s;
                    // Das einzige seiner Art, und in seiner Zeile ist nur etwas dazugekommen oder weggefallen (Untermenü auf oder zu):
                    // dieselbe Zeile. Steht dort dagegen anderer Text, wurde sie für etwas anderes wiederverwendet.
                    if (r.Namen != null && funde.Count == 1 && s.Kette.Length > r.Hoehe)
                    {
                        var jetzt = NamenZahlen(s.Kette[s.Kette.Length - 1 - r.Hoehe]);
                        if (r.Namen.All(jetzt.Contains) || jetzt.All(r.Namen.Contains)) return s;
                    }
                }
            }
            // Neu aufgebaut (Kennung weg) oder in einer anderen Zeile gelandet: Dann zählt die Umgebung, und die muss eindeutig sein.
            var gleich = funde.Where(x => x.Um == r.Um).ToList();
            if (gleich.Count == 1 && !r.Doppelt && (!r.Teil || r.Hoehe > 0 || funde.Count == 1)) return gleich[0];
            // Feste Kennung des Programmierers (AutomationId), beim Lesen wie jetzt nur einmal vorhanden.
            if (funde.Count == 1 && !r.Fest && funde[0].Kette[funde[0].Kette.Length - 1].AutoId.Length > 0) return funde[0];
            // Programme ohne Kennungen: Ist nichts dazugekommen und nichts verschwunden, gilt der alte Platz.
            if (r.Id.Length == 0 && !r.Teil && funde.Count == r.Gleiche) return (r.Fest ? gleich : funde).FirstOrDefault(x => x.Pfad.SequenceEqual(r.Pfad));
            return null;
        }

        /// <summary>Steht das Element noch in derselben Umgebung wie beim Lesen? Liest nur die Zeile, nicht das Fenster.</summary>
        static bool UmStimmt(List<AutomationElement> weg, Refs.Eintrag r)
        {
            int hoch = Math.Max(r.Hoehe, r.Nachbarn ? 1 : 0);
            if (hoch == 0 || hoch >= weg.Count) return false;
            try
            {
                var rest = r.Pfad.Skip(r.Pfad.Length - hoch).ToArray();
                var kette = Kette(Baue(weg[weg.Count - 1 - hoch], LeseAnfrage(), EbeneAnfrage(), 0, new int[1]), rest);
                return kette != null && Zeichen(kette[hoch]) == r.Fp && IdText(kette[hoch].Id) == r.Id && Merkmal(kette, rest[hoch - 1], r.Fp, r.Hoehe, r.Nachbarn) == r.Um;
            }
            catch { return false; }      // dann entscheidet der Blick auf das ganze Fenster
        }

        /// <summary>Geht den gemerkten Weg und sammelt die Stationen (das Fenster zuerst). null, wenn dort nichts oder etwas anderes steht.</summary>
        static AutomationElement Gehe(AutomationElement e, int[] pfad, string fp, List<AutomationElement> weg)
        {
            var cr = KinderAnfrage();
            weg.Add(e);
            try
            {
                foreach (int i in pfad)
                {
                    var k = e.GetUpdatedCache(cr).CachedChildren;
                    if (i >= k.Count) return null;
                    e = k[i];
                    weg.Add(e);
                }
                var c = e.Current;
                return Fp(c.ControlType, c.AutomationId ?? "", (c.Name ?? "").Trim()) == fp ? e : null;
            }
            catch (ElementNotAvailableException) { return null; }      // unterwegs verschwunden: Dann hilft nur der Blick auf das ganze Fenster
        }

        // ---------------------------------------------------------------- Lesen

        class Gang
        {
            public StringBuilder Sb = new StringBuilder();
            public int Zeilen, Mehr, Anzahl, Treffer;
            public IntPtr Hwnd;
            public string Filter, Typ;
            public bool Alles, NurZaehlen;
            public int Max;
            public List<int> Neue = new List<int>();

            /// <summary>Lange Seite: nur Überschriften und Bedienbares zeigen, Fließtext nur zählen.</summary>
            public bool Uebersicht;
            public int Weggelassen;
        }

        /// <summary>Ein Element eines Fensters, fertig ausgelesen.</summary>
        class Elem
        {
            public ControlType Ct;
            public string Name = "", AutoId = "", Wert;
            public bool An = true, Verdeckt, Passwort, Fokus, Ueberschrift;
            public object Schalter, Gewaehlt, Klappe;
            public object Stand, Von, Bis;          // Schieberegler und andere Zahlen-Regler
            public Elem[] Kinder = Keine;
            public int[] Id;                        // RuntimeId
            public string F;                        // Prüfzeichen, erst bei Bedarf berechnet
            public static readonly Elem[] Keine = new Elem[0];
        }

        /// <summary>
        /// Eine einzelne Angabe zu einem Element, null wenn das Programm sie verweigert. Manche gewöhnlichen Windows-Fenster melden für ein einzelnes
        /// Element statt eines Wertes einen Fehler. Daran darf nicht das Lesen des ganzen Fensters scheitern.
        /// </summary>
        static object Angabe(AutomationElement e, AutomationProperty was)
        {
            try { return e.GetCachedPropertyValue(was, true); } catch (InvalidOperationException) { return null; }
        }

        static Elem AusCache(AutomationElement e, bool mitKindern)
        {
            var c = e.Cached;
            var k = new Elem();
            try { k.Ct = c.ControlType ?? ControlType.Custom; } catch (InvalidOperationException) { k.Ct = ControlType.Custom; }
            try { k.Name = (c.Name ?? "").Trim(); } catch (InvalidOperationException) { k.Name = ""; }
            try { k.AutoId = c.AutomationId ?? ""; } catch (InvalidOperationException) { k.AutoId = ""; }
            try { k.Verdeckt = c.IsOffscreen; } catch { }
            // Im Zweifel geschützt: Lässt sich nicht feststellen, ob es ein Passwortfeld ist, wird der Inhalt nicht gelesen.
            try { k.Passwort = c.IsPassword; } catch { k.Passwort = true; }
            try { k.An = c.IsEnabled; } catch { }
            try { string art = c.LocalizedControlType ?? ""; k.Ueberschrift = Enthaelt(art, "heading") || Enthaelt(art, "berschrift"); } catch { }
            // Der Name der Art hängt von der Anzeigesprache ab, die Überschriften-Ebene nicht.
            try { object ebene = e.GetCachedPropertyValue(AutomationElement.HeadingLevelProperty, true); if (ebene is Enum && Convert.ToInt32(ebene) > 0) k.Ueberschrift = true; } catch { }
            try { k.Id = e.GetCachedPropertyValue(AutomationElement.RuntimeIdProperty, true) as int[]; } catch { }
            try { k.Fokus = c.HasKeyboardFocus; } catch { }
            object v = Angabe(e, ValuePattern.ValueProperty);
            if (v is string && !k.Passwort) k.Wert = (string)v;
            k.Schalter = Angabe(e, TogglePattern.ToggleStateProperty);
            k.Gewaehlt = Angabe(e, SelectionItemPattern.IsSelectedProperty);
            k.Klappe = Angabe(e, ExpandCollapsePattern.ExpandCollapseStateProperty);
            k.Stand = Angabe(e, RangeValuePattern.ValueProperty);
            k.Von = Angabe(e, RangeValuePattern.MinimumProperty);
            k.Bis = Angabe(e, RangeValuePattern.MaximumProperty);
            if (mitKindern)
            {
                var ch = e.CachedChildren;
                if (ch.Count > 0)
                {
                    k.Kinder = new Elem[ch.Count];
                    for (int i = 0; i < ch.Count; i++) k.Kinder[i] = AusCache(ch[i], true);
                }
            }
            return k;
        }

        static CacheRequest EbeneAnfrage()
        {
            var cr = LeseAnfrage();
            cr.TreeScope = TreeScope.Element | TreeScope.Children;
            cr.AutomationElementMode = AutomationElementMode.Full;
            return cr;
        }

        /// <summary>
        /// Liest einen Teilbaum. Normal in einem Rutsch. Manche Programme (z. B. Fenster mit eingebettetem Browser)
        /// bringen das Sammel-Lesen zum Stolpern – dann geht es an dieser Stelle Ebene für Ebene weiter.
        /// </summary>
        static Elem Baue(AutomationElement start, CacheRequest ganz, CacheRequest ebene, int tiefe, int[] umwege)
        {
            try { return AusCache(start.GetUpdatedCache(ganz), true); }
            catch (ElementNotAvailableException) { throw; }
            catch (Exception)
            {
                if (tiefe > 60 || ++umwege[0] > 400) throw;
            }
            var eb = start.GetUpdatedCache(ebene);
            var k = AusCache(eb, false);
            var ch = eb.CachedChildren;
            if (ch.Count > 0)
            {
                k.Kinder = new Elem[ch.Count];
                for (int i = 0; i < ch.Count; i++)
                {
                    try { k.Kinder[i] = Baue(ch[i], ganz, ebene, tiefe + 1, umwege); }
                    catch { k.Kinder[i] = AusCache(ch[i], false); }
                }
            }
            return k;
        }

        static bool LeeresDokument(Elem e)
        {
            if (e.Ct == ControlType.Document && e.Kinder.Length == 0) return true;
            for (int i = 0; i < e.Kinder.Length; i++) if (LeeresDokument(e.Kinder[i])) return true;
            return false;
        }

        /// <summary>Fenster, bei denen schon einmal auf eingebettete Seiten (Rahmen) gewartet wurde.</summary>
        static readonly HashSet<IntPtr> gewartet = new HashSet<IntPtr>();

        /// <param name="geduld">So oft wird je 0,35 s gewartet, falls eine Webseite noch leer ist.</param>
        static Elem HoleBaum(IntPtr hwnd, int unter, List<int> basis, int zeitMs, int geduld, out IntPtr fenster, out AutomationElement vater)
        {
            vater = null;
            AutomationElement start;
            fenster = hwnd;
            if (unter > 0)
            {
                start = Loese(unter, out fenster, out vater);
                basis.AddRange(Refs.Hole(unter).Pfad);
            }
            else
            {
                var h = hwnd;
                start = MitZeit(() => AutomationElement.FromHandle(h), 5000, "Fenster öffnen");
            }
            var ganz = LeseAnfrage();
            var ebene = EbeneAnfrage();
            var baum = MitZeit(() => Baue(start, ganz, ebene, 0, new int[1]), zeitMs, "Fenster lesen");
            // Browser bauen die lesbare Fassung einer Seite erst beim ersten Zugriff auf. Ist die Seite noch leer, kurz warten und neu lesen,
            // sonst sieht die KI nur die Leisten des Browsers und hält die Seite für unlesbar. Gilt auch für eingebettete Browser (WebView2).
            bool? leer = SeiteLeer(baum);
            if (leer == true && !Win.IsIconic(fenster) && Win.HatBrowser(fenster))
                for (int i = 0; i < geduld && leer == true; i++)
                {
                    Thread.Sleep(350);
                    baum = MitZeit(() => Baue(start, ganz, ebene, 0, new int[1]), zeitMs, "Fenster lesen");
                    leer = SeiteLeer(baum);
                }
            else if (leer == false && Win.IstChromium(fenster) && !gewartet.Contains(fenster))
            {
                // Rahmen in der Seite kommen nach. Nur beim ersten Mal warten: Leere Werbe-Rahmen bleiben für immer leer.
                gewartet.Add(fenster);
                if (LeeresDokument(baum))
                {
                    Thread.Sleep(1000);
                    baum = MitZeit(() => Baue(start, ganz, ebene, 0, new int[1]), zeitMs, "Fenster lesen");
                }
            }
            return baum;
        }

        /// <summary>Fensterinhalt als Textliste. Jede Zeile: Nummer, Art, "Name", Wert und Zustand.</summary>
        const int UebersichtAb = 120;

        public static string Lesen(IntPtr hwnd, int unter, string filter, string typ, bool alles, int max, int zeitMs, bool kurzBeiLangem = false)
        {
            var basis = new List<int>();
            IntPtr fenster;
            AutomationElement vater;
            var baum = HoleBaum(hwnd, unter, basis, zeitMs, 6, out fenster, out vater);
            bool mini = Win.IsIconic(fenster);
            var g = new Gang { Hwnd = fenster, Filter = string.IsNullOrEmpty(filter) ? null : filter, Typ = string.IsNullOrEmpty(typ) ? null : typ, Alles = alles || mini, Max = max <= 0 ? 250 : max };
            if (kurzBeiLangem && unter <= 0 && g.Filter == null && g.Typ == null && !alles && SeiteLeer(baum) == false)
            {
                // Erst nur zählen, damit für die lange Fassung keine Nummern verbraucht werden.
                var probe = new Gang { Hwnd = fenster, Alles = mini, Max = int.MaxValue, NurZaehlen = true };
                Geh(baum, basis, 0, null, probe, true);
                if (probe.Treffer > UebersichtAb) g = new Gang { Hwnd = fenster, Alles = mini, Max = UebersichtAb, Uebersicht = true };
            }
            Geh(baum, basis, 0, null, g, true);
            Merke(baum, g.Neue, unter, vater);

            var f = Win.Info(fenster);
            var kopf = "Fenster 0x" + fenster.ToInt64().ToString("X") + " " + f.Prozess + " \"" + Kurz(f.Titel, 90) + "\"" + (mini ? " [minimiert]" : "") + (f.Vorn ? " [vorn]" : "");
            if (g.Zeilen == 0)
                return kopf + "\n" + (g.Filter != null || g.Typ != null ? "Nichts gefunden." : "Das Fenster liefert keine lesbaren Elemente. Dann hilft nur ein Bild (bild).");
            string fuss = g.Mehr > 0 ? "… " + g.Mehr + " weitere Zeilen. Eingrenzen mit unter=<Nummer> oder suche=<Text>, oder max erhöhen.\n" : "";
            if (g.Uebersicht) fuss = "… Übersicht einer langen Seite: " + g.Weggelassen + " Textzeilen" + (g.Mehr > 0 ? " und " + g.Mehr + " weitere Bedienelemente" : "") + " weggelassen. Mit suche, typ oder unter=<Nummer> gezielt lesen; max=250 zeigt alles der Reihe nach, text am Document den reinen Seitentext.\n";
            return kopf + "\n" + g.Sb + fuss;
        }

        /// <summary>true = es gibt eine Webseite, aber noch ohne Inhalt; false = mit Inhalt; null = keine Webseite gefunden.</summary>
        static bool? SeiteLeer(Elem e)
        {
            if (e.Ct == ControlType.Document) return e.Kinder.Length == 0;
            bool? r = null;
            foreach (var k in e.Kinder)
            {
                var x = SeiteLeer(k);
                if (x == false) return false;
                if (x == true) r = true;
            }
            return r;
        }

        /// <summary>Zählt Treffer, ohne Nummern zu vergeben (für warten).</summary>
        public static int Zaehle(IntPtr hwnd, string filter, string typ, int zeitMs)
        {
            var basis = new List<int>();
            IntPtr fenster;
            var baum = HoleBaum(hwnd, 0, basis, zeitMs, 3, out fenster, out _);
            var g = new Gang { Hwnd = fenster, Filter = string.IsNullOrEmpty(filter) ? null : filter, Typ = string.IsNullOrEmpty(typ) ? null : typ, Alles = true, Max = int.MaxValue, NurZaehlen = true };
            Geh(baum, basis, 0, null, g, true);
            return g.Treffer;
        }

        /// <summary>Das Element mit dem Tastaturfokus in diesem Fenster, kurz beschrieben. null, wenn keins oder nicht schnell genug gefunden.</summary>
        public static string Marke(IntPtr top, int zeitMs)
        {
            try
            {
                return MitZeit(() =>
                {
                    var e = AutomationElement.FromHandle(top).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.HasKeyboardFocusProperty, true));
                    if (e == null) return null;
                    var c = e.Current;
                    if (c.ControlType == ControlType.Document || c.ControlType == ControlType.Pane || c.ControlType == ControlType.Window) return null;
                    return TypName(c.ControlType) + " \"" + Kurz(c.Name, 60) + "\"" + (c.IsPassword ? " (Passwortfeld)" : "");
                }, zeitMs, "Schreibmarke suchen");
            }
            catch { return null; }
        }

        /// <summary>Gehört das in die Übersicht einer langen Seite? Überschriften, Felder, Knöpfe, Links – kein Fließtext.</summary>
        static bool InUebersicht(Elem e)
        {
            var t = e.Ct;
            if (e.Ueberschrift || e.Fokus) return e.Name.Length > 0;
            if (e.Gewaehlt is bool || e.Klappe is ExpandCollapseState) return true;      // wählbare Zeilen (Postfach, Tabelle) und alles zum Aufklappen
            if (t == ControlType.Hyperlink || t == ControlType.Button) return e.Name.Length > 0;
            return t == ControlType.Edit || t == ControlType.ComboBox || t == ControlType.CheckBox || t == ControlType.RadioButton || t == ControlType.Document ||
                   t == ControlType.TabItem || t == ControlType.MenuItem || t == ControlType.Slider || t == ControlType.Spinner || t == ControlType.Window;
        }

        static void Geh(Elem e, List<int> pfad, int tiefe, string elternName, Gang g, bool wurzel)
        {
            g.Anzahl++;
            ControlType ct = e.Ct;
            if (ct == ControlType.ScrollBar || ct == ControlType.Thumb) return;      // Rollbalken sind nur Lärm

            string typ = TypName(ct);
            string name = e.Name, autoId = e.AutoId, wert = e.Wert;
            bool verdeckt = e.Verdeckt, passwort = e.Passwort;

            bool zeigen;
            bool sucht = g.Filter != null || g.Typ != null;
            if (sucht)
            {
                zeigen = (g.Filter == null || Enthaelt(name, g.Filter) || Enthaelt(wert, g.Filter) || Enthaelt(autoId, g.Filter))
                         && (g.Typ == null || Enthaelt(typ, g.Typ));
            }
            else
            {
                zeigen = wurzel || g.Alles || !verdeckt;
                if (zeigen && !wurzel)
                {
                    bool leer = name.Length == 0 && string.IsNullOrEmpty(wert);
                    if (leer && (ct == ControlType.Pane || ct == ControlType.Group || ct == ControlType.Custom || ct == ControlType.Separator ||
                                 ct == ControlType.Image || ct == ControlType.Text || ct == ControlType.ToolBar || ct == ControlType.TitleBar)) zeigen = false;
                    if (ct == ControlType.Text && name == elternName) zeigen = false;     // doppelte Beschriftung
                }
            }

            if (zeigen && g.Uebersicht && !wurzel && !InUebersicht(e)) { zeigen = false; if (name.Length > 0) g.Weggelassen++; }

            if (zeigen)
            {
                g.Treffer++;
                if (g.NurZaehlen) { }
                else if (g.Zeilen >= g.Max) g.Mehr++;
                else
                {
                    g.Zeilen++;
                    int nr = Refs.Neu(g.Hwnd, pfad, Zeichen(e));
                    g.Neue.Add(nr);
                    var sb = g.Sb;
                    if (!sucht) sb.Append(' ', Math.Min(tiefe, 14));
                    sb.Append(nr).Append(' ').Append(typ);
                    if (name.Length > 0) sb.Append(" \"").Append(Kurz(name, 110)).Append('"');
                    else if (autoId.Length > 0) sb.Append(" #").Append(Kurz(autoId, 40));
                    if (e.Ueberschrift) sb.Append(" (Überschrift)");
                    if (passwort) sb.Append(" =‹Passwort›");
                    else if (e.Stand is double)
                    {
                        sb.Append(" =").Append(Zahl((double)e.Stand));
                        if (e.Von is double && e.Bis is double) sb.Append(" (").Append(Zahl((double)e.Von)).Append(" bis ").Append(Zahl((double)e.Bis)).Append(')');
                    }
                    else if (!string.IsNullOrEmpty(wert) && wert != name) sb.Append(" =\"").Append(Kurz(wert, 110)).Append('"');

                    if (!e.An) sb.Append(" [aus]");
                    if (e.Schalter is ToggleState) sb.Append((ToggleState)e.Schalter == ToggleState.On ? " [x]" : (ToggleState)e.Schalter == ToggleState.Off ? " [ ]" : " [-]");
                    if (e.Gewaehlt is bool && (bool)e.Gewaehlt) sb.Append(" [gewählt]");
                    if (e.Klappe is ExpandCollapseState)
                    {
                        var es = (ExpandCollapseState)e.Klappe;
                        if (es == ExpandCollapseState.Expanded) sb.Append(" [offen]");
                        else if (es == ExpandCollapseState.Collapsed) sb.Append(" [zu]");
                    }
                    if (e.Fokus) sb.Append(" [Fokus]");
                    if (verdeckt && !wurzel) sb.Append(" [verdeckt]");
                    sb.Append('\n');
                }
            }

            string weiter = zeigen && name.Length > 0 ? name : elternName;
            int naechsteTiefe = zeigen && !sucht ? tiefe + 1 : tiefe;
            var kinder = e.Kinder;
            for (int i = 0; i < kinder.Length; i++)
            {
                pfad.Add(i);
                Geh(kinder[i], pfad, naechsteTiefe, weiter, g, false);
                pfad.RemoveAt(pfad.Count - 1);
            }
        }

        // ---------------------------------------------------------------- Element nach Namen finden

        class Kandidat
        {
            public int[] Pfad;
            public ControlType Ct;
            public string AutoId, Name;
            public int Punkte;
        }

        /// <summary>Sucht ein Element nach Name (und Art) und gibt seine Nummer zurück. Wartet bis zu warteMs, falls es noch nicht da ist.</summary>
        public static int FindeNr(IntPtr hwnd, string name, string typ, int warteMs)
        {
            if (string.IsNullOrEmpty(name)) throw new Exception("Es fehlt die Angabe name.");
            if (string.IsNullOrEmpty(typ)) typ = null;
            var ende = DateTime.UtcNow.AddMilliseconds(Math.Max(0, warteMs));
            while (true)
            {
                var basis = new List<int>();
                IntPtr fenster;
                var baum = HoleBaum(hwnd, 0, basis, 10000, 3, out fenster, out _);
                Kandidat best = null;
                Suche(baum, basis, name, typ, ref best);
                if (best != null)
                {
                    int gleiche = 0;
                    ZaehleGleiche(baum, best, ref gleiche);
                    if (gleiche > 1) Program.Notiz = "Achtung: " + gleiche + " Elemente heißen \"" + Kurz(best.Name, 40) + "\", genommen wurde das erste. Für ein bestimmtes die Nummer aus lesen nehmen.";
                    int nr = Refs.Neu(fenster, new List<int>(best.Pfad), Fp(best.Ct, best.AutoId, best.Name));
                    Merke(baum, new List<int> { nr }, 0);
                    return nr;
                }
                if (DateTime.UtcNow >= ende)
                {
                    var namen = new List<string>();
                    SammleNamen(baum, namen);
                    string da = Fehlerhilfe.Aehnlich(name, namen, 12);
                    throw new Exception("Kein Element mit dem Namen \"" + name + "\"" + (typ != null ? " und der Art " + typ : "") + " gefunden." + (da.Length > 0 ? " Zu sehen sind zum Beispiel: " + da + "." : ""));
                }
                Thread.Sleep(150);
            }
        }

        static void ZaehleGleiche(Elem e, Kandidat k, ref int n)
        {
            if (e.Ct == k.Ct && !e.Verdeckt && e.An && e.Name == k.Name && e.Name.Length > 0) n++;
            foreach (var x in e.Kinder) ZaehleGleiche(x, k, ref n);
        }

        /// <summary>Namen der bedienbaren, sichtbaren Elemente – für die Fehlermeldung, wenn der gesuchte Name nicht dabei ist.</summary>
        static void SammleNamen(Elem e, List<string> namen)
        {
            if (namen.Count > 400) return;
            if (e.Name.Length > 0 && !e.Verdeckt && e.Ct != ControlType.Text && e.Ct != ControlType.Image && e.Ct != ControlType.Window && e.Ct != ControlType.Pane && e.Ct != ControlType.Group) namen.Add(e.Name);
            foreach (var k in e.Kinder) SammleNamen(k, namen);
        }

        static void Suche(Elem e, List<int> pfad, string name, string typ, ref Kandidat best)
        {
            ControlType ct = e.Ct;
            if (ct == ControlType.ScrollBar || ct == ControlType.Thumb) return;
            string n = e.Name, id = e.AutoId;
            int punkte = 0;
            if (typ == null || Enthaelt(TypName(ct), typ))
            {
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) punkte = 8;
                else if (string.Equals(id, name, StringComparison.OrdinalIgnoreCase)) punkte = 7;
                else if (n.StartsWith(name, StringComparison.OrdinalIgnoreCase)) punkte = 4;
                else if (Enthaelt(n, name)) punkte = 2;
            }
            if (punkte > 0)
            {
                if (e.An) punkte++;
                if (!e.Verdeckt) punkte++;
                if (ct != ControlType.Text && ct != ControlType.Image) punkte++;      // lieber das bedienbare Element als seine Beschriftung
                if (best == null || punkte > best.Punkte) best = new Kandidat { Pfad = pfad.ToArray(), Ct = ct, AutoId = id, Name = n, Punkte = punkte };
            }
            for (int i = 0; i < e.Kinder.Length; i++)
            {
                pfad.Add(i);
                Suche(e.Kinder[i], pfad, name, typ, ref best);
                pfad.RemoveAt(pfad.Count - 1);
            }
        }

        // ---------------------------------------------------------------- Bedienen

        static string Wer(AutomationElement.AutomationElementInformation c)
        {
            return TypName(c.ControlType) + " \"" + Kurz(c.Name, 60) + "\"";
        }

        public static string Druecken(int nr, string aktion)
        {
            IntPtr hwnd;
            var e = Loese(nr, out hwnd);
            var c = e.Current;
            if (!c.IsEnabled) throw new Exception(Wer(c) + " ist deaktiviert.");
            string wer = Wer(c);
            aktion = (aktion ?? "").ToLowerInvariant();
            object p;

            // Klassische Menüleisten lassen sich auf dem versteckten Bildschirm nicht aufklappen (dort gibt es keinen Vordergrund).
            // Der Menüpunkt wird stattdessen direkt ausgelöst; bei einem Untermenü kommen dessen Einträge als Text zurück.
            if (Program.AmSchirm && c.ControlType == ControlType.MenuItem && !string.IsNullOrEmpty(c.Name) && aktion != "waehlen" && aktion != "wählen")
            {
                string direkt = Win.MenueDirekt(hwnd, c.Name);
                if (direkt != null) return direkt;
            }

            if (aktion == "waehlen" || aktion == "wählen")
            {
                Win.Schutz(hwnd, wer + " auszuwählen");
                if (!e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p)) throw new Exception(wer + " lässt sich nicht auswählen.");
                var sp = (SelectionItemPattern)p;
                bool da = Wirk(() => sp.Select(), 3000);
                if (da) MeldeListenwahl(e, hwnd);
                return wer + " ausgewählt." + (da ? "" : NochOffen);
            }
            if (aktion == "aufklappen" || aktion == "zuklappen")
            {
                Win.Schutz(hwnd, wer + " auf- oder zuzuklappen");
                if (!e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p)) throw new Exception(wer + " lässt sich nicht auf- oder zuklappen.");
                var ep = (ExpandCollapsePattern)p;
                bool auf = aktion == "aufklappen";
                bool da = Wirk(() => { if (auf) ep.Expand(); else ep.Collapse(); }, 3000);
                return wer + (auf ? " aufgeklappt." : " zugeklappt.") + (da ? "" : NochOffen);
            }

            // Browser-Fenster (Chromium) holen sich beim Betätigen über die Bedienschnittstelle selbst nach vorn.
            // Ein Klick als Fensternachricht tut dasselbe, ohne dem Nutzer den Fokus zu nehmen.
            if (Win.IstChromium(NaechstesHandle(e, hwnd)) && !Win.IsIconic(hwnd))
            {
                try
                {
                    if (c.IsOffscreen && !Win.Geschuetzt(hwnd) && e.TryGetCurrentPattern(ScrollItemPattern.Pattern, out p))
                    {
                        var sip = (ScrollItemPattern)p;
                        Mach(() => sip.ScrollIntoView(), 2000);
                        Thread.Sleep(200);
                        c = e.Current;
                    }
                    var rc = c.BoundingRectangle;
                    if (!c.IsOffscreen && !rc.IsEmpty && rc.Width > 1 && rc.Height > 1)
                    {
                        Win.KlickPost(hwnd, new POINT { X = (int)(rc.X + rc.Width / 2), Y = (int)(rc.Y + rc.Height / 2) }, false, false);
                        return wer + " angeklickt.";
                    }
                }
                catch (ElementNotAvailableException) { throw; }
                catch { }
            }

            // Klassische Windows-Knöpfe (z. B. im Dateifenster): der Klick wird dem Fenster als Nachricht gemeldet.
            // Das braucht keinen Fokus – anders als das Betätigen über die Bedienschnittstelle, das das Fenster aktiviert.
            IntPtr eigen = (IntPtr)c.NativeWindowHandle;
            if (eigen != IntPtr.Zero && c.ControlType == ControlType.Button && Win.Klasse(eigen).IndexOf("BUTTON", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                IntPtr eltern = Win.GetParent(eigen);
                int id = Win.GetDlgCtrlID(eigen);
                if (eltern != IntPtr.Zero)
                {
                    Win.Schutz(hwnd, wer + " zu drücken");      // im Vollbild noch nicht nachgewiesen fokusfrei, deshalb dort aufgeschoben
                    Program.Unterwegs = true;
                    Win.PostMessageW(eltern, 0x0111, (IntPtr)(id & 0xFFFF), eigen);      // WM_COMMAND, BN_CLICKED
                    return wer + " gedrückt.";
                }
            }

            // Klassische Häkchen und Auswahlpunkte: Klick als Nachricht ans Feld selbst; kommt er nicht an, Zustand setzen und dem Fenster melden.
            if (eigen != IntPtr.Zero && (c.ControlType == ControlType.CheckBox || c.ControlType == ControlType.RadioButton) &&
                Win.Klasse(eigen).IndexOf("BUTTON", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                Win.Schutz(hwnd, wer + " umzuschalten");
                // Der Stand kommt zuerst von der Bedienschnittstelle: Sie stimmt auch bei selbst gezeichneten Kästchen,
                // die auf die Frage an das Feld (BM_GETCHECK) immer „aus“ antworten.
                object tpo;
                TogglePattern tgl = e.TryGetCurrentPattern(TogglePattern.Pattern, out tpo) ? (TogglePattern)tpo : null;
                Func<long> lies = () =>
                {
                    if (tgl != null) { try { return tgl.Current.ToggleState == ToggleState.On ? 1 : 0; } catch { } }
                    IntPtr erg;
                    Win.SendeNachricht(eigen, 0x00F0, IntPtr.Zero, IntPtr.Zero, 2, 1500, out erg);       // BM_GETCHECK
                    return erg.ToInt64();
                };
                long vorher = lies(), jetzt = vorher;
                Program.Unterwegs = true;
                Win.PostMessageW(eigen, 0x00F5, IntPtr.Zero, IntPtr.Zero);                               // BM_CLICK
                for (int i = 0; i < 10 && jetzt == vorher; i++)
                {
                    Thread.Sleep(60);
                    jetzt = lies();
                }
                if (jetzt == vorher && !(c.ControlType == ControlType.RadioButton && vorher == 1))
                {
                    long neu = c.ControlType == ControlType.RadioButton ? 1 : (vorher == 1 ? 0 : 1);
                    IntPtr erg2;
                    Win.SendeNachricht(eigen, 0x00F1, (IntPtr)neu, IntPtr.Zero, 2, 1500, out erg2);      // BM_SETCHECK
                    IntPtr eltern = Win.GetParent(eigen);
                    if (eltern != IntPtr.Zero) Win.PostMessageW(eltern, 0x0111, (IntPtr)(Win.GetDlgCtrlID(eigen) & 0xFFFF), eigen);
                    for (int i = 0; i < 5; i++)
                    {
                        jetzt = lies();
                        if (jetzt != vorher) break;
                        Thread.Sleep(60);
                    }
                }
                return wer + " umgeschaltet. Jetzt: " + (jetzt == 1 ? "an." : "aus.");
            }

            // Alles Weitere läuft über die Windows-Bedienschnittstelle und kann das Zielfenster nach vorn holen: nicht im Vollbild.
            Win.Schutz(hwnd, wer + " zu betätigen");

            if (e.TryGetCurrentPattern(InvokePattern.Pattern, out p))
            {
                var ip = (InvokePattern)p;
                bool fertig = Wirk(() => ip.Invoke(), 2500);
                return wer + " gedrückt." + (fertig ? "" : NochOffen);
            }
            if (e.TryGetCurrentPattern(TogglePattern.Pattern, out p))
            {
                var tp = (TogglePattern)p;
                if (!Wirk(() => tp.Toggle(), 2500)) throw KeineAntwort(wer, 2500);      // nicht nachlesen: das Programm hängt, der Stand ist offen
                string st = "";
                try { st = tp.Current.ToggleState == ToggleState.On ? " Jetzt: an." : " Jetzt: aus."; } catch { }
                return wer + " umgeschaltet." + st;
            }
            if (e.TryGetCurrentPattern(SelectionItemPattern.Pattern, out p))
            {
                var sp = (SelectionItemPattern)p;
                bool da = Wirk(() => sp.Select(), 2500);
                if (da) MeldeListenwahl(e, hwnd);
                return wer + " ausgewählt." + (da ? "" : NochOffen);
            }
            if (e.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out p))
            {
                var ep = (ExpandCollapsePattern)p;
                bool offen = ep.Current.ExpandCollapseState == ExpandCollapseState.Expanded;
                bool da = Wirk(() => { if (offen) ep.Collapse(); else ep.Expand(); }, 2500);
                return wer + (offen ? " zugeklappt." : " aufgeklappt.") + (da ? "" : NochOffen);
            }
            var r = c.BoundingRectangle;
            if (r.IsEmpty || r.Width <= 0) throw new Exception(wer + " hat keine Bedienmöglichkeit und keine Fläche.");
            var pt = new POINT { X = (int)(r.X + r.Width / 2), Y = (int)(r.Y + r.Height / 2) };
            return wer + " hat kein eigenes Bedienmuster. " + Win.KlickPost(hwnd, pt, false, false) + ".";
        }

        static string Wert(ValuePattern vp)
        {
            try { return vp.Current.Value ?? ""; } catch { return null; }
        }

        static bool Gleich(string ist, string soll)
        {
            if (ist == null) return false;
            return ist.Replace("\r\n", "\n").TrimEnd('\n', '\r', ' ') == soll.Replace("\r\n", "\n").TrimEnd('\n', '\r', ' ');
        }

        /// <summary>Wartet kurz, bis im Feld der gewünschte Text steht.</summary>
        static bool Steht(ValuePattern vp, string soll)
        {
            for (int i = 0; i < 7; i++)
            {
                Thread.Sleep(70);
                string ist = Wert(vp);
                if (ist == null) return false;
                if (Gleich(ist, soll)) return true;
            }
            return false;
        }

        public static string Schreiben(int nr, string text)
        {
            if (text == null) throw new Exception("Es fehlt die Angabe text.");
            IntPtr hwnd;
            var e = Loese(nr, out hwnd);
            var c = e.Current;
            PasswortSperre(e, "Passwortfelder fülle ich nicht aus.");
            if (!c.IsEnabled) throw new Exception(Wer(c) + " ist deaktiviert.");
            string wer = Wer(c);
            ValuePattern vp = null;
            object p;
            // Schieberegler, Drehfelder und andere Zahlen-Regler: Der Wert wird direkt gestellt.
            if (e.TryGetCurrentPattern(RangeValuePattern.Pattern, out p))
            {
                string gestellt = Regler((RangeValuePattern)p, (IntPtr)c.NativeWindowHandle, c.ControlType, hwnd, wer, text);
                if (gestellt != null) return gestellt;
            }
            if (e.TryGetCurrentPattern(ValuePattern.Pattern, out p))
            {
                vp = (ValuePattern)p;
                if (vp.Current.IsReadOnly) vp = null;
            }
            IntPtr teil = NaechstesHandle(e, hwnd);

            // Felder in Webseiten: tippen statt setzen. Das Setzen holt das Browser-Fenster nach vorn,
            // und viele Seiten (Chat-Eingaben) übernehmen gesetzten Text gar nicht.
            if (vp != null && Win.IstChromium(teil) && text.IndexOf('\n') < 0 && text.Length <= 2000)
            {
                string alt = Wert(vp);
                if (alt != null && alt.Length <= 400 && alt.IndexOf('\n') < 0)
                {
                    if (alt.Length > 0) TastenAn(e, teil, hwnd, null, "ende" + string.Concat(Enumerable.Repeat(" backspace", alt.Count(z => !char.IsLowSurrogate(z)))));
                    TastenAn(e, teil, hwnd, text, null);
                    if (Steht(vp, text)) return "Text getippt in " + wer + " (" + text.Length + " Zeichen).";
                    string jetzt = Wert(vp);
                    if (jetzt != null && text.Length > 0 && jetzt.StartsWith(text, StringComparison.OrdinalIgnoreCase))
                        return "Text getippt in " + wer + " (" + text.Length + " Zeichen). Das Feld hat ihn selbst ergänzt zu " + jetzt.Length + " Zeichen.";
                }
            }

            // Ab hier ist im Vollbild noch nichts nachgewiesen fokusfrei, deshalb dort aufgeschoben.
            Win.Schutz(hwnd, "Text in " + wer + " zu setzen");

            // Klassische Windows-Eingabefelder (z. B. „Dateiname“ im Dateifenster): Text als Fensternachricht setzen. Braucht keinen Fokus.
            IntPtr feldH = (IntPtr)c.NativeWindowHandle;
            if (feldH != IntPtr.Zero && Win.Klasse(feldH).IndexOf("EDIT", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                IntPtr erg0;
                Program.Unterwegs = true;
                Win.SendMessageTimeoutW(feldH, 0x000C, IntPtr.Zero, text, 2, 4000, out erg0);
                Thread.Sleep(60);
                bool passt = vp != null ? Gleich(Wert(vp), text) : Win.GetWindowTextLengthW(feldH) == text.Length;
                if (passt) return "Text gesetzt in " + wer + " (" + text.Length + " Zeichen).";
            }

            if (vp != null)
            {
                var feld = vp;
                bool schonWas = Program.Unterwegs;
                if (!Wirk(() => feld.SetValue(text), 4000)) throw KeineAntwort(wer, 4000);      // nicht nachlesen: das Programm hängt, der Stand ist offen
                if (Steht(vp, text)) return "Text gesetzt in " + wer + " (" + text.Length + " Zeichen).";
                string ist = Wert(vp);
                if (ist == null) return "Text gesetzt in " + wer + " (" + text.Length + " Zeichen). Das Feld lässt sich nicht zurücklesen.";
                if (ist.Length == 0 && text.Length > 0)
                {
                    if (!schonWas) Program.Unterwegs = false;      // nachgelesen: hier ist sicher nichts angekommen, also ein klarer Fehler
                    throw new Exception(wer + " hat den Text nicht übernommen, das Feld ist leer geblieben. Versuch: das Feld erst mit druecken anwählen, dann tasten mit text.");
                }
                return "Text gesetzt in " + wer + ". Achtung: Im Feld steht jetzt etwas anderes als gewünscht (" + ist.Length + " statt " + text.Length + " Zeichen). Mit text nachlesen.";
            }
            IntPtr eh = (IntPtr)c.NativeWindowHandle;
            if (eh != IntPtr.Zero && (c.ControlType == ControlType.Edit || c.ControlType == ControlType.Document))
            {
                IntPtr erg;
                Program.Unterwegs = true;
                Win.SendMessageTimeoutW(eh, 0x000C, IntPtr.Zero, text, 2, 4000, out erg);
                return "Text per Fensternachricht gesetzt in " + wer + " (" + text.Length + " Zeichen).";
            }
            throw new Exception(wer + " nimmt Text nicht direkt an. Versuch: tasten mit nr und text.");
        }

        /// <summary>
        /// Klassische Listen wählen auf diesem Weg zwar den Eintrag aus, sagen ihrem Programm aber nichts davon: Es zeigt dann weiter das Alte an.
        /// Deshalb die Meldung nachreichen, die ein Mausklick ausgelöst hätte.
        /// </summary>
        static void MeldeListenwahl(AutomationElement e, IntPtr hwnd)
        {
            IntPtr h = NaechstesHandle(e, hwnd);
            string k = Win.Klasse(h);
            if (!k.StartsWith("ListBox", StringComparison.OrdinalIgnoreCase) && k.IndexOf(".LISTBOX.", StringComparison.OrdinalIgnoreCase) < 0) return;
            IntPtr eltern = Win.GetParent(h);
            if (eltern != IntPtr.Zero) Win.PostMessageW(eltern, 0x0111, (IntPtr)((1 << 16) | (Win.GetDlgCtrlID(h) & 0xFFFF)), h);      // WM_COMMAND, LBN_SELCHANGE
        }

        /// <summary>Dasselbe für klassische Schieberegler.</summary>
        static void MeldeRegler(IntPtr h, double soll)
        {
            if (h == IntPtr.Zero || Win.Klasse(h).IndexOf("msctls_trackbar32", StringComparison.OrdinalIgnoreCase) < 0) return;
            IntPtr eltern = Win.GetParent(h);
            if (eltern == IntPtr.Zero) return;
            uint roll = (Win.GetWindowLongW(h, -16) & 2) != 0 ? 0x0115u : 0x0114u;                                                     // TBS_VERT: WM_VSCROLL, sonst WM_HSCROLL
            Win.PostMessageW(eltern, roll, (IntPtr)((((int)soll & 0xFFFF) << 16) | 4), h);
            Win.PostMessageW(eltern, roll, (IntPtr)8, h);
        }

        /// <summary>Stellt einen Zahlen-Regler. null = der Text ist keine Zahl und das Element nimmt auch Text an (dann geht es dort weiter).</summary>
        static string Regler(RangeValuePattern rp, IntPtr regler, ControlType ct, IntPtr hwnd, string wer, string text)
        {
            double soll;
            if (!double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out soll))
            {
                if (ct == ControlType.Edit || ct == ControlType.Document || ct == ControlType.ComboBox) return null;
                throw new Exception(wer + " ist ein Regler und nimmt nur eine Zahl an.");
            }
            var st = rp.Current;
            if (st.IsReadOnly) throw new Exception(wer + " ist nur eine Anzeige und lässt sich nicht verstellen.");
            double von = st.Minimum, bis = st.Maximum;
            if (soll < von || soll > bis) throw new Exception(wer + " reicht nur von " + Zahl(von) + " bis " + Zahl(bis) + ".");
            Win.Schutz(hwnd, wer + " zu verstellen");
            if (!Wirk(() => rp.SetValue(soll), 3000)) throw KeineAntwort(wer, 3000);
            if (ct == ControlType.Slider) MeldeRegler(regler, soll);
            Thread.Sleep(80);
            double ist;
            try { ist = MitZeit(() => rp.Current.Value, 2000, "Regler nachlesen"); }
            catch { return wer + " auf " + Zahl(soll) + " gestellt. Der Stand lässt sich nicht zurücklesen."; }
            if (Math.Abs(ist - soll) < 0.0005) return wer + " auf " + Zahl(ist) + " gestellt.";
            return wer + " verstellt. Achtung: Er steht jetzt auf " + Zahl(ist) + " statt " + Zahl(soll) + " (manche Regler rasten in Stufen). Mit lesen prüfen.";
        }

        public static string Text(int nr, int max)
        {
            IntPtr hwnd;
            var e = Loese(nr, out hwnd);
            var c = e.Current;
            int pw = Passwort(e);
            if (pw == 1) return "‹Passwort – wird nicht gelesen›";
            if (pw == 2) return "‹nicht gelesen: Ob das ein Passwortfeld ist, ließ sich nicht feststellen›";
            if (max <= 0) max = 4000;
            object p;
            if (e.TryGetCurrentPattern(TextPattern.Pattern, out p))
            {
                var tp = (TextPattern)p;
                string t = MitZeit(() => tp.DocumentRange.GetText(max), 6000, "Text lesen");
                return t ?? "";
            }
            if (e.TryGetCurrentPattern(ValuePattern.Pattern, out p))
            {
                string t = ((ValuePattern)p).Current.Value ?? "";
                return t.Length > max ? t.Substring(0, max) + "…" : t;
            }
            return c.Name ?? "";
        }

        static IntPtr NaechstesHandle(AutomationElement e, IntPtr top)
        {
            var w = TreeWalker.ControlViewWalker;
            for (int n = 0; n < 60 && e != null; n++)
            {
                int h = 0;
                try { h = e.Current.NativeWindowHandle; } catch { }
                if (h != 0) return (IntPtr)h;
                try { e = w.GetParent(e); } catch { break; }
            }
            return top;
        }

        public static string Tasten(int nr, IntPtr fenster, string text, string taste)
        {
            if (string.IsNullOrEmpty(text) && string.IsNullOrEmpty(taste)) throw new Exception("Es fehlt text oder taste.");
            IntPtr ziel = fenster, top = fenster;
            AutomationElement e = null;
            if (nr > 0)
            {
                e = Loese(nr, out top);
                PasswortSperre(e, "In Passwortfelder tippe ich nicht.");
                ziel = NaechstesHandle(e, top);
            }
            if (ziel == IntPtr.Zero) throw new Exception("Es fehlt nr oder fenster.");
            // Nur ein Fenster angegeben: Die Tasten gehen dorthin, wo ein echter Tastendruck in diesem Fenster landen würde.
            if (nr <= 0 && !Win.IstChromium(ziel))
                ziel = Win.TastenZiel(ziel);
            // Browser, Firefox, WPF, Qt und viele andere verteilen Zeichen selbst: Sie landen dort, wo die Schreibmarke steht, nicht unbedingt im
            // angegebenen Element. Deshalb nachsehen, dass das kein Passwortfeld ist. Nur ein klassisches Windows-Feld bekommt seine Zeichen sicher selbst.
            if (!string.IsNullOrEmpty(text))
            {
                bool feld;
                if (Win.IstChromium(ziel))
                {
                    feld = false;
                    try { feld = e != null && e.Current.ControlType == ControlType.Edit; } catch (ElementNotAvailableException) { throw; } catch { }
                }
                else
                {
                    if (Win.PasswortStil(ziel)) throw new Exception("Die Schreibmarke steht in einem Passwortfeld. Dort tippe ich nicht.");
                    feld = Win.Klasse(ziel).IndexOf("EDIT", StringComparison.OrdinalIgnoreCase) >= 0;
                }
                if (!feld) KeinPasswortFokus(top);
            }
            return TastenAn(e, ziel, top, text, taste);
        }

        /// <summary>
        /// Schickt Zeichen und Tasten als Fensternachrichten. Browser-Fenster (Chromium: Edge, Chrome, WebView2, Electron)
        /// nehmen sie nur an, wenn sie sich für aktiv halten – das wird ihnen für den Moment vorgespielt,
        /// ohne dass das Fenster wirklich nach vorn kommt.
        /// </summary>
        static string TastenAn(AutomationElement e, IntPtr ziel, IntPtr top, string text, string taste)
        {
            IntPtr schein = IntPtr.Zero;
            if (Win.IstChromium(ziel))
            {
                ziel = Win.ChromiumFenster(ziel);
                IntPtr vorn = Win.GetForegroundWindow();
                if (vorn != ziel && vorn != top) { schein = ziel; Win.ScheinAktiv(schein, true); Thread.Sleep(80); }
                if (e != null)
                {
                    // Steht die Schreibmarke noch nicht im Feld, setzt ein Klick (ebenfalls nur als Nachricht) sie hinein.
                    try
                    {
                        var c = e.Current;
                        if (c.ControlType == ControlType.Edit && !c.HasKeyboardFocus)
                        {
                            var r = c.BoundingRectangle;
                            if (!r.IsEmpty && r.Width > 0)
                            {
                                Win.KlickPost(top, new POINT { X = (int)(r.X + r.Width / 2), Y = (int)(r.Y + r.Height / 2) }, false, false);
                                Thread.Sleep(160);
                            }
                        }
                    }
                    catch { }
                }
            }
            try { return Schicke(ziel, text, taste, schein != IntPtr.Zero); }
            finally { if (schein != IntPtr.Zero && Win.GetForegroundWindow() != schein) Win.ScheinAktiv(schein, false); }
        }

        static string Schicke(IntPtr ziel, string text, string taste, bool nachwarten)
        {
            int n = 0;
            if (!string.IsNullOrEmpty(text))
                foreach (char ch in text)
                {
                    if (ch == '\r') continue;
                    if (ch == '\n') Win.TastePost(ziel, "enter"); else Win.ZeichenPost(ziel, ch);
                    n++;
                    if (n % 40 == 0) Thread.Sleep(15);
                }
            int k = 0;
            if (!string.IsNullOrEmpty(taste))
                foreach (var t in taste.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    Win.TastePost(ziel, t);
                    k++;
                    Thread.Sleep(k % 25 == 0 ? 30 : 6);
                }
            if (nachwarten) Thread.Sleep(150 + Math.Min((n + k) * 4, 800));     // erst abarbeiten lassen, dann den Schein-Fokus nehmen
            return "Geschickt an Fensterteil \"" + Win.Klasse(ziel) + "\": " + n + " Zeichen, " + k + " Tasten.";
        }

        public static string Klick(int nr, IntPtr fenster, int x, int y, bool doppelt, bool rechts)
        {
            POINT s;
            if (nr > 0)
            {
                var e = Loese(nr, out fenster);
                var c = e.Current;
                var r = c.BoundingRectangle;
                if (r.IsEmpty || r.Width <= 0) throw new Exception("Das Element hat keine Fläche (vielleicht verdeckt, dann erst rollen).");
                // Zeilen in Listen und Bäumen reichen oft über die ganze Breite, anklickbar ist aber nur der Name vorn:
                // dann zählt die Mitte des ersten Teils (des Namens) statt die Mitte der Zeile.
                var ct = c.ControlType;
                if ((ct == ControlType.DataItem || ct == ControlType.ListItem || ct == ControlType.TreeItem) && !Win.IstChromium(NaechstesHandle(e, fenster)))
                {
                    try
                    {
                        var erstes = TreeWalker.ControlViewWalker.GetFirstChild(e);
                        if (erstes != null)
                        {
                            var kr = erstes.Current.BoundingRectangle;
                            if (!kr.IsEmpty && kr.Width > 1 && kr.Height > 1 && kr.Left >= r.Left - 1 && kr.Right <= r.Right + 1) r = kr;
                        }
                    }
                    catch (ElementNotAvailableException) { throw; }
                    catch { }
                }
                s = new POINT { X = (int)(r.X + r.Width / 2), Y = (int)(r.Y + r.Height / 2) };
            }
            else
            {
                if (fenster == IntPtr.Zero) throw new Exception("Es fehlt nr oder fenster mit x und y.");
                RECT wr;
                Win.GetWindowRect(fenster, out wr);
                s = new POINT { X = wr.Left + x, Y = wr.Top + y };
            }
            return Win.KlickPost(fenster, s, doppelt, rechts) + ".";
        }

        public static string Rollen(int nr, string richtung)
        {
            IntPtr hwnd;
            var e = Loese(nr, out hwnd);
            Win.Schutz(hwnd, "Rollen in diesem Fenster");
            object p;
            if (string.IsNullOrEmpty(richtung))
            {
                if (e.TryGetCurrentPattern(ScrollItemPattern.Pattern, out p))
                {
                    var sip = (ScrollItemPattern)p;
                    return Mach(() => sip.ScrollIntoView(), 3000) ? "Ins Bild gerollt." : "Ins Bild rollen angefordert, das Programm antwortet noch nicht.";
                }
                throw new Exception("Dieses Element kann sich nicht selbst ins Bild rollen. Mit richtung=runter oder hoch auf einer Liste oder Seite versuchen.");
            }
            bool runter = richtung.StartsWith("r", StringComparison.OrdinalIgnoreCase) || richtung.StartsWith("d", StringComparison.OrdinalIgnoreCase);
            var w = TreeWalker.ControlViewWalker;
            for (int n = 0; n < 60 && e != null; n++)
            {
                if (e.TryGetCurrentPattern(ScrollPattern.Pattern, out p))
                {
                    var sp = (ScrollPattern)p;
                    if (sp.Current.VerticallyScrollable)
                    {
                        if (!Mach(() => sp.ScrollVertical(runter ? ScrollAmount.LargeIncrement : ScrollAmount.LargeDecrement), 3000))
                            return "Rollen angefordert (" + (runter ? "runter" : "hoch") + "), das Programm antwortet noch nicht.";
                        return "Gerollt (" + (runter ? "runter" : "hoch") + "), Stand " + sp.Current.VerticalScrollPercent.ToString("0") + " %.";
                    }
                }
                e = w.GetParent(e);
            }
            throw new Exception("Hier lässt sich nichts rollen.");
        }
    }
}
