// Wie oft wird der versteckte Bildschirm abgebildet? So selten wie möglich: Der Nutzer spielt nebenher, sein Spiel geht vor.
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace Geisterhand
{
    sealed class Bildtakt
    {
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] static extern IntPtr FensterStil(IntPtr h, int index);

        static readonly bool messen = Environment.GetEnvironmentVariable("GEISTERHAND_MESSEN") == "1";

        readonly string name;
        long grosseAenderung = Environment.TickCount64, kleineAenderung = Environment.TickCount64, eingabe = Environment.TickCount64 - 60000;
        double kosten;                       // geglättete Dauer eines Bildes in ms
        long unsichtbarSeit;

        public Bildtakt(string name) { this.name = name; }

        /// <summary>Der Nutzer greift gerade hinein.</summary>
        public void Eingabe() { Interlocked.Exchange(ref eingabe, Environment.TickCount64); }

        /// <summary>Nach jedem Bild: wie viel vom Bild hat sich geändert (0 bis 1), wie lange hat es gedauert?</summary>
        public void Ergebnis(double anteil, double ms)
        {
            long jetzt = Environment.TickCount64;
            unsichtbarSeit = 0;
            ms = Math.Min(ms, 500);          // ein einmaliger Hänger (Arbeitsprozess startet) soll nicht lange nachwirken
            kosten = kosten == 0 ? ms : kosten * 0.75 + ms * 0.25;
            // Eine blinkende Schreibmarke oder die Uhr ist keine Bewegung: Dafür lohnt die schnelle Folge nicht.
            if (anteil > 0.04) grosseAenderung = jetzt;
            else if (anteil > 0) kleineAenderung = jetzt;
            if (messen) Miss(jetzt, anteil > 0, ms);
        }

        /// <summary>
        /// Abstand von einem Bildanfang zum nächsten in ms. Neben dem Wunsch gilt immer eine Obergrenze für die Rechenlast:
        /// Dauert ein Bild lange, wird der Abstand entsprechend größer (15 heißt: höchstens 15 % der Zeit wird abgebildet).
        /// </summary>
        public int Abstand(bool nebenbei)
        {
            long jetzt = Environment.TickCount64;
            long still = jetzt - grosseAenderung, stillKlein = Math.Min(still, jetzt - kleineAenderung);
            int wunsch, last;
            if (SpielVorn()) { wunsch = stillKlein < 3000 ? 1000 : 3000; last = 3; }
            else if (!nebenbei && jetzt - Interlocked.Read(ref eingabe) < 2500) { wunsch = stillKlein < 700 ? 33 : 66; last = 50; }
            else if (still < 1500) { wunsch = nebenbei ? 200 : 100; last = 15; }
            else if (stillKlein < 1500) { wunsch = 400; last = 8; }
            else { wunsch = still < 10000 ? 500 : 1000; last = 5; }
            return Math.Min(5000, Math.Max(wunsch, (int)(kosten * 100 / last)));
        }

        /// <summary>Nichts zu sehen: nach zehn Sekunden auch die Leitung schließen, dann gibt der Arbeitsprozess seinen Bildspeicher frei.</summary>
        public void Unsichtbar(Bildleitung strom)
        {
            long jetzt = Environment.TickCount64;
            if (unsichtbarSeit == 0) unsichtbarSeit = jetzt;
            else if (jetzt - unsichtbarSeit > 10000) strom.Trenne();
        }

        static long spielGeprueft;
        static volatile bool spiel;

        /// <summary>Ist ein fremdes Programm im Vollbild vorn? Höchstens einmal je Sekunde nachgesehen.</summary>
        static bool SpielVorn()
        {
            long jetzt = Environment.TickCount64;
            if (jetzt - Interlocked.Read(ref spielGeprueft) >= 1000)
            {
                Interlocked.Exchange(ref spielGeprueft, jetzt);
                try { spiel = Win.Vollbild() != null; } catch { }
            }
            return spiel;
        }

        /// <summary>
        /// Ist von diesem Fenster etwas zu sehen? Nein, wenn es minimiert ist, auf einem anderen virtuellen Desktop liegt oder ganz verdeckt ist.
        /// Verdeckt wird an 25 Stellen geprüft. Durchscheinende Fenster (Einblendungen über Spielen) zählen nicht als Verdeckung.
        /// </summary>
        public static bool Sichtbar(IntPtr h)
        {
            if (h == IntPtr.Zero || !Win.IsWindowVisible(h)) return false;
            IntPtr haupt = Win.GetAncestor(h, 2);
            if (Win.IsIconic(haupt)) return false;
            int versteckt;
            if (Win.DwmGetWindowAttribute(haupt, 14, out versteckt, 4) == 0 && versteckt != 0) return false;
            RECT r;
            if (!Win.GetWindowRect(h, out r)) return false;
            int b = r.Right - r.Left, o = r.Bottom - r.Top;
            for (int i = 0; i < 25; i++)
            {
                IntPtr w = WindowFromPoint(new POINT { X = r.Left + b * (2 * (i % 5) + 1) / 10, Y = r.Top + o * (2 * (i / 5) + 1) / 10 });
                if (w == IntPtr.Zero) continue;
                w = Win.GetAncestor(w, 2);
                if (w == haupt || (FensterStil(w, -20).ToInt64() & 0x00080000) != 0) return true;
            }
            return false;
        }

        // Zum Nachmessen am PC: Mit der Umgebungsvariable GEISTERHAND_MESSEN=1 steht alle zehn Sekunden eine Zeile im Protokoll.
        long messStart = Environment.TickCount64;
        double messDauer;
        int gefragt, neue;

        void Miss(long jetzt, bool neu, double ms)
        {
            gefragt++; messDauer += ms;
            if (neu) neue++;
            double s = (jetzt - messStart) / 1000.0;
            if (s < 10) return;
            Program.Log("Bildmessung " + name + ": " + (gefragt / s).ToString("0.0") + " Abfragen/s, " + (neue / s).ToString("0.0") + " neue Bilder/s, " +
                        (messDauer / gefragt).ToString("0.0") + " ms je Bild" + (spiel ? ", Vollbild-Programm vorn" : ""));
            messStart = jetzt; messDauer = 0; gefragt = neue = 0;
        }
    }
}
