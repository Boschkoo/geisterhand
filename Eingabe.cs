// Maus und Tastatur des Nutzers für den versteckten Bildschirm. Läuft im Arbeitsprozess: Was der Nutzer im Vollbild-Fenster
// (SchirmVollbild.cs) tut, kommt hier als Liste von Ereignissen an und geht als Fensternachricht an das Programm unter dem Zeiger.
// Eingaben werden NIE protokolliert – hier tippt der Nutzer auch Passwörter.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading;

namespace Geisterhand
{
    static class Eingabe
    {
        [DllImport("user32.dll")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint was);
        [DllImport("user32.dll")] static extern int MenuItemFromPoint(IntPtr h, IntPtr menue, POINT p);
        [StructLayout(LayoutKind.Sequential)]
        struct SCROLLBARINFO { public int cbSize; public RECT rc; public int dxyLineButton, xyThumbTop, xyThumbBottom, reserved, s0, s1, s2, s3, s4, s5; }
        [StructLayout(LayoutKind.Sequential)]
        struct SCROLLINFO { public int cbSize; public uint fMask; public int nMin, nMax; public uint nPage; public int nPos, nTrackPos; }
        [DllImport("user32.dll")] static extern bool GetScrollBarInfo(IntPtr h, int objekt, ref SCROLLBARINFO i);
        [DllImport("user32.dll")] static extern bool GetScrollInfo(IntPtr h, int leiste, ref SCROLLINFO i);

        const uint SWP_BLEIB = 0x0001 | 0x0002 | 0x0010;       // Größe, Lage, kein echtes Aktivieren

        static readonly object sperre = new object();
        static IntPtr aktiv;                                   // das Fenster, das die Tasten bekommt
        static IntPtr fang;                                    // Ziel einer gedrückten Maustaste (bis zum Loslassen)
        static int art;                                        // 0 nichts, 1 gewöhnlich, 2 Fenster schieben, 3 Größe ziehen, 4 Knopf in der Titelleiste, 5 Bildlaufleiste ziehen
        static int stelle;                                     // Stelle im Fensterrahmen (HT...)
        static int zeiger;                                     // Randstelle unter dem freien Mauszeiger, für den Pfeil in der Anzeige
        static POINT start;
        static RECT lage;

        static int I(JsonObject o, string n) { return o[n] == null ? 0 : (int)o[n]; }

        /// <summary>Führt die Ereignisse der Reihe nach aus. Rückgabe "menue", wenn der Nutzer auf den Geist in der Taskleiste geklickt hat.</summary>
        public static string Verarbeite(JsonArray liste)
        {
            string aus = "";
            lock (sperre)
            {
                foreach (var n in liste)
                {
                    var o = n as JsonObject;
                    if (o == null) continue;
                    var p = new POINT { X = I(o, "x"), Y = I(o, "y") };
                    switch ((string)o["a"])
                    {
                        case "m": Bewegt(p, I(o, "b")); if (aus != "menue") aus = "z" + (art == 3 ? stelle : art != 0 ? 0 : zeiger); break;
                        case "d": if (Runter(p, I(o, "b"), I(o, "n") > 1)) aus = "menue"; break;
                        case "u": Hoch(p, I(o, "b")); break;
                        case "r": Rad(p, I(o, "n")); break;
                        case "k": Taste(I(o, "v"), I(o, "s") == 1, I(o, "l") == 1, I(o, "g") == 1); break;
                        case "w": Vorholen((IntPtr)(o["h"] == null ? 0L : (long)o["h"])); break;
                        case "c": { string s = (string)o["t"]; IntPtr z = TastenZiel(); if (z != IntPtr.Zero) foreach (char c in s ?? "") Win.ZeichenPost(z, c); break; }
                    }
                }
            }
            return aus;
        }

        // ------------------------------------------------------------ Maus

        static Fenster Unter(POINT p)
        {
            foreach (var f in Schirm.Gemalte())
                if (!f.Mini && p.X >= f.R.Left && p.X < f.R.Right && p.Y >= f.R.Top && p.Y < f.R.Bottom) return f;
            return null;
        }

        static bool Klappfenster(string klasse) { return klasse == "#32768" || klasse == "ComboLBox"; }

        static IntPtr Teil(IntPtr top, POINT p)
        {
            IntPtr ziel = top;
            for (int n = 0; n < 20; n++)
            {
                POINT q = p;
                Win.ScreenToClient(ziel, ref q);
                IntPtr k = Win.ChildWindowFromPointEx(ziel, q, 1 | 4);
                if (k == IntPtr.Zero || k == ziel) break;
                ziel = k;
            }
            return ziel;
        }

        static IntPtr Punkt(IntPtr h, POINT p)
        {
            Win.ScreenToClient(h, ref p);
            p = Win.FuerProgramm(h, p);
            return (IntPtr)(((p.Y & 0xFFFF) << 16) | (p.X & 0xFFFF));
        }

        static int Rahmenstelle(IntPtr h, POINT p)
        {
            IntPtr r;
            Win.SendeNachricht(h, 0x0084, IntPtr.Zero, (IntPtr)(((p.Y & 0xFFFF) << 16) | (p.X & 0xFFFF)), 2, 300, out r);
            return (int)r.ToInt64();
        }

        static void Post(IntPtr h, uint m, int w, POINT p) { Win.PostMessageW(h, m, (IntPtr)w, Punkt(h, p)); }

        /// <summary>Holt ein Fenster auf dem versteckten Bildschirm nach oben und macht es zum Ziel der Tastatur.</summary>
        static void NachOben(IntPtr h)
        {
            Win.SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, SWP_BLEIB);
            if (aktiv == h) return;
            if (aktiv != IntPtr.Zero && Win.IsWindow(aktiv) && Win.IstChromium(aktiv)) Win.ScheinAktiv(aktiv, false);
            aktiv = h;
            if (Win.IstChromium(h)) Win.ScheinAktiv(h, true);
        }

        static bool Runter(POINT p, int taste, bool doppelt)
        {
            art = 0; fang = IntPtr.Zero;
            var f = Unter(p);
            if (f == null)
            {
                IntPtr w;
                int was = Schreibtisch.Treffer(p.X, p.Y, out w);
                if (was == 1) return true;
                if (was == 2 && taste == 1) Umschalten(w);
                return false;
            }
            IntPtr top = f.H;
            if (f.Klasse == "#32768") { MenueKlick(top, p); return false; }
            // Ein Klick neben ein offenes klassisches Menü schließt es, wie bei Windows.
            IntPtr besitzer = Win.MenueBesitzer(top);
            if (besitzer != IntPtr.Zero)
            {
                Win.PostMessageW(besitzer, 0x001F, IntPtr.Zero, IntPtr.Zero);      // WM_CANCELMODE
                for (int i = 0; i < 20 && Win.MenueBesitzer(top) != IntPtr.Zero; i++) Thread.Sleep(10);
                if (Rahmenstelle(top, p) != 5) return false;
            }
            if (!Klappfenster(f.Klasse))
            {
                if (!IsWindowEnabled(top))
                {
                    IntPtr davor = GetWindow(top, 6);          // ein Dialog dieses Fensters wartet auf Antwort: den nach oben holen
                    if (davor != IntPtr.Zero && davor != top) NachOben(davor);
                    return false;
                }
                // Untergeordnete Klappfenster (Browser-Menüs) sind eigene Fenster ohne Titel: die behalten ihre Lage, die Tastatur bleibt beim Hauptfenster.
                if (!string.IsNullOrEmpty(f.Titel)) NachOben(top);
                int ht = Schirm.Rand(f, p);
                if (ht == 0) ht = Rahmenstelle(top, p);
                if (ht != 1 && taste == 1)
                {
                    stelle = ht; start = p; Win.GetWindowRect(top, out lage); fang = top;
                    if (ht == 2)
                    {
                        if (doppelt) { ShowWindowAsync(top, IsZoomed(top) ? 9 : 3); fang = IntPtr.Zero; }
                        else if (!IsZoomed(top)) art = 2;
                        return false;
                    }
                    if (ht >= 10 && ht <= 17) { art = 3; return false; }
                    if (ht == 8 || ht == 9 || ht == 20) { art = 4; return false; }
                    fang = IntPtr.Zero;
                    if (ht == 5 && MenueAufklappen(top, p)) return false;
                    if ((ht == 6 || ht == 7) && Rollbalken(top, ht == 7, p)) return false;
                    Win.PostMessageW(top, 0x00A1, (IntPtr)ht, (IntPtr)(((p.Y & 0xFFFF) << 16) | (p.X & 0xFFFF)));
                    return false;
                }
            }
            IntPtr ziel = Teil(top, p);
            if (ziel != top && taste == 1 && !Win.IstChromium(ziel))
            {
                int ht = Rahmenstelle(ziel, p);
                if ((ht == 6 || ht == 7) && Rollbalken(ziel, ht == 7, p)) return false;
            }
            fang = ziel; art = 1;
            Post(ziel, 0x0200, 0, p);
            uint m = taste == 2 ? 0x0204u : taste == 4 ? 0x0207u : 0x0201u;
            Post(ziel, doppelt ? m + 2 : m, taste == 4 ? 0x10 : taste, p);
            return false;
        }

        static void Bewegt(POINT p, int taste)
        {
            if (art == 1 && fang != IntPtr.Zero) { Post(fang, 0x0200, taste == 4 ? 0x10 : taste, p); return; }
            int dx = p.X - start.X, dy = p.Y - start.Y;
            if (art == 2)
            {
                Win.SetWindowPos(fang, IntPtr.Zero, lage.Left + dx, Math.Max(0, lage.Top + dy), 0, 0, 0x0001 | 0x0004 | 0x0010 | 0x4000);
                return;
            }
            if (art == 3)
            {
                int l = lage.Left, o = lage.Top, r = lage.Right, u = lage.Bottom;
                if (stelle == 10 || stelle == 13 || stelle == 16) l = Math.Min(l + dx, r - 160);
                if (stelle == 11 || stelle == 14 || stelle == 17) r = Math.Max(r + dx, l + 160);
                if (stelle == 12 || stelle == 13 || stelle == 14) o = Math.Min(o + dy, u - 100);
                if (stelle == 15 || stelle == 16 || stelle == 17) u = Math.Max(u + dy, o + 100);
                Win.SetWindowPos(fang, IntPtr.Zero, l, o, r - l, u - o, 0x0004 | 0x0010 | 0x4000);
                return;
            }
            if (art == 4) return;
            if (art == 5) { Zieh(p, false); return; }
            var f = Unter(p);
            zeiger = f == null || Klappfenster(f.Klasse) ? 0 : Schirm.Rand(f, p);
            if (f != null && f.Klasse == "#32768") { MenueZeigen(f.H, p); return; }
            if (f == null || zeiger != 0) return;
            Post(Teil(f.H, p), 0x0200, 0, p);
        }

        static void Hoch(POINT p, int taste)
        {
            if (art == 1 && fang != IntPtr.Zero) Post(fang, taste == 2 ? 0x0205u : taste == 4 ? 0x0208u : 0x0202u, 0, p);
            else if (art == 2 || art == 3) Bewegt(p, taste);
            else if (art == 5) Zieh(p, true);
            else if (art == 4 && fang != IntPtr.Zero && Rahmenstelle(fang, p) == stelle)      // nur, wenn der Zeiger beim Loslassen noch auf dem Knopf ist
            {
                if (stelle == 20) Win.PostMessageW(fang, 0x0010, IntPtr.Zero, IntPtr.Zero);
                else if (stelle == 8) Verkleinern(fang);
                else ShowWindowAsync(fang, IsZoomed(fang) ? 9 : 3);
            }
            art = 0; fang = IntPtr.Zero;
        }

        static void Rad(POINT p, int menge)
        {
            var f = Unter(p);
            if (f == null) return;
            Win.PostMessageW(Teil(f.H, p), 0x020A, (IntPtr)(menge << 16), (IntPtr)(((p.Y & 0xFFFF) << 16) | (p.X & 0xFFFF)));
        }

        /// <summary>
        /// Klick auf die Menüleiste. Ein nachgemachter Mausklick genügt hier nicht (Windows prüft die echte Maustaste), deshalb klappt
        /// das Programm sein Menü wie über die Tastatur auf: in die Leiste gehen, zum Eintrag wandern, aufklappen.
        /// </summary>
        static bool MenueAufklappen(IntPtr h, POINT p)
        {
            IntPtr menue = Win.GetMenu(h);
            if (menue == IntPtr.Zero) return false;
            int i = MenuItemFromPoint(h, menue, p);
            if (i < 0) return false;
            Win.PostMessageW(h, 0x0112, (IntPtr)0xF100, IntPtr.Zero);      // WM_SYSCOMMAND, SC_KEYMENU
            for (int n = 0; n < 40 && Win.MenueBesitzer(h) == IntPtr.Zero; n++) Thread.Sleep(10);
            if (Win.MenueBesitzer(h) == IntPtr.Zero) return true;
            for (int n = 0; n < i; n++) Win.TasteRoh(h, 0x27, false, false, false);
            Win.TasteRoh(h, 0x28, false, false, false);
            return true;
        }

        static IntPtr gezeigtMenue;
        static int gezeigtPunkt = -1;

        /// <summary>Hebt im offenen klassischen Menü den Eintrag unter dem Zeiger hervor.</summary>
        static void MenueZeigen(IntPtr h, POINT p)
        {
            IntPtr menue;
            Win.SendeNachricht(h, 0x01E1, IntPtr.Zero, IntPtr.Zero, 2, 100, out menue);
            int i = menue == IntPtr.Zero ? -1 : MenuItemFromPoint(IntPtr.Zero, menue, p);
            if (i < 0 || (h == gezeigtMenue && i == gezeigtPunkt)) return;
            gezeigtMenue = h; gezeigtPunkt = i;
            Win.PostMessageW(h, 0x01E5, (IntPtr)i, IntPtr.Zero);
        }

        // Bildlaufleisten am Fensterrand: Auch hier wartet Windows auf die echte Maustaste. Deshalb bekommt das Programm gleich die Rollbefehle.
        static bool rollSenkrecht;
        static int rollBahn, rollFrei, rollGriff;

        static bool Rollbalken(IntPtr h, bool senkrecht, POINT p)
        {
            var b = new SCROLLBARINFO { cbSize = Marshal.SizeOf(typeof(SCROLLBARINFO)) };
            if (!GetScrollBarInfo(h, senkrecht ? -5 : -6, ref b)) return false;
            int ab = senkrecht ? b.rc.Top : b.rc.Left, lang = senkrecht ? b.rc.Bottom - b.rc.Top : b.rc.Right - b.rc.Left;
            int wo = (senkrecht ? p.Y : p.X) - ab;
            uint m = senkrecht ? 0x0115u : 0x0114u;
            if (b.xyThumbBottom > b.xyThumbTop && wo >= b.xyThumbTop && wo < b.xyThumbBottom)
            {
                rollSenkrecht = senkrecht; fang = h; art = 5;
                rollBahn = ab + b.dxyLineButton;
                rollGriff = wo - b.xyThumbTop;
                rollFrei = Math.Max(1, lang - 2 * b.dxyLineButton - (b.xyThumbBottom - b.xyThumbTop));
                return true;
            }
            int was = wo < b.dxyLineButton ? 0 : wo >= lang - b.dxyLineButton ? 1 : wo < b.xyThumbTop ? 2 : 3;      // Zeile zurück/vor, Seite zurück/vor
            Win.PostMessageW(h, m, (IntPtr)was, IntPtr.Zero);
            Win.PostMessageW(h, m, (IntPtr)8, IntPtr.Zero);
            return true;
        }

        static void Zieh(POINT p, bool fertig)
        {
            var s = new SCROLLINFO { cbSize = Marshal.SizeOf(typeof(SCROLLINFO)), fMask = 0x17 };
            if (!GetScrollInfo(fang, rollSenkrecht ? 1 : 0, ref s)) return;
            double anteil = Math.Max(0, Math.Min(1, ((rollSenkrecht ? p.Y : p.X) - rollGriff - rollBahn) / (double)rollFrei));
            int hoechst = Math.Max(s.nMin, s.nMax - Math.Max(0, (int)s.nPage - 1));
            int pos = s.nMin + (int)Math.Round(anteil * (hoechst - s.nMin));
            uint m = rollSenkrecht ? 0x0115u : 0x0114u;
            Win.PostMessageW(fang, m, (IntPtr)(((pos & 0xFFFF) << 16) | (fertig ? 4 : 5)), IntPtr.Zero);
            if (fertig) Win.PostMessageW(fang, m, (IntPtr)8, IntPtr.Zero);
        }

        /// <summary>Klick in ein aufgeklapptes klassisches Menü: den Eintrag unter dem Zeiger wählen.</summary>
        static void MenueKlick(IntPtr h, POINT p)
        {
            IntPtr menue;
            Win.SendeNachricht(h, 0x01E1, IntPtr.Zero, IntPtr.Zero, 2, 300, out menue);       // MN_GETHMENU
            if (menue == IntPtr.Zero) return;
            int i = MenuItemFromPoint(IntPtr.Zero, menue, p);
            if (i < 0) return;
            Win.PostMessageW(h, 0x01E5, (IntPtr)i, IntPtr.Zero);      // MN_SELECTITEM
            Win.PostMessageW(h, 0x01ED, (IntPtr)i, IntPtr.Zero);      // MN_BUTTONDOWN
            Win.PostMessageW(h, 0x01EF, (IntPtr)i, IntPtr.Zero);      // MN_BUTTONUP
        }

        static void Verkleinern(IntPtr h)
        {
            ShowWindowAsync(h, 6);
            if (aktiv == h) aktiv = IntPtr.Zero;
        }

        /// <summary>Klick auf ein Programm in der Taskleiste: nach vorn holen, oder verkleinern, wenn es schon vorn ist.</summary>
        static void Umschalten(IntPtr h)
        {
            if (!Win.IsWindow(h)) return;
            if (Win.IsIconic(h)) { ShowWindowAsync(h, 9); Thread.Sleep(80); NachOben(h); return; }
            var vorn = Schirm.Gemalte().FirstOrDefault(f => !f.Mini && !string.IsNullOrEmpty(f.Titel));
            if (vorn != null && vorn.H == h) Verkleinern(h); else NachOben(h);
        }

        /// <summary>Holt ein Fenster aus der Leiste am rechten Rand zurück. Nur Fenster des versteckten Bildschirms.</summary>
        static void Vorholen(IntPtr h)
        {
            if (!Schirm.Gemalte().Any(f => f.H == h)) return;
            if (Win.IsIconic(h)) { ShowWindowAsync(h, 9); Thread.Sleep(80); }
            NachOben(h);
        }

        // ------------------------------------------------------------ Tastatur

        static IntPtr TastenZiel()
        {
            if (aktiv == IntPtr.Zero || !Win.IsWindow(aktiv) || Win.IsIconic(aktiv) || !Win.IsWindowVisible(aktiv))
            {
                aktiv = IntPtr.Zero;
                var f = Schirm.Gemalte().FirstOrDefault(x => !x.Mini && !string.IsNullOrEmpty(x.Titel));
                if (f == null) return IntPtr.Zero;
                NachOben(f.H);
            }
            return Win.IstChromium(aktiv) ? aktiv : Win.TastenZiel(aktiv);
        }

        static void Taste(int vk, bool strg, bool alt, bool um)
        {
            IntPtr z = TastenZiel();
            if (z == IntPtr.Zero || vk <= 0 || vk > 254) return;
            Win.TasteRoh(z, vk, strg, alt, um);
        }
    }
}
