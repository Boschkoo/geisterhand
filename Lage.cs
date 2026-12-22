// Was hat sich nach einem Schritt geändert? Ein Satz für die KI: neues Fenster, geschlossenes Fenster, neuer Titel, Feld mit der Schreibmarke.
// So muss sie nicht nach jedem Klick blind neu lesen.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Geisterhand
{
    class Lage
    {
        Dictionary<IntPtr, string> fenster;

        static List<Fenster> Hole()
        {
            // Auf dem versteckten Bildschirm zählt nur, was dort liegt; beim Nutzer nur, was bei ihm liegt.
            return Program.AmSchirm ? Win.Liste() : Win.ListeHier();
        }

        public static Lage Vorher()
        {
            try { return new Lage { fenster = Hole().ToDictionary(f => f.H, f => f.Titel) }; } catch { return null; }
        }

        /// <summary>Wartet kurz, ob sich etwas tut, und beschreibt es. null, wenn es nichts zu sagen gibt.</summary>
        public string Danach(IntPtr ziel, string werkzeug)
        {
            if (ziel == IntPtr.Zero) return null;
            try
            {
                uint pid;
                Win.GetWindowThreadProcessId(ziel, out pid);
                IntPtr haupt = Win.GetAncestor(ziel, 2);
                if (haupt == IntPtr.Zero) haupt = ziel;
                var teile = new List<string>();
                var bis = DateTime.UtcNow.AddMilliseconds(350);
                while (true)
                {
                    teile.Clear();
                    var jetzt = Hole();
                    foreach (var f in Sperre.Verdecke(jetzt.Where(f => !fenster.ContainsKey(f.H)).ToList()))
                    {
                        // Beim Nutzer können nebenher eigene Fenster aufgehen: dort nur melden, was zum bedienten Programm gehört.
                        if (!Program.AmSchirm && f.Pid != pid && Win.GetAncestor(f.H, 3) != haupt) continue;
                        teile.Add("neues Fenster 0x" + f.H.ToInt64().ToString("X") + " " + f.Prozess + " \"" + Uia.Kurz(f.Titel, 80) + "\"");
                    }
                    string alt;
                    var hier = jetzt.FirstOrDefault(f => f.H == haupt);
                    if (fenster.TryGetValue(haupt, out alt))
                    {
                        if (hier == null && !Win.IsWindow(haupt)) teile.Add("das Fenster ist zu");
                        else if (hier != null && hier.Titel != alt) teile.Add("Titel jetzt \"" + Uia.Kurz(hier.Titel, 80) + "\"");
                    }
                    if (teile.Count > 0 || DateTime.UtcNow >= bis) break;
                    Thread.Sleep(50);
                }
                if (Win.IsWindow(haupt) && werkzeug != "fensteraktion" && werkzeug != "rollen")
                {
                    string m = Uia.Marke(haupt, 500);
                    if (m != null) teile.Add("Schreibmarke in " + m);
                }
                return teile.Count == 0 ? null : "Danach: " + string.Join("; ", teile.Take(5)) + ".";
            }
            catch { return null; }
        }
    }
}
