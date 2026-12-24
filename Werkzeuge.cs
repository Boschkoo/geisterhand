// Die Werkzeuge, die eine KI aufrufen kann. Jedes Werkzeug gibt es gleich dreifach:
// über MCP (für Claude Code, VS Code, Claude-App), über die Kommandozeile und intern.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace Geisterhand
{
    class Param
    {
        public string Name, Typ, Text;
        public bool Pflicht;
        /// <summary>Die erlaubten Werte, wenn es nur bestimmte gibt (steht so im Schema für die KI).</summary>
        public string[] Werte;
        public Param(string name, string typ, string text, bool pflicht = false) { Name = name; Typ = typ; Text = text; Pflicht = pflicht; }
    }

    class Ergebnis
    {
        public string Text = "";
        public byte[] Bild;
        public bool Fehler;
    }

    class Werkzeug
    {
        public string Name, Text;
        public Param[] Params;
        public Func<Dictionary<string, string>, Ergebnis> Tun;
        /// <summary>true = verändert etwas (dann passt der Fokus-Wächter auf).</summary>
        public bool Wirkt;
        /// <summary>true = sieht nur nach. Steht als Hinweis im Schema, damit die KI-Anwendung nicht bei jedem Lesen nachfragt.</summary>
        public bool NurLesen;
        /// <summary>true = verändert zwar etwas, kann aber nichts zerstören.</summary>
        public bool Harmlos;
    }

    static class Werkzeuge
    {
        public static readonly JsonSerializerOptions JsonOpt = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        static string S(Dictionary<string, string> p, string k)
        {
            string v;
            return p.TryGetValue(k, out v) && !string.IsNullOrEmpty(v) ? v : null;
        }

        static int I(Dictionary<string, string> p, string k, int ersatz)
        {
            string v = S(p, k);
            if (v == null) return ersatz;
            double d;
            if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) throw new Exception("Die Angabe " + k + " muss eine Zahl sein.");
            return (int)d;
        }

        static bool B(Dictionary<string, string> p, string k)
        {
            string v = S(p, k);
            return v != null && (v.Equals("true", StringComparison.OrdinalIgnoreCase) || v == "1" || v.Equals("ja", StringComparison.OrdinalIgnoreCase));
        }

        static Ergebnis T(string text) { return new Ergebnis { Text = text }; }

        static bool Enthaelt(string text, string teil)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf(teil, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Das gemeinte Element: entweder nr, oder fenster + name (+ typ). 0 = keins angegeben.</summary>
        static int Nr(Dictionary<string, string> p)
        {
            int nr = I(p, "nr", 0);
            if (nr > 0) return nr;
            string name = S(p, "name");
            if (name == null) return 0;
            return Uia.FindeNr(Win.Finde(S(p, "fenster")), name, S(p, "typ"), I(p, "wartezeit", 3) * 1000);
        }

        static int NrPflicht(Dictionary<string, string> p)
        {
            int nr = Nr(p);
            if (nr <= 0) throw new Exception("Es fehlt das Ziel: entweder nr (aus lesen) oder fenster zusammen mit name.");
            return nr;
        }

        public static string WertText(JsonNode n)
        {
            var v = n as JsonValue;
            if (v == null) return n.ToJsonString(JsonOpt);
            string s;
            if (v.TryGetValue<string>(out s)) return s;
            bool b;
            if (v.TryGetValue<bool>(out b)) return b ? "true" : "false";
            return v.ToJsonString(JsonOpt);
        }

        public static Dictionary<string, string> AusJson(JsonObject o)
        {
            var d = new Dictionary<string, string>();
            if (o != null)
                foreach (var kv in o)
                    if (kv.Value != null) d[kv.Key] = WertText(kv.Value);
            return d;
        }

        // Angaben, die es gibt, die aber nicht im Schema stehen (für Tests und die Kommandozeile) oder überall gelten.
        static readonly HashSet<string> Nebenbei = new HashSet<string> { "schirm", "wartezeit", "zeit", "anzahl", "halten" };

        /// <summary>
        /// Eine Angabe, die das Werkzeug nicht kennt? Früher fiel sie still weg: klick mit right=true wurde dann ein Linksklick.
        /// Rückgabe: die Meldung an die KI, oder null, wenn alles passt.
        /// </summary>
        public static string FalscheAngabe(Werkzeug w, Dictionary<string, string> p)
        {
            var fremd = p.Keys.Where(k => !Nebenbei.Contains(k) && !w.Params.Any(x => x.Name == k)).ToList();
            if (fremd.Count == 0) return null;
            return "Unbekannte Angabe bei " + w.Name + ": " + string.Join(", ", fremd.Take(5).Select(k => "\"" + Uia.Kurz(k, 30) + "\"")) +
                   ". Möglich: " + string.Join(", ", w.Params.Select(x => x.Name)) + ". Es wurde nichts ausgeführt.";
        }

        const string ZielText = " Ziel: nr, oder fenster + name (+ typ); dann wird das Element gesucht und bis zu 3 s darauf gewartet.";

        static Param[] MitZiel(params Param[] weitere)
        {
            var l = new List<Param>
            {
                new Param("nr", "integer", "Nummer des Elements aus lesen. Geht vor fenster + name. Ist sie veraltet, kommt ein Fehler: dann neu lesen."),
                new Param("fenster", "string", "Statt nr, zusammen mit name: Handle (0x...), Programmname oder Teil des Titels. Muss auf genau ein Fenster passen, sonst nennt der Fehler die Möglichkeiten."),
                new Param("name", "string", "Statt nr, zusammen mit fenster: Name des Elements, wie lesen ihn zeigt. Groß- und Kleinschreibung egal, ein genauer Treffer geht vor. Bei mehreren gleichen wird das erste genommen, und die Antwort sagt das."),
                new Param("typ", "string", "Zusatz zu name, wenn mehrere Elemente so heißen: Art des Elements, z. B. Button, Edit, MenuItem."),
                new Param("schirm", "boolean", "true = das Ziel liegt auf dem versteckten Bildschirm (siehe schirm). Wird meist von selbst erkannt; nötig, wenn beim Nutzer ein Fenster gleichen Namens offen ist.")
            };
            foreach (var p in weitere)      // eine eigene Beschreibung geht vor der gemeinsamen
            {
                int i = l.FindIndex(x => x.Name == p.Name);
                if (i >= 0) l[i] = p; else l.Add(p);
            }
            return l.ToArray();
        }

        public static readonly List<Werkzeug> Alle = new List<Werkzeug>
        {
            new Werkzeug
            {
                Name = "fenster",
                NurLesen = true,
                Text = "Listet alle sichtbaren Fenster mit Titel, auf dem Bildschirm des Nutzers und auf dem versteckten Bildschirm. " +
                       "Der erste Schritt, um ein Handle zu bekommen, und der richtige, wenn ein anderes Werkzeug ein Fenster nicht oder mehrfach findet. " +
                       "Für den Inhalt eines Fensters lesen nehmen, zum Verändern fensteraktion, und wenn es noch aufgeht warten. " +
                       "Antwort: je Fenster eine Zeile mit Handle (0x...), Programm, Titel, [vorn] oder [minimiert], Größe und Lage. " +
                       "Das oberste Fenster steht zuerst, die des versteckten Bildschirms zuletzt. Programme, die nur ein Symbol neben der Uhr haben, fehlen. " +
                       "Passt nichts, kommt \"Keine Fenster gefunden.\", das ist kein Fehler.",
                Params = new[] { new Param("filter", "string", "Teil des Titels oder Programmnamens, Groß- und Kleinschreibung egal, z. B. notepad oder Rechnung. Ohne Angabe: alle Fenster.") },
                Tun = p =>
                {
                    string f = S(p, "filter");
                    var z = Sperre.Verdecke(Win.Liste()).Where(x => f == null || Enthaelt(x.Titel, f) || Enthaelt(x.Prozess, f)).Select(x => x.Zeile()).ToList();
                    string grund, voll = Win.Vollbild(out grund);
                    string kopf = voll == null ? "" : !Win.SchutzAn ? "Der Nutzer ist im Vollbild in " + voll + " (" + grund + "). Arbeiten ist erlaubt, am besten auf dem versteckten Bildschirm; nichts unnötig nach vorn holen.\n" : "Vollbild-Schutz aktiv: Der Nutzer ist in " + voll + " (" + grund + "). Lesen geht, Öffnen und alles, was ein Fenster nach vorn holen kann, wird aufgeschoben.\n";
                    return T(kopf + (z.Count == 0 ? "Keine Fenster gefunden." : string.Join("\n", z)));
                }
            },
            new Werkzeug
            {
                Name = "lesen",
                NurLesen = true,
                Text = "Liest den Inhalt eines Fensters als Textliste: je Zeile Nummer, Art, \"Name\", Wert und Zustand ([aus] = ausgegraut, [x] = angekreuzt, [gewählt], [offen]/[zu] = auf-/zugeklappt, [Fokus], [verdeckt] = nicht im sichtbaren Bereich). " +
                       "Die Nummern gelten für druecken, schreiben, text, tasten, klick und rollen. Das Fenster darf verdeckt oder im Hintergrund sein. " +
                       "Webseiten mit mehr als 120 Zeilen kommen als Übersicht (Überschriften und Bedienelemente); die letzte Zeile sagt, was weggelassen wurde. " +
                       "Dann mit suche, typ oder unter eingrenzen. " +
                       "Namen und Werte sind auf 110 Zeichen gekürzt, den vollen Wortlaut liefert text. bild nur nehmen, wenn hier nichts Brauchbares kommt. " +
                       "Ohne Treffer kommt \"Nichts gefunden.\"; antwortet das Programm 12 s lang nicht, ist das ein Fehler. Passwörter werden nie gezeigt.",
                Params = new[]
                {
                    new Param("fenster", "string", "Handle (0x...), Programmname oder Teil des Titels; muss auf genau ein Fenster passen. Entfällt, wenn unter angegeben ist."),
                    new Param("unter", "integer", "Nummer eines Elements aus einem früheren lesen: Nur was darunter liegt, wird gelesen. Ersetzt fenster."),
                    new Param("suche", "string", "Nur Elemente, deren Name, Wert oder Kennung diesen Text enthält, Groß- und Kleinschreibung egal. Findet auch, was gerade nicht im sichtbaren Bereich liegt."),
                    new Param("typ", "string", "Nur Elemente dieser Art, z. B. Button, Edit, Hyperlink, ListItem, CheckBox, MenuItem, TabItem, Text. Lässt sich mit suche verbinden."),
                    new Param("alles", "boolean", "true = auch Elemente zeigen, die gerade nicht im sichtbaren Bereich liegen (Vorgabe false). Bei suche und typ nicht nötig."),
                    new Param("max", "integer", "Höchstzahl Zeilen (Vorgabe 250). Mit dieser Angabe entfällt die Übersicht langer Webseiten, alles kommt der Reihe nach.")
                },
                Tun = p =>
                {
                    int unter = I(p, "unter", 0);
                    IntPtr h = unter > 0 ? IntPtr.Zero : Win.Finde(S(p, "fenster"));
                    return T(Uia.Lesen(h, unter, S(p, "suche"), S(p, "typ"), B(p, "alles"), I(p, "max", 250), I(p, "zeit", 12) * 1000, S(p, "max") == null));
                }
            },
            new Werkzeug
            {
                Name = "druecken",
                Wirkt = true,
                Text = "Betätigt ein Element ohne Maus: drückt einen Knopf, öffnet einen Link, schaltet ein Kästchen um, wählt einen Eintrag, klappt Menüs und Baumeinträge auf oder zu. " +
                       "Erste Wahl für alles Anklickbare. klick nur, wenn das hier nicht wirkt oder ein Doppel- oder Rechtsklick nötig ist; menue für klassische Menüleisten; schreiben oder tasten für Text. " +
                       "Das Fenster darf im Hintergrund sein." + ZielText +
                       " Antwort: was getan wurde, und wenn sich sichtbar etwas geändert hat, eine Zeile \"Danach: ...\" (neues oder geschlossenes Fenster, neuer Titel). " +
                       "Löst alles aus, was der Knopf tut, auch Senden, Kaufen oder Löschen. Fehler: " +
                       "Element nicht gefunden (mit ähnlichen Namen), ausgegraut, oder \"Ungewiss\", wenn das Programm nicht bestätigt hat: dann nachsehen statt wiederholen.",
                Params = MitZiel(new Param("aktion", "string", "Ohne Angabe: die übliche Wirkung des Elements. waehlen = einen Eintrag nur auswählen statt öffnen, aufklappen, zuklappen = Menü, Baumeintrag oder Klappliste.") { Werte = new[] { "waehlen", "aufklappen", "zuklappen" } }),
                Tun = p => T(Uia.Druecken(NrPflicht(p), S(p, "aktion")))
            },
            new Werkzeug
            {
                Name = "schreiben",
                Wirkt = true,
                Text = "Ersetzt den ganzen Inhalt eines Eingabefelds, ohne Tastatur und ohne Fokus, und liest zur Kontrolle nach. " +
                       "Geht auch für das Feld \"Dateiname\" in Dateifenstern und stellt Schieberegler und Drehfelder (dann eine Zahl als text). tasten nehmen, um an der Schreibmarke etwas zu ergänzen, für Tasten wie Enter und für Felder, die Text nicht direkt annehmen; druecken für Kästchen und Listen. " +
                       "Schickt ein Formular nicht ab." + ZielText +
                       " Antwort: Feld und Zahl der Zeichen, mit \"Achtung\", wenn danach etwas anderes im Feld steht. Fehler: " +
                       "Feld nicht gefunden, ausgegraut, Zahl außerhalb des Bereichs, oder Passwortfeld (wird immer abgelehnt).",
                Params = MitZiel(new Param("text", "string", "Der vollständige neue Inhalt; leer = Feld leeren. Bei Reglern eine Zahl im Bereich, den lesen zeigt, z. B. 50 bei \"=20 (0 bis 100)\".", true)),
                Tun = p => T(Uia.Schreiben(NrPflicht(p), p.ContainsKey("text") ? p["text"] : null))
            },
            new Werkzeug
            {
                Name = "text",
                NurLesen = true,
                Text = "Liefert den vollen Wortlaut eines einzelnen Elements: Dokument, Webseite, Textfeld oder langer Absatz. " +
                       "Nehmen, wenn lesen den Text kürzt oder nur der Text ohne Nummern gebraucht wird; für den Überblick über ein Fenster und um das Element zu finden lesen nehmen. " +
                       "Für eine ganze Webseite das Element der Art Document angeben. Verändert nichts." + ZielText +
                       " Antwort: nur der Text, ohne Kopfzeile, abgeschnitten nach max Zeichen. " +
                       "Ein Element ohne Textinhalt, etwa ein leeres Eingabefeld, liefert meist nur seinen Namen, ein Passwortfeld einen Hinweis. " +
                       "Element nicht gefunden oder 6 s keine Antwort vom Programm ist ein Fehler.",
                Params = MitZiel(new Param("max", "integer", "Höchstzahl Zeichen (Vorgabe 4000). Kommen genau so viele zurück, geht der Text wahrscheinlich weiter: dann erhöhen.")),
                Tun = p => T(Uia.Text(NrPflicht(p), I(p, "max", 4000)))
            },
            new Werkzeug
            {
                Name = "tasten",
                Wirkt = true,
                Text = "Tippt Zeichen oder drückt Tasten und Tastenkürzel per Fensternachricht, ohne die echte Tastatur. " +
                       "Nehmen, wenn schreiben bei einem Feld nicht geht, um an der Schreibmarke etwas zu ergänzen, oder für Tasten wie Enter, Esc und Strg+S. " +
                       "Um einen Feldinhalt zu ersetzen schreiben nehmen, für Knöpfe druecken. text und taste gehen auch zusammen: erst der Text, dann die Tasten; eins von beiden ist nötig. " +
                       "Ziel: nr, oder fenster + name, oder nur fenster (dann dorthin, wo in diesem Fenster ein echter Tastendruck landen würde). " +
                       "Antwort: wie viele Zeichen und Tasten geschickt wurden. Das beweist nicht, dass das Programm reagiert hat: \"Danach: ...\" beachten oder lesen. " +
                       "Abgelehnt werden Passwortfelder und Kürzel für das Programm, in dem der Nutzer gerade arbeitet. " +
                       "Kürzel wie alt+f4 oder strg+s können schließen oder überschreiben.",
                Params = MitZiel(
                    new Param("fenster", "string", "Fenster (Handle 0x..., Programmname oder Teil des Titels). Mit name wird das Element darin gesucht, allein geht es an das Fenster selbst."),
                    new Param("text", "string", "Zeichen, die an der Schreibmarke getippt werden. Ein Zeilenumbruch wird als Enter geschickt."),
                    new Param("taste", "string", "Tasten, durch Leerzeichen getrennt und der Reihe nach gedrückt: enter, tab, esc, backspace, entf, pos1, ende, links, rechts, hoch, runter, bildauf, bildab, leer, f1 bis f12. Kürzel mit Pluszeichen: strg+a, strg+umschalt+s, alt+f4 (strg, alt, umschalt plus eine Taste, ein Buchstabe oder eine Ziffer). Beispiel: \"tab tab enter\".")),
                Tun = p =>
                {
                    int nr = Nr(p);
                    IntPtr h = nr > 0 ? IntPtr.Zero : Win.Finde(S(p, "fenster"));
                    return T(Uia.Tasten(nr, h, p.ContainsKey("text") ? p["text"] : null, S(p, "taste")));
                }
            },
            new Werkzeug
            {
                Name = "klick",
                Wirkt = true,
                Text = "Klickt per Fensternachricht auf ein Element oder einen Punkt im Fenster; der Mauszeiger bewegt sich nicht. " +
                       "Nur nehmen, wenn druecken nicht wirkt, für Doppel- und Rechtsklick oder für einen Punkt aus einem bild. " +
                       "Ein so geöffnetes Aufklappmenü geht mit menue weiter. Ziel: nr oder fenster + name (Mitte des Elements), oder fenster + x + y. " +
                       "Antwort: welcher Fensterteil und Punkt getroffen wurde, nicht ob das Programm reagiert hat: \"Danach: ...\" beachten oder lesen. " +
                       "Spiele und Programme, die nur auf die echte Maus hören, reagieren nicht. Löst wie ein echter Klick alles aus, auch Senden oder Löschen. " +
                       "Hat das Element keine sichtbare Fläche, kommt ein Fehler: dann erst rollen.",
                Params = MitZiel(
                    new Param("fenster", "string", "Fenster (Handle 0x..., Programmname oder Teil des Titels), zusammen mit name oder mit x und y."),
                    new Param("x", "integer", "Abstand vom linken Fensterrand in Fensterpunkten, immer zusammen mit y. Punkte aus einem verkleinerten bild erst durch den dort genannten Faktor teilen, bei einem Ausschnitt dessen Anfang dazurechnen."),
                    new Param("y", "integer", "Abstand vom oberen Fensterrand in Fensterpunkten, immer zusammen mit x."),
                    new Param("doppelt", "boolean", "true = Doppelklick (Vorgabe false)."),
                    new Param("rechts", "boolean", "true = rechte Maustaste, öffnet meist ein Aufklappmenü (Vorgabe false).")),
                Tun = p =>
                {
                    int nr = Nr(p);
                    IntPtr h = nr > 0 ? IntPtr.Zero : Win.Finde(S(p, "fenster"));
                    return T(Uia.Klick(nr, h, I(p, "x", 0), I(p, "y", 0), B(p, "doppelt"), B(p, "rechts")));
                }
            },
            new Werkzeug
            {
                Name = "rollen",
                Harmlos = true,
                Wirkt = true,
                Text = "Rollt ein Element ins Bild, oder rollt mit richtung die Liste oder Seite, in der es liegt, um etwa eine Seite weiter. " +
                       "Nehmen vor klick oder bild, wenn das Ziel nicht sichtbar ist, oder damit eine Liste weitere Einträge nachlädt. " +
                       "Für lesen (mit suche oder alles) und druecken ist es meist nicht nötig. Ändert nur die Ansicht, nie den Inhalt." + ZielText +
                       " Antwort: \"Ins Bild gerollt.\" oder der neue Stand, z. B. \"Gerollt (runter), Stand 40 %.\"; danach neu lesen. " +
                       "Lässt sich hier nichts rollen, kommt ein Fehler: dann ein anderes Element der Liste oder Seite nehmen.",
                Params = MitZiel(new Param("richtung", "string", "runter oder hoch, je Aufruf etwa eine Seite. Ohne Angabe: genau dieses Element ins Bild rollen.") { Werte = new[] { "runter", "hoch" } }),
                Tun = p => T(Uia.Rollen(NrPflicht(p), S(p, "richtung")))
            },
            new Werkzeug
            {
                Name = "bild",
                NurLesen = true,
                Text = "Fotografiert ein einzelnes Fenster, auch wenn es verdeckt ist, und liefert ein JPEG und eine Zeile mit Größe, Verkleinerung und Lage des Ausschnitts. " +
                       "Nur nehmen, wenn lesen nichts Brauchbares liefert (Spiele, Zeichenflächen, Videos) oder es auf das Aussehen ankommt; lesen ist schneller und gibt Nummern zum Bedienen. " +
                       "Den ganzen versteckten Bildschirm zeigt schirm aktion=bild. Verändert nichts. Ein minimiertes Fenster ist ein Fehler: erst fensteraktion aktion=zeigen. " +
                       "Punkte aus dem Bild lassen sich mit klick (x, y) anklicken.",
                Params = new[]
                {
                    new Param("fenster", "string", "Handle (0x...), Programmname oder Teil des Titels; muss auf genau ein Fenster passen.", true),
                    new Param("bereich", "string", "Ausschnitt in Fensterpunkten ab der linken oberen Fensterecke als x,y,breite,höhe, z. B. 0,0,800,600. Was übersteht, wird abgeschnitten. Ohne Angabe: das ganze Fenster."),
                    new Param("breite", "integer", "Größte Bildbreite in Bildpunkten (Vorgabe 1400). Breitere Bilder werden verkleinert, kleinere nie vergrößert. Für kleine Schrift erhöhen oder bereich nehmen.")
                },
                Tun = p =>
                {
                    string info;
                    byte[] b = Win.Bild(Win.Finde(S(p, "fenster")), S(p, "bereich"), I(p, "breite", 1400), out info);
                    return new Ergebnis { Text = info, Bild = b };
                }
            },
            new Werkzeug
            {
                Name = "starten",
                Text = "Startet ein Programm oder öffnet eine Datei, einen Ordner oder eine Webadresse beim Nutzer, ohne das neue Fenster nach vorn zu holen. " +
                       "Nehmen, wenn der Nutzer das Ergebnis sehen soll. " +
                       "Für Arbeit im Hintergrund schirm aktion=start oder aktion=edge, für ein schon offenes Fenster fensteraktion. " +
                       "Vorher mit fenster nachsehen, ob das Programm schon läuft: Jeder Aufruf startet neu. Antwort: " +
                       "\"Gestartet\", meist mit Prozessnummer und oft bevor das Fenster fertig ist: mit warten titel=... darauf warten. " +
                       "Programme für die Befehlszeile öffnen sich minimiert. " +
                       "Gibt es das Ziel nicht oder steht es auf der Sperrliste des Nutzers, kommt ein Fehler und nichts startet.",
                Params = new[]
                {
                    new Param("pfad", "string", "Programm (Name wie notepad oder voller Pfad), Datei, Ordner oder Adresse mit https://.", true),
                    new Param("argumente", "string", "Zusätze für die Befehlszeile des Programms, z. B. ein Dateipfad in Anführungszeichen. Nur bei Programmen."),
                    new Param("ordner", "string", "Arbeitsordner des Programms als voller Pfad. Selten nötig."),
                    new Param("vorn", "boolean", "true = das neue Fenster darf nach vorn kommen und den Fokus nehmen; nur wenn der Nutzer es sehen will. Vorgabe false: Er bekommt den Fokus sofort zurück.")
                },
                Tun = p => T(Win.Starten(S(p, "pfad"), S(p, "argumente"), S(p, "ordner"), B(p, "vorn")))
            },
            new Werkzeug
            {
                Name = "schirm",
                Wirkt = true,
                Text = "Öffnet und verwaltet den versteckten Bildschirm: einen eigenen Windows-Desktop mit eigenem Edge, den der Nutzer nicht sieht. " +
                       "Dort kann ihm nichts nach vorn springen, deshalb ist er der übliche Ort für Arbeit im Hintergrund; soll der Nutzer das Fenster sehen, starten nehmen. " +
                       "Aktionen: edge öffnet eine Webseite und antwortet, sobald das Fenster da ist; start startet ein Programm und liefert die Prozessnummer; fenster listet, was dort liegt; bild liefert ein JPEG des ganzen Bildschirms; anmelden zeigt dessen Edge einmal beim Nutzer, damit er sich selbst anmeldet; aufraeumen schließt dort alles. " +
                       "Bedient werden die Fenster wie gewohnt mit lesen, druecken und schreiben. aufraeumen beendet auch Programme, die sich nicht von selbst schließen, Ungespeichertes ist dann weg: erst aufrufen, wenn die Arbeit dort fertig ist.",
                Params = new[]
                {
                    new Param("aktion", "string", "edge (mit url), start (mit pfad), fenster, bild, anmelden (mit url), aufraeumen (schließt alle Fenster dort, auch die anderer Aufgaben).", true) { Werte = new[] { "edge", "start", "fenster", "bild", "anmelden", "aufraeumen" } },
                    new Param("breite", "integer", "Für aktion=bild: größte Bildbreite in Bildpunkten (Vorgabe 1400), breitere Bilder werden verkleinert."),
                    new Param("url", "string", "Für aktion=edge und aktion=anmelden: die Webadresse, z. B. https://example.com. Bei anmelden weitermachen, wenn der Nutzer das Fenster geschlossen hat, und sich nie selbst anmelden."),
                    new Param("pfad", "string", "Für aktion=start: das Programm, am besten als voller Pfad zur exe. Für ein Dokument das Programm angeben und die Datei in argumente. Apps aus dem Microsoft Store, etwa der Editor von Windows 11, gehen stattdessen beim Nutzer auf."),
                    new Param("argumente", "string", "Für aktion=start: Zusätze für die Befehlszeile, z. B. ein Dateipfad in Anführungszeichen."),
                    new Param("ordner", "string", "Für aktion=start: Arbeitsordner als voller Pfad. Selten nötig.")
                },
                Tun = p =>
                {
                    switch ((S(p, "aktion") ?? "").ToLowerInvariant())
                    {
                        case "edge": Sperre.PruefeStart(S(p, "url")); return T(Schirm.EdgeStart(S(p, "url")));
                        case "start":
                            if (S(p, "pfad") == null) throw new Exception("Es fehlt die Angabe pfad.");
                            Sperre.PruefeStart(S(p, "pfad"));
                            Schirm.Sichere();
                            return T("Auf dem versteckten Bildschirm gestartet (PID " + Schirm.Starte(S(p, "pfad"), S(p, "argumente"), S(p, "ordner")) + ").");
                        case "aufraeumen": case "aufräumen": case "stop": return T(Schirm.Aufraeumen());
                        case "anmelden":
                            {
                                string u = S(p, "url");
                                if (u == null) throw new Exception("Es fehlt die Angabe url.");
                                if (!u.StartsWith("http", StringComparison.OrdinalIgnoreCase)) u = "https://" + u;
                                return T(Schirm.EdgeZumAnmelden(u) + " Die Anmeldung macht der Nutzer selbst; erst weiterarbeiten, wenn er das Fenster geschlossen hat.");
                            }
                        case "bild":
                            int anz;
                            var bytes = Schirm.BildHolen(I(p, "breite", 1400), out anz, false, true);
                            if (bytes == null) return T("Es gibt gerade keinen versteckten Bildschirm.");
                            return new Ergebnis { Text = "Gesamtbild des versteckten Bildschirms, " + anz + " Fenster.", Bild = bytes };
                        case "fenster": case "":
                            var z = Sperre.Verdecke(Schirm.Fenster()).Select(x => x.Zeile()).ToList();
                            return T(Schirm.Offen ? (z.Count == 0 ? "Der versteckte Bildschirm ist da, aber leer." : "Auf dem versteckten Bildschirm:\n" + string.Join("\n", z))
                                                  : "Es gibt noch keinen versteckten Bildschirm. Mit aktion=edge oder aktion=start wird er angelegt.");
                        default: throw new Exception("Unbekannte aktion. Möglich: edge, start, fenster, bild, anmelden, aufraeumen.");
                    }
                }
            },
            new Werkzeug
            {
                Name = "warten",
                NurLesen = true,
                Text = "Wartet, bis ein Fenster erscheint (titel) oder in einem Fenster ein Element (fenster + suche, typ oder beides); mit weg=true, bis es verschwunden ist. " +
                       "Blockiert so lange und sieht etwa dreimal je Sekunde nach. Nehmen nach starten, schirm oder einem Schritt, der etwas lädt, statt immer wieder zu lesen. " +
                       "Nicht nötig vor druecken, schreiben und ähnlichen, die selbst bis zu 3 s auf ihr Element warten; für Downloads gibt es downloads. Verändert nichts. " +
                       "Antwort: die gewartete Zeit und die Zeile des Fensters oder bis zu 8 passende Elemente mit Nummern. " +
                       "Läuft die Zeit ab, kommt der Fehler \"Zeit abgelaufen\"; fehlte das Fenster, stehen die offenen Fenster dabei.",
                Params = new[]
                {
                    new Param("titel", "string", "Auf ein Fenster warten, dessen Titel oder Programmname diesen Text enthält, Groß- und Kleinschreibung egal. Entweder titel oder fenster angeben."),
                    new Param("fenster", "string", "Fenster, in dem das Element erwartet wird (Handle 0x..., Programmname oder Teil des Titels), zusammen mit suche oder typ. Es darf noch fehlen."),
                    new Param("suche", "string", "Text im Namen, Wert oder in der Kennung des erwarteten Elements, Groß- und Kleinschreibung egal."),
                    new Param("typ", "string", "Art des erwarteten Elements, z. B. Button, Edit oder Text. Allein oder zusätzlich zu suche."),
                    new Param("weg", "boolean", "true = umgekehrt warten, bis Fenster oder Element verschwunden ist, z. B. eine Ladeanzeige (Vorgabe false)."),
                    new Param("sekunden", "integer", "Höchste Wartezeit in Sekunden (Vorgabe 20, 1 bis 120).")
                },
                Tun = Warten
            },
            new Werkzeug
            {
                Name = "downloads",
                NurLesen = true,
                Text = "Wartet, bis ein Download des Browsers fertig ist, und liefert Pfad, Größe und Zeit der Datei. " +
                       "Löst selbst keinen Download aus: erst im Browser druecken, dann dieses Werkzeug aufrufen. Für Fenster und Elemente warten nehmen. " +
                       "Mit aktion=liste kommen sofort die 10 neuesten Dateien des Ordners, [fertig] oder [läuft]. Liest nur den Ordner, verändert nichts. " +
                       "Läuft die Zeit ab, kommt ein Fehler, der sagt, ob ein Download noch läuft (noch einmal warten) oder keine neue Datei ankam (dann im Browser nachsehen, etwa nach einer Frage zum Speicherort).",
                Params = new[]
                {
                    new Param("aktion", "string", "warten = bis eine neue Datei fertig geladen ist (Vorgabe), liste = sofort die neuesten Dateien zeigen.") { Werte = new[] { "warten", "liste" } },
                    new Param("name", "string", "Für warten: nur Dateien, deren Name diesen Text enthält, z. B. .pdf oder Rechnung; Groß- und Kleinschreibung egal. Ohne Angabe: jede neue Datei."),
                    new Param("sekunden", "integer", "Für warten: höchste Wartezeit in Sekunden (Vorgabe 60, 1 bis 300)."),
                    new Param("seit", "integer", "Für warten: auch Dateien annehmen, die bis zu so viele Sekunden vor dem Aufruf ankamen (Vorgabe 30). Erhöhen, wenn der Download schon länger her ist."),
                    new Param("ordner", "string", "Voller Pfad eines anderen Ordners. Ohne Angabe: der Download-Ordner des Nutzers.")
                },
                Tun = p =>
                {
                    string o = S(p, "ordner") ?? Downloads.Ordner();
                    switch ((S(p, "aktion") ?? "warten").ToLowerInvariant())
                    {
                        case "liste": return T(Downloads.Liste(o, I(p, "anzahl", 10)));
                        case "warten": return T(Downloads.Warte(o, S(p, "name"), I(p, "seit", 30), I(p, "sekunden", 60)));
                        default: throw new Exception("Unbekannte aktion. Möglich: warten, liste.");
                    }
                }
            },
            new Werkzeug
            {
                Name = "menue",
                Wirkt = true,
                Text = "Liest oder bedient klassische Menüleisten (Datei, Bearbeiten ...) und offene Aufklappmenüs (etwa nach klick mit rechts=true), ohne sie mit der Maus aufzuklappen. " +
                       "Menüs moderner Programme und Webseiten stehen stattdessen in lesen und gehen mit druecken; hat das Fenster kein klassisches Menü, sagt das ein Fehler. " +
                       "Ohne waehlen: verändert nichts und zeigt alle Menüpunkte eingerückt, je Zeile einen, mit Tastenkürzel, [x] = angehakt, [aus] = ausgegraut und > = Untermenü. " +
                       "Mit waehlen: löst den Menüpunkt sofort aus, als hätte ihn jemand angeklickt, auch Speichern, Löschen oder Beenden. " +
                       "Gibt es den Namen nicht oder mehrfach, kommt ein Fehler mit den Möglichkeiten und nichts passiert.",
                Params = new[]
                {
                    new Param("fenster", "string", "Handle (0x...), Programmname oder Teil des Titels; muss auf genau ein Fenster passen.", true),
                    new Param("waehlen", "string", "Weg zum Menüpunkt, z. B. \"Datei > Speichern unter\", Groß- und Kleinschreibung egal. In einem offenen Aufklappmenü nur der Name des Eintrags. Ohne Angabe wird nur gelesen."),
                    new Param("schirm", "boolean", "true = das Fenster liegt auf dem versteckten Bildschirm. Wird meist von selbst erkannt.")
                },
                Tun = p => T(Win.Menue(Win.Finde(S(p, "fenster")), S(p, "waehlen")))
            },
            new Werkzeug
            {
                Name = "fensteraktion",
                Text = "Verändert ein Fenster selbst, nicht seinen Inhalt: zeigen (ohne es nach vorn zu holen), minimieren, schließen, nach hinten legen, verschieben, Größe ändern oder nach vorn holen. vorn nur nehmen, wenn der Nutzer etwas sehen soll, denn es nimmt ihm den Fokus; lesen und druecken brauchen es nicht. " +
                       "Für Knöpfe im Fenster druecken nehmen, um den versteckten Bildschirm ganz zu leeren schirm aktion=aufraeumen. " +
                       "Antwort: eine Zeile, was veranlasst wurde. schliessen wirkt wie das X: " +
                       "Das Programm kann nach dem Speichern fragen und offen bleiben, deshalb mit fenster nachsehen. " +
                       "Passt kein Fenster oder mehr als eins, kommt ein Fehler mit den Fenstern zur Auswahl und nichts ändert sich.",
                Params = new[]
                {
                    new Param("fenster", "string", "Handle (0x...), Programmname oder Teil des Titels; muss auf genau ein Fenster passen.", true),
                    new Param("aktion", "string", "zeigen (auch aus dem Minimierten zurückholen), minimieren, schliessen, vorn, hinten, verschieben (mit x und y), groesse (mit b und h).", true) { Werte = new[] { "zeigen", "minimieren", "schliessen", "vorn", "hinten", "verschieben", "groesse" } },
                    new Param("x", "integer", "Für verschieben: neue linke Kante in Bildschirmpunkten, auf Monitoren links vom Hauptbildschirm negativ. Immer x und y angeben, sonst zählt 0."),
                    new Param("y", "integer", "Für verschieben: neue obere Kante in Bildschirmpunkten. Immer x und y angeben, sonst zählt 0."),
                    new Param("b", "integer", "Für groesse: neue Breite in Bildschirmpunkten (Vorgabe 800)."),
                    new Param("h", "integer", "Für groesse: neue Höhe in Bildschirmpunkten (Vorgabe 600).")
                },
                Tun = p => T(Win.Aktion(Win.Finde(S(p, "fenster")), S(p, "aktion"), I(p, "x", 0), I(p, "y", 0), I(p, "b", 800), I(p, "h", 600)))
            },
            new Werkzeug
            {
                Name = "folge",
                Wirkt = true,
                Text = "Führt mehrere Schritte der Reihe nach in einem Aufruf aus. " +
                       "Nehmen für Schritte, die zusammengehören, und wenn ein Zwischenzustand flüchtig ist (aufgeklapptes Menü) oder das Zielfenster kurz nach vorn kommt: " +
                       "Der Fokus geht erst am Ende zurück an den Nutzer. " +
                       "Einen einzelnen Schritt direkt aufrufen, und nichts verketten, wenn erst das Ergebnis eines Schritts zeigt, wie es weitergeht. " +
                       "Antwort: je Schritt eine nummerierte Zeile mit der Antwort des Werkzeugs, dazu höchstens das letzte Bild. " +
                       "Bricht beim ersten Fehler ab und nennt die schon ausgeführten Schritte. Sie werden nicht zurückgenommen, also nicht noch einmal schicken.",
                Params = new[] { new Param("schritte", "array", "Liste der Schritte. Jeder ist ein Objekt mit \"werkzeug\" (jedes Werkzeug außer folge) und dessen Angaben, Ziele am besten als fenster + name. Dazu die Pause {\"werkzeug\":\"pause\",\"ms\":300} (höchstens 10000 ms). Beispiel: [{\"werkzeug\":\"druecken\",\"fenster\":\"Editor\",\"name\":\"Datei\",\"typ\":\"MenuItem\"},{\"werkzeug\":\"druecken\",\"fenster\":\"Editor\",\"name\":\"Speichern\",\"typ\":\"MenuItem\"}]", true) },
                Tun = Folge
            }
        };

        static Ergebnis Warten(Dictionary<string, string> p)
        {
            int sek = Math.Max(1, Math.Min(I(p, "sekunden", 20), 120));
            bool weg = B(p, "weg");
            string titel = S(p, "titel"), fenster = S(p, "fenster"), suche = S(p, "suche"), typ = S(p, "typ");
            if (titel == null && (fenster == null || (suche == null && typ == null)))
                throw new Exception("warten braucht entweder titel oder fenster zusammen mit suche (oder typ).");
            var ende = DateTime.UtcNow.AddSeconds(sek);
            var start = DateTime.UtcNow;
            while (true)
            {
                Program.StoppPruefen();
                bool da = false;
                string info = "";
                if (titel != null)
                {
                    var f = Sperre.Verdecke(Win.Liste()).Where(x => Enthaelt(x.Titel, titel) || Enthaelt(x.Prozess, titel)).ToList();
                    da = f.Count > 0;
                    if (da) { info = string.Join("\n", f.Select(x => x.Zeile())); Program.Ziel = f[0].H; }
                }
                else
                {
                    IntPtr h = IntPtr.Zero;
                    try { h = Win.Finde(fenster); } catch { }
                    if (h != IntPtr.Zero)
                    {
                        try { da = Uia.Zaehle(h, suche, typ, 8000) > 0; } catch (TimeoutException) { }
                        if (da && !weg) info = Uia.Lesen(h, 0, suche, typ, true, 8, 8000);
                    }
                }
                string dauer = (DateTime.UtcNow - start).TotalSeconds.ToString("0.#", CultureInfo.InvariantCulture) + " s";
                if (da != weg) return T(weg ? "Verschwunden nach " + dauer + "." : "Da nach " + dauer + ":\n" + info);
                if (DateTime.UtcNow > ende)
                    return new Ergebnis { Fehler = true, Text = "Zeit abgelaufen (" + sek + " s): " + (weg ? "ist immer noch da." : "ist nicht erschienen.") + (weg ? "" : FensterHinweis(titel ?? fenster, titel != null)) };
                Thread.Sleep(350);
            }
        }

        /// <summary>Kam nichts, lag es oft nur am Titel: zeigen, welche Fenster gerade offen sind (die auf dem versteckten Bildschirm zuerst).</summary>
        static string FensterHinweis(string gesucht, bool nachTitel)
        {
            try
            {
                if (!nachTitel && Win.Liste().Any(x => Enthaelt(x.Titel, gesucht) || Enthaelt(x.Prozess, gesucht) || "0x" + x.H.ToInt64().ToString("X") == gesucht)) return " Das Fenster selbst ist da.";
                var l = Sperre.Verdecke(Win.Liste());
                l.Reverse();
                return " Kein Fenster enthält \"" + Uia.Kurz(gesucht, 60) + "\" im Titel. Offen sind gerade: " + string.Join("; ", l.Take(8).Select(x => x.Prozess + " \"" + Uia.Kurz(x.Titel, 60) + "\""));
            }
            catch { return ""; }
        }

        static Ergebnis Folge(Dictionary<string, string> p)
        {
            string roh = S(p, "schritte");
            if (roh == null) throw new Exception("Es fehlt die Angabe schritte (Liste).");
            JsonArray liste;
            try { liste = JsonNode.Parse(roh) as JsonArray; }
            catch (Exception ex) { throw new Exception("schritte ist keine gültige Liste: " + ex.Message); }
            if (liste == null || liste.Count == 0) throw new Exception("schritte muss eine Liste mit mindestens einem Schritt sein.");

            var sb = new StringBuilder();
            byte[] bild = null;
            IntPtr letztesZiel = IntPtr.Zero;
            try
            {
                for (int i = 0; i < liste.Count; i++)
                {
                    var d = AusJson(liste[i] as JsonObject);
                    string name = S(d, "werkzeug");
                    d.Remove("werkzeug");
                    string kopf = (i + 1) + ". " + name + ": ";
                    string teil = (i + 1) + "/" + liste.Count;
                    // Was schon lief, darf die KI nach einem Abbruch nicht noch einmal schicken.
                    string schluss = "\nAbgebrochen bei Schritt " + (i + 1) + " von " + liste.Count + "." + (i == 0 ? "" : i == 1 ? " Schritt 1 ist schon ausgeführt." : " Die Schritte 1 bis " + i + " sind schon ausgeführt.");
                    if (Program.SollEnden) { sb.Append(kopf).Append(Fehlerhilfe.Ergaenze((Program.Abbruch ? "abgebrochen, die KI-Anwendung hat den Auftrag zurückgenommen." : "angehalten (Stopp-Schalter).") + schluss, false)).Append('\n'); return new Ergebnis { Fehler = true, Text = sb.ToString(), Bild = bild }; }
                    if (string.Equals(name, "pause", StringComparison.OrdinalIgnoreCase))
                    {
                        int ms = Math.Max(0, Math.Min(I(d, "ms", 300), 10000));
                        for (int rest = ms; rest > 0 && !Program.SollEnden; rest -= 200) Thread.Sleep(Math.Min(rest, 200));
                        sb.Append(kopf).Append(ms).Append(" ms\n");
                        continue;
                    }
                    var w = name == null ? null : Finde(name);
                    if (w == null || w.Name == "folge")
                    {
                        sb.Append(kopf).Append(Fehlerhilfe.Ergaenze("unbekanntes Werkzeug." + schluss, false)).Append('\n');
                        return new Ergebnis { Fehler = true, Text = sb.ToString(), Bild = bild };
                    }
                    string falsch = FalscheAngabe(w, d);
                    if (falsch != null)
                    {
                        sb.Append(kopf).Append(Fehlerhilfe.Ergaenze("Fehler: " + falsch + schluss, false)).Append('\n');
                        return new Ergebnis { Fehler = true, Text = sb.ToString(), Bild = bild };
                    }
                    Program.Ziel = IntPtr.Zero;
                    Program.Unterwegs = false;
                    var uhr = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        // Fenster auf dem versteckten Bildschirm erreicht nur dessen Arbeitsprozess, auch mitten in einer Folge. Er schreibt den Verlauf dann selbst.
                        bool dort = Routbar(w.Name) && Schirm.Betrifft(d);
                        var e = dort ? Schirm.AnWorker(w.Name, d) : Admin.Vielleicht(w.Name, d) ?? w.Tun(d);
                        if (Program.Ziel != IntPtr.Zero && !dort) letztesZiel = Program.Ziel;
                        Program.Log("  folge " + teil + " " + w.Name + " " + Kurzform(d));
                        if (!dort) Verlauf.Schreibe(w.Name, d, Program.Ziel, !e.Fehler, uhr.ElapsedMilliseconds, e.Text, null, teil);
                        if (e.Bild != null) bild = e.Bild;
                        if (e.Fehler)
                        {
                            string t = e.Text.TrimEnd('\n');
                            bool fertig = t.Contains("\n[Art: ") || t.Contains("\n[Kind: ");      // vom Arbeitsprozess kommt die Hilfszeile schon mit
                            sb.Append(kopf).Append(fertig ? t + schluss : Fehlerhilfe.Ergaenze(t + schluss, false)).Append('\n');
                            return new Ergebnis { Fehler = true, Text = sb.ToString(), Bild = bild };
                        }
                        sb.Append(kopf).Append(e.Text.TrimEnd('\n')).Append('\n');
                    }
                    catch (Exception ex)
                    {
                        Exception x = ex;
                        while ((x is AggregateException || x is TargetInvocationException) && x.InnerException != null) x = x.InnerException;
                        if (Program.Ziel != IntPtr.Zero) letztesZiel = Program.Ziel;
                        Program.Log("  FEHLER folge " + teil + " " + w.Name + " " + Kurzform(d) + " → " + Uia.Kurz(x.Message, 140));
                        string was = Freundlich(x);
                        bool offen = Program.Unterwegs && !was.StartsWith("Aufgeschoben", StringComparison.Ordinal);
                        if (offen) was = "Ungewiss: " + was + UngewissHinweis;
                        Verlauf.Schreibe(w.Name, d, Program.Ziel, false, uhr.ElapsedMilliseconds, was, Technik(x), teil);
                        sb.Append(kopf).Append(Fehlerhilfe.Ergaenze((offen ? "" : "Fehler: ") + was + schluss, offen)).Append('\n');
                        return new Ergebnis { Fehler = true, Text = sb.ToString(), Bild = bild };
                    }
                }
                return new Ergebnis { Text = sb.ToString(), Bild = bild };
            }
            finally { Program.Ziel = letztesZiel; }
        }

        public static Werkzeug Finde(string name)
        {
            return Alle.FirstOrDefault(w => string.Equals(w.Name, name, StringComparison.OrdinalIgnoreCase));
        }

        static string Kurzform(Dictionary<string, string> p)
        {
            var sb = new StringBuilder();
            foreach (var kv in p)
            {
                if (kv.Key == "datei") continue;
                string v = kv.Key == "text" || kv.Key == "argumente" ? "(" + (kv.Value ?? "").Length + " Zeichen)"
                         : kv.Key == "schritte" ? "(" + (kv.Value ?? "").Length + " Zeichen)"
                         : Uia.Kurz(Program.OhneGeheimes(kv.Value), 50);
                sb.Append(kv.Key).Append('=').Append(v).Append(' ');
            }
            return sb.ToString().Trim();
        }

        static string Freundlich(Exception x)
        {
            if (x is ElementNotAvailableException) return "Das Element gibt es nicht mehr. Bitte das Fenster neu lesen.";
            if (x is ElementNotEnabledException) return "Das Element ist deaktiviert.";
            if (x is UnauthorizedAccessException) return "Kein Zugriff. Läuft das Zielprogramm als Administrator?";
            if (x is System.Runtime.InteropServices.COMException) return "Das Zielprogramm hat die Anfrage abgelehnt (" + x.Message.Trim() + ").";
            return x.Message;
        }

        /// <summary>Technische Kurzangabe zu einem Fehler (Art und Weg im Programm) – für Fehlerberichte, ohne Inhalte.</summary>
        static string Technik(Exception x)
        {
            var sb = new StringBuilder(x.GetType().Name);
            try
            {
                var frames = new System.Diagnostics.StackTrace(x, false).GetFrames();
                int n = 0;
                if (frames != null)
                    foreach (var f in frames)
                    {
                        var m = f.GetMethod();
                        if (m == null || m.DeclaringType == null) continue;
                        sb.Append(n == 0 ? " in " : " < ").Append(m.DeclaringType.Name).Append('.').Append(m.Name);
                        if (++n >= 7) break;
                    }
            }
            catch { }
            return sb.ToString();
        }

        /// <summary>Zusatz zur Meldung „Ungewiss“: Der Schritt ging schon an das Programm, die Bestätigung fehlt.</summary>
        public const string UngewissHinweis = " Der Schritt kann trotzdem angekommen sein. Nicht wiederholen, sondern erst mit lesen oder fenster nachsehen, was passiert ist.";

        static readonly HashSet<string> Routbare = new HashSet<string>
        { "lesen", "text", "druecken", "schreiben", "tasten", "klick", "rollen", "bild", "warten", "fensteraktion", "menue", "folge" };
        static bool Routbar(string name) { return Routbare.Contains(name); }

        /// <summary>Führt ein Werkzeug aus: prüft den Stopp-Schalter, fängt Fehler ab, bewacht den Fokus, schreibt Protokoll und Verlauf.</summary>
        public static Ergebnis Aufruf(Werkzeug w, Dictionary<string, string> p)
        {
            if (Program.Pause)
            {
                Program.Log("ANGEHALTEN – abgelehnt: " + w.Name + " " + Kurzform(p));
                Verlauf.Schreibe(w.Name, p, IntPtr.Zero, false, 0, "Abgelehnt, weil Geisterhand angehalten ist.", null, null);
                return new Ergebnis { Fehler = true, Text = Fehlerhilfe.Ergaenze("Geisterhand ist angehalten (Stopp-Schalter). Nur der Nutzer kann es im Geisterhand-Fenster wieder freigeben.", false) };
            }
            // Betrifft der Auftrag ein Fenster auf dem versteckten Bildschirm, führt ihn der dortige Arbeitsprozess aus.
            // Ist er nicht erreichbar, bekommt auch das die KI als gewöhnliche Fehlermeldung mit Hilfszeile, nicht als Störung der Verbindung.
            if (Routbar(w.Name))
            {
                try { if (Schirm.Betrifft(p)) return Schirm.AnWorker(w.Name, p); }
                catch (Exception ex)
                {
                    Exception x = ex;
                    while (x is AggregateException && x.InnerException != null) x = x.InnerException;
                    string was = "Fehler: " + Freundlich(x);
                    Program.Log("FEHLER " + w.Name + " " + Kurzform(p) + " → " + Uia.Kurz(was, 160));
                    Verlauf.Schreibe(w.Name, p, IntPtr.Zero, false, 0, was, Technik(x), null);
                    return new Ergebnis { Fehler = true, Text = Fehlerhilfe.Ergaenze(was, false) };
                }
            }
            IntPtr vorher = Win.GetForegroundWindow();
            Win.KlickMerker();
            Program.Ziel = IntPtr.Zero;
            Program.Unterwegs = false;
            Program.Notiz = null;
            var lage = w.Wirkt && !B(p, "halten") && !Program.AmAdmin ? Lage.Vorher() : null;
            var uhr = System.Diagnostics.Stopwatch.StartNew();
            string technik = null;
            Ergebnis e;
            // Solange Geisterhand etwas bedient, darf sich kein Programm selbst nach vorn holen.
            bool sperre = !Program.AmSchirm && !B(p, "halten") && (w.Wirkt || (w.Name == "starten" && !B(p, "vorn")));
            if (sperre) Win.FokusSperre(true);
            try
            {
                var t = Task.Run(() => Admin.Vielleicht(w.Name, p) ?? w.Tun(p));      // immer auf einem Hintergrund-Thread, nie auf dem Fenster-Thread
                t.Wait();
                e = t.Result;
            }
            catch (Exception ex)
            {
                Exception x = ex;
                while ((x is AggregateException || x is TargetInvocationException) && x.InnerException != null) x = x.InnerException;
                string was = Freundlich(x);
                bool spaeter = was.StartsWith("Aufgeschoben", StringComparison.Ordinal);      // Vollbild-Schutz: kein Fehler des Programms
                // Ging vor dem Fehler schon etwas an das Zielprogramm, ist offen, ob es angekommen ist: eigener Zustand „ungewiss“.
                bool offen = !spaeter && Program.Unterwegs;
                e = new Ergebnis { Fehler = true, Text = (spaeter ? "" : offen ? "Ungewiss: " : "Fehler: ") + was + (offen ? UngewissHinweis : "") };
                if (!spaeter) technik = Technik(x);
                if (Environment.GetEnvironmentVariable("GEISTERHAND_DEBUG") == "1") e.Text += "\n" + x;
            }
            finally { if (sperre) Win.FokusSperre(false); }
            uhr.Stop();
            if (e.Fehler) e.Text = Fehlerhilfe.Ergaenze(e.Text, false);
            IntPtr ziel = Program.Ziel;
            if (!Program.AmSchirm && w.Wirkt && !B(p, "halten") && ziel != IntPtr.Zero)
            {
                string h = Win.FokusWache(vorher, ziel, 280);
                if (h != null) e.Text = e.Text.TrimEnd('\n') + "\n" + h;
            }
            if (Program.Notiz != null) e.Text = e.Text.TrimEnd('\n') + "\n" + Program.Notiz;
            if (lage != null && (!e.Fehler || w.Name == "folge"))
            {
                string n = lage.Danach(ziel, w.Name);
                if (n != null) e.Text = e.Text.TrimEnd('\n') + "\n" + n;
            }
            Program.Log((e.Fehler ? "FEHLER " : "") + w.Name + " " + Kurzform(p) + (e.Fehler ? " → " + Uia.Kurz(e.Text, 160) : ""));
            Verlauf.Schreibe(w.Name, p, ziel, !e.Fehler, uhr.ElapsedMilliseconds, e.Text, technik, null);
            return e;
        }
    }
}
