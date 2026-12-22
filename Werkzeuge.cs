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

        const string ZielText = " Ziel: entweder nr, oder fenster + name (+ typ) – dann wird das Element selbst gesucht und bis zu 3 s darauf gewartet.";

        static Param[] MitZiel(params Param[] weitere)
        {
            var l = new List<Param>
            {
                new Param("nr", "integer", "Nummer des Elements aus lesen."),
                new Param("fenster", "string", "Statt nr: Fenster (Handle 0x..., Programmname oder Teil des Titels) zusammen mit name."),
                new Param("name", "string", "Statt nr: Name des Elements, wie lesen ihn zeigt (genauer Treffer wird bevorzugt)."),
                new Param("typ", "string", "Zusatz zu name: Art des Elements, z. B. Button, Edit, MenuItem."),
                new Param("schirm", "boolean", "true = das Ziel liegt auf dem versteckten Bildschirm (siehe Werkzeug schirm). Bei Fenstern von dort ist das meist automatisch.")
            };
            l.AddRange(weitere);
            return l.ToArray();
        }

        public static readonly List<Werkzeug> Alle = new List<Werkzeug>
        {
            new Werkzeug
            {
                Name = "fenster",
                NurLesen = true,
                Text = "Listet die offenen Fenster: Handle (0x...), Programm, Titel, Lage. Der erste Schritt, um ein Fenster zu finden.",
                Params = new[] { new Param("filter", "string", "Nur Fenster, deren Titel oder Programmname diesen Text enthält.") },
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
                Text = "Liest ein Fenster als Textliste statt als Bild: je Zeile Nummer, Art, \"Name\", Wert und Zustand ([aus], [x], [gewählt], [offen]/[zu], [Fokus]). " +
                       "Die Nummern gelten für druecken, schreiben, text, tasten, klick und rollen. Das Fenster muss dafür nicht vorn sein. " +
                       "Bei großen Fenstern mit suche oder unter eingrenzen.",
                Params = new[]
                {
                    new Param("fenster", "string", "Handle (0x...), Programmname oder Teil des Titels. Entfällt, wenn unter angegeben ist."),
                    new Param("unter", "integer", "Nur den Teil unterhalb dieses Elements lesen (Nummer)."),
                    new Param("suche", "string", "Nur Elemente, deren Name, Wert oder Kennung diesen Text enthält (auch verdeckte)."),
                    new Param("typ", "string", "Nur Elemente dieser Art, z. B. Button, Edit, Hyperlink, ListItem, CheckBox, MenuItem, TabItem, Text."),
                    new Param("alles", "boolean", "Auch Elemente zeigen, die gerade nicht im sichtbaren Bereich liegen."),
                    new Param("max", "integer", "Höchstzahl Zeilen (Vorgabe 250).")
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
                Text = "Betätigt ein Element ohne Maus: Knopf drücken, Link öffnen, Kästchen umschalten, Eintrag wählen, Menü aufklappen. Das Fenster muss nicht vorn sein." + ZielText,
                Params = MitZiel(new Param("aktion", "string", "Optional: waehlen (nur auswählen statt öffnen), aufklappen, zuklappen.") { Werte = new[] { "waehlen", "aufklappen", "zuklappen" } }),
                Tun = p => T(Uia.Druecken(NrPflicht(p), S(p, "aktion")))
            },
            new Werkzeug
            {
                Name = "schreiben",
                Wirkt = true,
                Text = "Setzt den Text eines Eingabefelds direkt (ersetzt den bisherigen Inhalt), ohne Tastatur und ohne Fokus. Auch für das Feld \"Dateiname\" in Dateiauswahl-Fenstern. " +
                       "Stellt auch Schieberegler und Drehfelder: dann eine Zahl als text (lesen zeigt Stand und Bereich, z. B. =50 (0 bis 100))." + ZielText,
                Params = MitZiel(new Param("text", "string", "Der neue Inhalt.", true)),
                Tun = p => T(Uia.Schreiben(NrPflicht(p), p.ContainsKey("text") ? p["text"] : null))
            },
            new Werkzeug
            {
                Name = "text",
                NurLesen = true,
                Text = "Liest den vollständigen Text eines Elements (Dokument, Textfeld, langer Absatz)." + ZielText,
                Params = MitZiel(new Param("max", "integer", "Höchstzahl Zeichen (Vorgabe 4000).")),
                Tun = p => T(Uia.Text(NrPflicht(p), I(p, "max", 4000)))
            },
            new Werkzeug
            {
                Name = "tasten",
                Wirkt = true,
                Text = "Schickt Zeichen oder einzelne Tasten als Fensternachricht an ein Element oder Fenster, ohne die echte Tastatur. " +
                       "Ersatz für schreiben, wenn ein Feld keinen direkten Text annimmt. Auch Tastenkürzel: taste=strg+s, alt+f4, strg+umschalt+t. " +
                       "Ziel: nr, oder fenster + name, oder nur fenster (dann geht es an das ganze Fenster).",
                Params = MitZiel(
                    new Param("text", "string", "Zeichen, die getippt werden."),
                    new Param("taste", "string", "Einzelne Tasten, durch Leerzeichen getrennt: enter, tab, esc, backspace, entf, pos1, ende, links, rechts, hoch, runter, bildauf, bildab, leer, f1 bis f12. " +
                        "Tastenkürzel mit Pluszeichen: strg+a, strg+umschalt+s, alt+f4 (Zusatztasten strg, alt, umschalt; dazu eine Taste, ein Buchstabe oder eine Ziffer).")),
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
                Text = "Klick als Fensternachricht auf ein Element oder einen Punkt im Fenster, ohne den Mauszeiger zu bewegen. Nur nötig, wenn druecken nicht greift. Spiele reagieren darauf nicht. " +
                       "Ziel: nr, oder fenster + name, oder fenster + x + y.",
                Params = MitZiel(
                    new Param("x", "integer", "Punkt in Fensterpunkten ab linker oberer Fensterecke (wie im Bild von bild)."),
                    new Param("y", "integer", "Punkt in Fensterpunkten ab linker oberer Fensterecke."),
                    new Param("doppelt", "boolean", "Doppelklick."),
                    new Param("rechts", "boolean", "Rechte Maustaste.")),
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
                Text = "Rollt ein Element ins Bild (ohne richtung) oder rollt die Liste/Seite, in der es liegt (richtung runter oder hoch)." + ZielText,
                Params = MitZiel(new Param("richtung", "string", "runter oder hoch. Ohne Angabe: Element ins Bild rollen.") { Werte = new[] { "runter", "hoch" } }),
                Tun = p => T(Uia.Rollen(NrPflicht(p), S(p, "richtung")))
            },
            new Werkzeug
            {
                Name = "bild",
                NurLesen = true,
                Text = "Bild eines Fensters, auch wenn es verdeckt ist. Nur als Ersatz, wenn lesen nichts Brauchbares liefert (Spiele, Zeichenflächen, Videos).",
                Params = new[]
                {
                    new Param("fenster", "string", "Handle (0x...), Programmname oder Teil des Titels.", true),
                    new Param("bereich", "string", "Ausschnitt in Fensterpunkten: x,y,breite,höhe."),
                    new Param("breite", "integer", "Größte Bildbreite, darüber wird verkleinert (Vorgabe 1400).")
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
                Text = "Startet ein Programm oder öffnet eine Datei/einen Ordner/eine Adresse, ohne das neue Fenster nach vorn zu holen. Danach mit warten auf das Fenster warten.",
                Params = new[]
                {
                    new Param("pfad", "string", "Programm, Datei, Ordner oder Adresse.", true),
                    new Param("argumente", "string", "Zusätze für das Programm."),
                    new Param("ordner", "string", "Arbeitsordner."),
                    new Param("vorn", "boolean", "Das neue Fenster darf nach vorn kommen (sonst bekommt der Nutzer den Fokus sofort zurück).")
                },
                Tun = p => T(Win.Starten(S(p, "pfad"), S(p, "argumente"), S(p, "ordner"), B(p, "vorn")))
            },
            new Werkzeug
            {
                Name = "schirm",
                Wirkt = true,
                Text = "Der versteckte Bildschirm: ein eigener, für den Nutzer unsichtbarer Windows-Desktop, auf dem Edge und die Aufgaben laufen. " +
                       "Was dort liegt, kann dem Nutzer nie nach vorn springen – deshalb stört Arbeit dort ihn nie, egal was er gerade tut. " +
                       "Die Fenster des versteckten Bildschirms erscheinen ganz normal in fenster und lassen sich wie gewohnt mit lesen, druecken, schreiben bedienen.",
                Params = new[]
                {
                    new Param("aktion", "string", "edge (eine Seite auf dem versteckten Bildschirm in Edge öffnen), start (ein beliebiges Programm dort starten), fenster (zeigen, was dort liegt), bild (Gesamtbild des versteckten Bildschirms), anmelden (dessen Edge einmal sichtbar beim Nutzer öffnen, damit er sich selbst anmeldet), aufraeumen (alles dort schließen).", true) { Werte = new[] { "edge", "start", "fenster", "bild", "anmelden", "aufraeumen" } },
                    new Param("breite", "integer", "Für aktion=bild: größte Bildbreite in Bildpunkten (Standard 1400)."),
                    new Param("url", "string", "Für aktion=edge und aktion=anmelden: die Adresse. anmelden öffnet den Edge des versteckten Bildschirms einmal sichtbar beim Nutzer, damit er sich dort selbst anmeldet (nie selbst anmelden); im Vollbild geht er minimiert und ohne Fokus auf."),
                    new Param("pfad", "string", "Für aktion=start: das Programm."),
                    new Param("argumente", "string", "Für aktion=start: Zusätze für das Programm."),
                    new Param("ordner", "string", "Für aktion=start: Arbeitsordner.")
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
                Text = "Wartet, bis ein Fenster (titel) oder ein Element in einem Fenster (fenster + suche) erscheint – oder mit weg=true, bis es verschwunden ist. Spart wiederholtes Nachsehen.",
                Params = new[]
                {
                    new Param("titel", "string", "Auf ein Fenster warten, dessen Titel oder Programmname diesen Text enthält."),
                    new Param("fenster", "string", "Fenster, in dem ein Element erwartet wird."),
                    new Param("suche", "string", "Text im Namen/Wert des erwarteten Elements."),
                    new Param("typ", "string", "Art des erwarteten Elements, z. B. Button."),
                    new Param("weg", "boolean", "Umgekehrt: warten, bis es verschwunden ist."),
                    new Param("sekunden", "integer", "Höchste Wartezeit (Vorgabe 20, höchstens 120).")
                },
                Tun = Warten
            },
            new Werkzeug
            {
                Name = "downloads",
                NurLesen = true,
                Text = "Sieht nach, ob ein Download fertig ist und wo die Datei liegt. Erst im Browser den Download auslösen, dann aktion=warten. Lädt selbst nichts herunter.",
                Params = new[]
                {
                    new Param("aktion", "string", "warten (bis eine neue Datei fertig geladen ist; Vorgabe) oder liste (die neuesten Dateien zeigen).") { Werte = new[] { "warten", "liste" } },
                    new Param("name", "string", "Für warten: nur Dateien, deren Name diesen Text enthält."),
                    new Param("sekunden", "integer", "Für warten: höchste Wartezeit (Vorgabe 60, höchstens 300)."),
                    new Param("seit", "integer", "Für warten: auch Dateien, die in den letzten so vielen Sekunden schon ankamen (Vorgabe 30)."),
                    new Param("ordner", "string", "Anderer Ordner als der Download-Ordner des Nutzers.")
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
                Text = "Klassische Menüleisten (Datei, Bearbeiten …) und offene Aufklappmenüs (etwa nach klick mit rechts=true) bedienen, ohne sie mit der Maus aufzuklappen. " +
                       "Ohne waehlen: zeigt alle Menüpunkte als Text, auch die der Untermenüs. Mit waehlen: löst den Menüpunkt aus, als hätte ihn jemand angeklickt. " +
                       "Menüs moderner Programme und Webseiten stehen stattdessen in lesen und gehen mit druecken.",
                Params = new[]
                {
                    new Param("fenster", "string", "Handle (0x...), Programmname oder Teil des Titels.", true),
                    new Param("waehlen", "string", "Weg zum Menüpunkt, z. B. \"Datei > Speichern unter\". In einem offenen Aufklappmenü nur der Name des Eintrags."),
                    new Param("schirm", "boolean", "true = das Fenster liegt auf dem versteckten Bildschirm. Bei Fenstern von dort ist das meist automatisch.")
                },
                Tun = p => T(Win.Menue(Win.Finde(S(p, "fenster")), S(p, "waehlen")))
            },
            new Werkzeug
            {
                Name = "fensteraktion",
                Text = "Fenster zeigen (ohne es nach vorn zu holen), minimieren, schliessen, nach hinten legen, verschieben oder in der Größe ändern. " +
                       "Mit vorn bewusst in den Vordergrund holen (nimmt dem Nutzer den Fokus, nur wenn er etwas sehen soll).",
                Params = new[]
                {
                    new Param("fenster", "string", "Handle (0x...), Programmname oder Teil des Titels.", true),
                    new Param("aktion", "string", "zeigen, minimieren, schliessen, vorn, hinten, verschieben, groesse.", true) { Werte = new[] { "zeigen", "minimieren", "schliessen", "vorn", "hinten", "verschieben", "groesse" } },
                    new Param("x", "integer", "Für verschieben."),
                    new Param("y", "integer", "Für verschieben."),
                    new Param("b", "integer", "Breite für groesse."),
                    new Param("h", "integer", "Höhe für groesse.")
                },
                Tun = p => T(Win.Aktion(Win.Finde(S(p, "fenster")), S(p, "aktion"), I(p, "x", 0), I(p, "y", 0), I(p, "b", 800), I(p, "h", 600)))
            },
            new Werkzeug
            {
                Name = "folge",
                Wirkt = true,
                Text = "Führt mehrere Schritte in einem Zug aus und spart so Rückfragen – nötig, wenn ein Zwischenzustand flüchtig ist (aufgeklapptes Menü) " +
                       "oder das Zielfenster dabei kurz nach vorn kommt: der Fokus geht erst am Ende zurück an den Nutzer. " +
                       "Jeder Schritt ist ein Objekt mit \"werkzeug\" und dessen Angaben; Ziele am besten über fenster + name. Bricht beim ersten Fehler ab. " +
                       "Schritte auf dem versteckten Bildschirm gehen auch. Beispiel: [{\"werkzeug\":\"druecken\",\"fenster\":\"Editor\",\"name\":\"Datei\",\"typ\":\"MenuItem\"},{\"werkzeug\":\"druecken\",\"fenster\":\"Editor\",\"name\":\"Speichern\",\"typ\":\"MenuItem\"}]",
                Params = new[] { new Param("schritte", "array", "Liste der Schritte. Sonderschritt: {\"werkzeug\":\"pause\",\"ms\":300}.", true) },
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
