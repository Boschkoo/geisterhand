// MCP-Anschluss über Standard-Ein-/Ausgabe: so starten Claude Code, VS Code und die Claude-App das Programm selbst
// ("geisterhand.exe mcp") und reden über Textzeilen mit ihm. Kein Netzwerk, kein offener Port.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace Geisterhand
{
    static class Mcp
    {
        static readonly JsonSerializerOptions Opt = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        // Zwei Zeitalter des Protokolls: Bis 2025-11-25 beginnt jede Verbindung mit „initialize“. Ab 2026-07-28 gibt es das nicht mehr,
        // stattdessen steht die Version in jeder einzelnen Anfrage (_meta). Beides wird bedient, je nachdem, wie die KI-Anwendung fragt.
        const string Neu = "2026-07-28";
        static readonly string[] Alt = { "2025-11-25", "2025-06-18", "2025-03-26", "2024-11-05" };
        const string Vorsilbe = "io.modelcontextprotocol/";

        /// <summary>Ein Werkzeugaufruf, der auf seine Ausführung wartet.</summary>
        class Auftrag
        {
            public JsonNode Id;
            public string Wer;
            public Werkzeug W;
            public JsonNode Angaben;
            public bool Neu;
        }

        static JsonArray WerkzeugListe()
        {
            var arr = new JsonArray();
            foreach (var w in Werkzeuge.Alle)
            {
                var props = new JsonObject();
                var pflicht = new JsonArray();
                foreach (var p in w.Params)
                {
                    var eintrag = new JsonObject { ["type"] = p.Typ, ["description"] = Sprache.Angabe(w.Name, p.Name, p.Text) };
                    if (p.Typ == "array")
                        eintrag["items"] = new JsonObject
                        {
                            ["type"] = "object",
                            ["properties"] = new JsonObject { ["werkzeug"] = new JsonObject { ["type"] = "string" } },
                            ["required"] = new JsonArray("werkzeug")
                        };
                    if (p.Werte != null)
                    {
                        var werte = new JsonArray();
                        foreach (var x in p.Werte) werte.Add(x);
                        eintrag["enum"] = werte;
                    }
                    props[p.Name] = eintrag;
                    if (p.Pflicht) pflicht.Add(p.Name);
                }
                var schema = new JsonObject { ["type"] = "object", ["properties"] = props };
                if (pflicht.Count > 0) schema["required"] = pflicht;
                // Hinweise für die KI-Anwendung (nicht für die KI): Was nur nachsieht, muss sie nicht jedes Mal bestätigen lassen.
                var hinweise = new JsonObject { ["readOnlyHint"] = w.NurLesen };
                if (!w.NurLesen) hinweise["destructiveHint"] = !w.Harmlos;
                arr.Add(new JsonObject { ["name"] = w.Name, ["description"] = Sprache.Werkzeug(w.Name, w.Text), ["inputSchema"] = schema, ["annotations"] = hinweise });
            }
            return arr;
        }

        static JsonObject Rufe(Auftrag a)
        {
            var inhalt = new JsonArray();
            Ergebnis e;
            var o = a.Angaben as JsonObject;
            if (!OperatingSystem.IsWindows()) e = new Ergebnis { Fehler = true, Text = NurWindows };
            else if (a.Angaben != null && o == null)
                e = new Ergebnis { Fehler = true, Text = Fehlerhilfe.Ergaenze("Fehler: Unbekannte Form der Angaben (arguments). Es muss ein Objekt sein.", false) };
            else
            {
                var d = Werkzeuge.AusJson(o);
                string falsch = Werkzeuge.FalscheAngabe(a.W, d);
                e = falsch != null ? new Ergebnis { Fehler = true, Text = Fehlerhilfe.Ergaenze("Fehler: " + falsch, false) } : Werkzeuge.Aufruf(a.W, d);
            }
            if (!string.IsNullOrEmpty(e.Text)) inhalt.Add(new JsonObject { ["type"] = "text", ["text"] = e.Text });
            if (e.Bild != null) inhalt.Add(new JsonObject { ["type"] = "image", ["data"] = Convert.ToBase64String(e.Bild), ["mimeType"] = "image/jpeg" });
            if (inhalt.Count == 0) inhalt.Add(new JsonObject { ["type"] = "text", ["text"] = "(ohne Ausgabe)" });
            return new JsonObject { ["content"] = inhalt, ["isError"] = e.Fehler };
        }

        // Zwei Abläufe: Der eine liest ständig, was die KI-Anwendung schickt, und beantwortet alles Schnelle sofort. Der andere arbeitet
        // die Werkzeugaufrufe nacheinander ab. So kommt ein Abbruch auch dann an, wenn gerade ein langes Warten läuft.
        static readonly object schreibSperre = new object(), standSperre = new object();
        /// <summary>Kennungen aller Aufrufe, die noch keine Antwort haben, und der davon zurückgenommenen. Beide unter standSperre.</summary>
        static readonly HashSet<string> offen = new HashSet<string>(), zurueckgenommen = new HashSet<string>();
        static readonly BlockingCollection<Auftrag> post = new BlockingCollection<Auftrag>();
        static string laufend;
        static bool ende;
        static TextWriter aus;

        static string Kennung(JsonNode id) { return id == null ? null : id.ToJsonString(); }

        static string Wort(JsonNode n)
        {
            string s;
            var v = n as JsonValue;
            return v != null && v.TryGetValue<string>(out s) ? s : null;
        }

        static void Schreibe(JsonNode id, string feld, JsonNode wert)
        {
            string zeile = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), [feld] = wert }.ToJsonString(Opt);
            lock (schreibSperre) aus.WriteLine(zeile);
        }

        static void Antworte(JsonNode id, JsonObject ergebnis, bool neu)
        {
            if (neu)
            {
                ergebnis["resultType"] = "complete";
                ergebnis["_meta"] = new JsonObject { [Vorsilbe + "serverInfo"] = Ich() };
            }
            Schreibe(id, "result", ergebnis);
        }

        static void Fehler(JsonNode id, int code, string text, JsonNode daten = null)
        {
            var f = new JsonObject { ["code"] = code, ["message"] = text };
            if (daten != null) f["data"] = daten;
            Schreibe(id, "error", f);
        }

        static JsonObject Ich() { return new JsonObject { ["name"] = "geisterhand", ["version"] = Program.Version }; }

        /// <summary>Antwort auf jeden Aufruf außerhalb von Windows, dort laufen nur die Prüfserver der Verzeichnisse.</summary>
        public const string NurWindows = "Geisterhand needs Windows 10 or 11. On this system it only lists its tools and cannot run them. Nothing was done.";

        static string Hinweise() { return OperatingSystem.IsWindows() ? HinweiseWindows() : Anleitung.Kurz; }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        static string HinweiseWindows() { return (Monitore.Anweisung() + "\n\n" + Anleitung.Kurz).Trim(); }

        /// <summary>Ab 2026-07-28 Pflicht: wie lange die KI-Anwendung die Antwort aufheben darf. Kurz, weil der Nutzer Sprache und Bildschirm umstellen kann.</summary>
        static JsonObject Haltbar(JsonObject o)
        {
            o["ttlMs"] = 300000;
            o["cacheScope"] = "private";
            return o;
        }

        public static void Lauf()
        {
            var ein = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            aus = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
            Program.Log("MCP-Verbindung gestartet");
            var arbeiter = new Thread(() =>
            {
                foreach (var a in post.GetConsumingEnumerable())
                    try { Bearbeite(a); } catch (Exception ex) { Program.Log("MCP: " + ex.Message); }
            }) { IsBackground = true };
            arbeiter.Start();
            while (true)
            {
                string zeile;
                try { zeile = ein.ReadLine(); } catch (IOException) { zeile = null; }      // Leitung abgerissen: wie ein normales Ende
                if (zeile == null) break;
                if (zeile.Trim().Length == 0) continue;
                // Eine kaputte Nachricht darf nie die ganze Verbindung beenden.
                try
                {
                    var n = JsonNode.Parse(zeile);
                    var mehrere = n as JsonArray;                    // Sammelnachrichten gab es nur in 2025-03-26
                    if (mehrere != null) { foreach (var m in mehrere) if (m is JsonObject) Nimm((JsonObject)m); }
                    else if (n is JsonObject) Nimm((JsonObject)n);
                }
                catch (Exception ex) { Program.Log("MCP, Nachricht nicht verstanden: " + ex.GetType().Name); }
            }
            // Die Anwendung ist zu. Manche beenden uns schon 0,3 Sekunden später: Laufendes Warten deshalb sofort abbrechen (sonst wartet der
            // versteckte Bildschirm allein weiter) und nichts mehr anfangen, dessen Ergebnis niemand sieht. Ein einzelner Schritt läuft zu Ende.
            lock (standSperre) { ende = true; Program.Abbruch = true; }
            post.CompleteAdding();
            arbeiter.Join(3000);
            Program.Log("MCP-Verbindung beendet");
        }

        /// <summary>Eine Nachricht annehmen: Schnelles gleich beantworten, Werkzeugaufrufe einreihen.</summary>
        static void Nimm(JsonObject msg)
        {
            JsonNode id = msg["id"];
            string methode = Wort(msg["method"]);
            if (methode == "notifications/cancelled")
            {
                var angaben = msg["params"] as JsonObject;
                string wen = angaben == null ? null : Kennung(angaben["requestId"]);
                if (wen == null) return;
                lock (standSperre)
                {
                    if (!offen.Contains(wen)) return;                // schon beantwortet: Der Abbruch kam zu spät
                    zurueckgenommen.Add(wen);
                    if (wen == laufend) { Program.Abbruch = true; Program.Log("Auftrag von der KI-Anwendung abgebrochen"); }
                }
                return;
            }
            if (id == null) return;                                  // andere Mitteilungen: nichts zu tun, und nie eine Antwort
            var art = id.GetValueKind();
            if (art != JsonValueKind.String && art != JsonValueKind.Number) { Program.Log("MCP: Anfrage mit ungültiger Kennung"); return; }
            if (methode == null)
            {
                if (msg["result"] == null && msg["error"] == null) Fehler(id, -32600, "Invalid request: method missing");
                return;
            }
            try { Beantworte(id, methode, msg["params"] as JsonObject); }
            catch (Exception ex) { Program.Log("MCP: " + ex.Message); Fehler(id, -32603, ex.Message); }
        }

        static void Beantworte(JsonNode id, string methode, JsonObject angaben)
        {
            var meta = angaben == null ? null : angaben["_meta"] as JsonObject;
            string version = meta == null ? null : Wort(meta[Vorsilbe + "protocolVersion"]);
            bool neu = methode != "initialize" && (version != null || methode == "server/discover");
            if (neu)
            {
                if (version == null) { Fehler(id, -32602, "Invalid params: _meta " + Vorsilbe + "protocolVersion missing"); return; }
                if (version != Neu)
                {
                    Fehler(id, -32022, "Unsupported protocol version", new JsonObject { ["supported"] = new JsonArray(Neu), ["requested"] = version });
                    return;
                }
                if (!(meta[Vorsilbe + "clientCapabilities"] is JsonObject)) { Fehler(id, -32602, "Invalid params: _meta " + Vorsilbe + "clientCapabilities missing"); return; }
            }
            switch (methode)
            {
                case "ping": Antworte(id, new JsonObject(), neu); return;
                case "initialize":
                    // Nur zusagen, was wir können: die gewünschte Fassung, wenn wir sie kennen, sonst unsere neueste mit diesem Ablauf.
                    string wunsch = angaben == null ? null : Wort(angaben["protocolVersion"]);
                    Antworte(id, new JsonObject
                    {
                        ["protocolVersion"] = Array.IndexOf(Alt, wunsch) >= 0 ? wunsch : Alt[0],
                        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                        ["serverInfo"] = Ich(),
                        ["instructions"] = Hinweise()
                    }, false);
                    return;
                case "server/discover":
                    Antworte(id, Haltbar(new JsonObject
                    {
                        ["supportedVersions"] = new JsonArray(Neu),
                        ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                        ["instructions"] = Hinweise()
                    }), true);
                    return;
                case "tools/list":
                    var liste = new JsonObject { ["tools"] = WerkzeugListe() };
                    Antworte(id, neu ? Haltbar(liste) : liste, neu);
                    return;
                case "tools/call":
                    string name = angaben == null ? null : Wort(angaben["name"]);
                    var w = name == null ? null : Werkzeuge.Finde(name);
                    if (w == null) { Fehler(id, -32602, name == null ? "Invalid params: name missing" : "Unknown tool: " + name); return; }
                    string wer = Kennung(id);
                    lock (standSperre) offen.Add(wer);
                    post.Add(new Auftrag { Id = id, Wer = wer, W = w, Angaben = angaben["arguments"], Neu = neu });
                    return;
                default: Fehler(id, -32601, "Method not found: " + methode); return;
            }
        }

        static void Bearbeite(Auftrag a)
        {
            lock (standSperre)
            {
                if (ende) return;
                if (zurueckgenommen.Remove(a.Wer)) { offen.Remove(a.Wer); return; }      // zurückgenommen, bevor es losging
                laufend = a.Wer;
                Program.Abbruch = false;
            }
            JsonObject ergebnis = null;
            string fehler = null;
            try { ergebnis = Rufe(a); }
            catch (Exception ex) { fehler = ex.Message; }
            bool weg;
            lock (standSperre)
            {
                laufend = null;
                offen.Remove(a.Wer);
                weg = zurueckgenommen.Remove(a.Wer);
            }
            if (weg) return;                                         // niemand wartet mehr auf die Antwort
            if (fehler != null) Fehler(a.Id, -32603, fehler);
            else Antworte(a.Id, ergebnis, a.Neu);
        }
    }
}
