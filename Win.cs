// Fenster-Ebene: auflisten, finden, Bild holen, Nachrichten schicken, Programme starten.
// Alles hier arbeitet OHNE echte Maus/Tastatur und ohne dem Nutzer den Fokus zu nehmen.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Geisterhand
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct SHELLEXECUTEINFO
    {
        public int cbSize;
        public uint fMask;
        public IntPtr hwnd;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpVerb;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpFile;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpParameters;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpDirectory;
        public int nShow;
        public IntPtr hInstApp;
        public IntPtr lpIDList;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpClass;
        public IntPtr hkeyClass;
        public uint dwHotKey;
        public IntPtr hIcon;
        public IntPtr hProcess;
    }

    public class Fenster
    {
        public IntPtr H;
        public string Titel, Klasse, Prozess;
        public uint Pid;
        public bool Mini, Vorn;
        public RECT R;

        public string Zeile()
        {
            string lage = Mini ? " [minimiert]" : " " + (R.Right - R.Left) + "x" + (R.Bottom - R.Top) + " bei " + R.Left + "," + R.Top;
            return "0x" + H.ToInt64().ToString("X") + " " + Prozess + " \"" + Titel + "\"" + (Vorn ? " [vorn]" : "") + lage;
        }
    }

    static class Win
    {
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowTextW(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassNameW(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")] public static extern bool ScreenToClient(IntPtr hWnd, ref POINT p);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessageTimeoutW(IntPtr hWnd, uint msg, IntPtr w, string l, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int cmd);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] public static extern IntPtr ChildWindowFromPointEx(IntPtr parent, POINT p, uint flags);
        [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] public static extern uint MapVirtualKeyW(uint code, uint mapType);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attr, out int value, int size);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern bool ShellExecuteExW(ref SHELLEXECUTEINFO info);
        [DllImport("kernel32.dll")] public static extern uint GetProcessId(IntPtr handle);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool attach);
        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")] public static extern IntPtr SendeNachricht(IntPtr hWnd, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
        [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

        /// <summary>true bei Fenstern auf Chromium-Basis (Edge, Chrome, WebView2, Electron).</summary>
        public static bool IstChromium(IntPtr h)
        {
            return Klasse(h).StartsWith("Chrome_", StringComparison.Ordinal);
        }

        [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr eltern, EnumWindowsProc cb, IntPtr lParam);

        /// <summary>true bei Browsern (auch Firefox) und bei Programmen, in denen irgendwo ein Chromium-Teil steckt (WebView2).</summary>
        public static bool HatBrowser(IntPtr h)
        {
            if (IstChromium(h) || Klasse(h) == "MozillaWindowClass") return true;
            bool da = false;
            EnumChildWindows(h, (k, l) => { da = IstChromium(k); return !da; }, IntPtr.Zero);
            return da;
        }

        [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr h);
        [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr ctx);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int art, out uint x, out uint y);

        /// <summary>
        /// Rechnet einen Punkt im Fenster (echte Bildpunkte) in das Maß um, in dem das Programm selbst denkt. Ältere Programme wissen nichts von der
        /// Vergrößerung ihres Bildschirms, Windows zieht ihr Bild nur auf. Eigene Nachrichten übersetzt Windows dabei nicht: Bei 150 % ginge der Klick sonst daneben.
        /// </summary>
        public static POINT FuerProgramm(IntPtr h, POINT p)
        {
            try
            {
                if (GetAwarenessFromDpiAwarenessContext(GetWindowDpiAwarenessContext(h)) > 1) return p;      // 2 = kennt jeden Bildschirm selbst
                uint soll = GetDpiForWindow(h), x, y;
                IntPtr wurzel = GetAncestor(h, 2);
                if (soll == 0 || GetDpiForMonitor(MonitorFromWindow(wurzel == IntPtr.Zero ? h : wurzel, 2), 0, out x, out y) != 0 || x == 0 || x == soll) return p;
                return new POINT { X = (int)Math.Floor(p.X * (double)soll / x), Y = (int)Math.Floor(p.Y * (double)soll / x) };
            }
            catch { return p; }
        }

        /// <summary>Das Fenster, das bei Chromium die Tasten verarbeitet (Chrome_WidgetWin_*), von einem Teilfenster aus gesucht.</summary>
        public static IntPtr ChromiumFenster(IntPtr h)
        {
            IntPtr p = h;
            for (int n = 0; n < 12 && p != IntPtr.Zero; n++)
            {
                if (Klasse(p).StartsWith("Chrome_WidgetWin", StringComparison.Ordinal)) return p;
                p = GetAncestor(p, 1);
            }
            return h;
        }

        /// <summary>
        /// Chromium-Fenster nehmen Tasten nur an, solange sie sich für aktiv halten. Hier wird ihnen das
        /// vorgespielt (an) bzw. wieder genommen (aus), ohne dass das Fenster wirklich nach vorn kommt.
        /// </summary>
        public static void ScheinAktiv(IntPtr h, bool an)
        {
            IntPtr r;
            if (an)
            {
                SendeNachricht(h, 0x0086, (IntPtr)1, IntPtr.Zero, 2, 400, out r);   // WM_NCACTIVATE
                SendeNachricht(h, 0x0006, (IntPtr)1, IntPtr.Zero, 2, 400, out r);   // WM_ACTIVATE, aktiv
                SendeNachricht(h, 0x0007, IntPtr.Zero, IntPtr.Zero, 2, 400, out r); // WM_SETFOCUS
            }
            else
            {
                SendeNachricht(h, 0x0008, IntPtr.Zero, IntPtr.Zero, 2, 400, out r); // WM_KILLFOCUS
                SendeNachricht(h, 0x0006, IntPtr.Zero, IntPtr.Zero, 2, 400, out r); // WM_ACTIVATE, inaktiv
                SendeNachricht(h, 0x0086, IntPtr.Zero, IntPtr.Zero, 2, 400, out r);
            }
        }

        /// <summary>Holt ein Fenster nach vorn (gibt z. B. dem Nutzer sein Fenster zurück, wenn ein neues den Fokus genommen hat).</summary>
        public static bool NachVorn(IntPtr h)
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == h) return true;
            uint pid;
            uint fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out pid);
            uint ich = GetCurrentThreadId();
            bool verbunden = fgThread != 0 && fgThread != ich && AttachThreadInput(ich, fgThread, true);
            try
            {
                if (IsIconic(h)) ShowWindow(h, 9);
                BringWindowToTop(h);
                SetForegroundWindow(h);
            }
            finally { if (verbunden) AttachThreadInput(ich, fgThread, false); }
            Thread.Sleep(60);
            return GetForegroundWindow() == h;
        }

        public static string Titel(IntPtr h)
        {
            var sb = new StringBuilder(512);
            GetWindowTextW(h, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string Klasse(IntPtr h)
        {
            var sb = new StringBuilder(256);
            GetClassNameW(h, sb, sb.Capacity);
            return sb.ToString();
        }

        static string ProzessName(uint pid)
        {
            try { return Process.GetProcessById((int)pid).ProcessName; } catch { return "?"; }
        }

        public static Fenster Info(IntPtr h)
        {
            var f = new Fenster { H = h, Titel = Titel(h), Klasse = Klasse(h), Mini = IsIconic(h), Vorn = GetForegroundWindow() == h };
            GetWindowThreadProcessId(h, out f.Pid);
            f.Prozess = ProzessName(f.Pid);
            GetWindowRect(h, out f.R);
            return f;
        }

        /// <summary>Nur die Fenster des Desktops, auf dem dieser Prozess läuft.</summary>
        public static List<Fenster> ListeHier()
        {
            var liste = new List<Fenster>();
            EnumWindows((h, l) =>
            {
                if (!IsWindowVisible(h)) return true;
                string t = Titel(h);
                if (t.Length == 0) return true;
                int versteckt;
                if (DwmGetWindowAttribute(h, 14, out versteckt, 4) == 0 && versteckt != 0) return true;   // "cloaked" = Geisterfenster
                string k = Klasse(h);
                if (k == "Progman" || k == "WorkerW") return true;
                liste.Add(Info(h));
                return true;
            }, IntPtr.Zero);
            return liste;
        }

        /// <summary>Alle sichtbaren Hauptfenster mit Titel (auch Dialoge wie "Öffnen").</summary>
        public static List<Fenster> Liste()
        {
            var liste = ListeHier();
            // Dazu die Fenster des versteckten Bildschirms, falls es ihn gibt (EnumWindows zeigt nur den sichtbaren Desktop).
            try
            {
                if (Schirm.Offen)
                {
                    var da = new HashSet<IntPtr>(liste.Select(f => f.H));
                    foreach (var f in Schirm.Fenster()) if (da.Add(f.H)) liste.Add(f);
                }
            }
            catch { }
            return liste;
        }

        /// <summary>Fenster aus einer Angabe finden: Handle (0x...), Programmname oder Teil des Titels.</summary>
        public static IntPtr Finde(string spec)
        {
            if (string.IsNullOrWhiteSpace(spec))
                throw new Exception("Es fehlt die Angabe fenster (Handle wie 0x1A2B, Programmname oder Teil des Titels).");
            spec = spec.Trim();
            long hv;
            if (spec.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
                long.TryParse(spec.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hv))
            {
                var h = (IntPtr)hv;
                if (!IsWindow(h)) throw new Exception("Das Fenster " + spec + " gibt es nicht (mehr).");
                Sperre.Pruefe(h);
                Program.Ziel = h;
                return h;
            }
            var alle = Liste();
            string pn = spec.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? spec.Substring(0, spec.Length - 4) : spec;
            var treffer = alle.Where(f => string.Equals(f.Prozess, pn, StringComparison.OrdinalIgnoreCase)).ToList();
            if (treffer.Count == 0)
                treffer = alle.Where(f => f.Titel.IndexOf(spec, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
            if (treffer.Count == 0)
            {
                string offen = string.Join("\n", Sperre.Verdecke(alle).Take(12).Select(t => t.Zeile()));
                throw new Exception("Kein Fenster gefunden für \"" + spec + "\"." + (offen.Length > 0 ? " Offen sind:\n" + offen : ""));
            }
            if (treffer.Count > 1)
                throw new Exception("Mehrere Fenster passen auf \"" + spec + "\" – bitte das Handle nehmen:\n" + string.Join("\n", Sperre.Verdecke(treffer).Select(t => t.Zeile())));
            Sperre.Pruefe(treffer[0].H);
            Program.Ziel = treffer[0].H;
            return treffer[0].H;
        }

        [DllImport("user32.dll")] static extern short GetAsyncKeyState(int taste);
        [DllImport("user32.dll")] static extern bool LockSetForegroundWindow(uint code);
        [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr mon, ref MONITORINFO mi);
        [DllImport("user32.dll")] public static extern int GetDlgCtrlID(IntPtr h);
        [DllImport("user32.dll")] public static extern int GetWindowLongW(IntPtr hWnd, int index);

        /// <summary>Klassisches Windows-Eingabefeld, das seine Zeichen verdeckt (Passwort-Stil) – zweites Merkmal neben der Auskunft der Bedienschnittstelle.</summary>
        public static bool PasswortStil(IntPtr h)
        {
            if (h == IntPtr.Zero || Klasse(h).IndexOf("EDIT", StringComparison.OrdinalIgnoreCase) < 0) return false;
            return (GetWindowLongW(h, -16) & 0x20) != 0;      // GWL_STYLE, ES_PASSWORD
        }

        // ---------------------------------------------------------------- Menüs ohne Aufklappen
        // Klassische Menüs brauchen zum Aufklappen den Vordergrund und die echte Maus. Hier werden sie stattdessen
        // als Text gelesen und der gewünschte Punkt direkt ausgelöst – so, wie das Programm es nach einem Klick erfährt.

        [DllImport("user32.dll")] public static extern IntPtr GetMenu(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int GetMenuItemCount(IntPtr hMenu);
        [DllImport("user32.dll")] static extern IntPtr GetSubMenu(IntPtr hMenu, int pos);
        [DllImport("user32.dll")] static extern uint GetMenuItemID(IntPtr hMenu, int pos);
        [DllImport("user32.dll")] static extern uint GetMenuState(IntPtr hMenu, uint item, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetMenuStringW(IntPtr hMenu, uint item, StringBuilder text, int max, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string klasse, string titel);
        [DllImport("user32.dll")] static extern bool GetKeyboardState(byte[] zustand);
        [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] zustand);

        class MenuPunkt
        {
            public string Text = "", Kuerzel = "";
            public uint Id;
            public int Pos;
            public bool Aus, Haken, Trenner;
            public List<MenuPunkt> Kinder;          // null = kein Untermenü
        }

        static string MenuText(string roh, out string kuerzel)
        {
            kuerzel = "";
            int t = roh.IndexOf('\t');
            if (t >= 0) { kuerzel = roh.Substring(t + 1).Trim(); roh = roh.Substring(0, t); }
            var sb = new StringBuilder();
            for (int i = 0; i < roh.Length; i++)
            {
                if (roh[i] == '&') { if (i + 1 < roh.Length && roh[i + 1] == '&') { sb.Append('&'); i++; } continue; }
                sb.Append(roh[i]);
            }
            return sb.ToString().Trim();
        }

        /// <summary>Liest ein Menü als Baum. Mit fenster wird dem Programm vorher gesagt, dass das Untermenü gleich gezeigt würde – viele füllen es erst dann.</summary>
        static List<MenuPunkt> MenuBaum(IntPtr fenster, IntPtr menue, int tiefe)
        {
            var l = new List<MenuPunkt>();
            int n = GetMenuItemCount(menue);
            if (n <= 0 || n > 400) return l;
            for (int i = 0; i < n; i++)
            {
                uint st = GetMenuState(menue, (uint)i, 0x400);          // MF_BYPOSITION
                if (st == 0xFFFFFFFF) continue;
                var sb = new StringBuilder(260);
                GetMenuStringW(menue, (uint)i, sb, sb.Capacity, 0x400);
                var p = new MenuPunkt { Pos = i };
                p.Text = MenuText(sb.ToString(), out p.Kuerzel);
                IntPtr unter = GetSubMenu(menue, i);
                uint z = unter != IntPtr.Zero ? (st & 0xFF) : st;       // bei Untermenüs steht weiter oben die Zahl der Einträge
                p.Trenner = unter == IntPtr.Zero && (z & 0x800) != 0;
                p.Aus = (z & 0x3) != 0;
                p.Haken = (z & 0x8) != 0;
                if (unter != IntPtr.Zero)
                {
                    p.Kinder = new List<MenuPunkt>();
                    if (tiefe < 5)
                    {
                        IntPtr r;
                        if (fenster != IntPtr.Zero) SendeNachricht(fenster, 0x0117, unter, (IntPtr)i, 2, 1500, out r);      // WM_INITMENUPOPUP
                        p.Kinder = MenuBaum(fenster, unter, tiefe + 1);
                    }
                }
                else p.Id = GetMenuItemID(menue, i);
                l.Add(p);
            }
            return l;
        }

        static void MenuZeilen(List<MenuPunkt> l, int tiefe, StringBuilder sb, ref int zeilen)
        {
            foreach (var p in l)
            {
                if (p.Trenner) continue;
                if (zeilen >= 400) { if (zeilen == 400) { sb.Append("… weitere Einträge\n"); zeilen++; } return; }
                sb.Append(' ', tiefe * 2).Append(p.Text.Length > 0 ? p.Text : "(ohne Text)");
                if (p.Kuerzel.Length > 0) sb.Append("   (").Append(p.Kuerzel).Append(')');
                if (p.Haken) sb.Append(" [x]");
                if (p.Aus) sb.Append(" [aus]");
                if (p.Kinder != null) sb.Append(" >");
                sb.Append('\n');
                zeilen++;
                if (p.Kinder != null) MenuZeilen(p.Kinder, tiefe + 1, sb, ref zeilen);
            }
        }

        static string MenuKern(string s) { return (s ?? "").Trim().TrimEnd('.', '…', ' ').ToLowerInvariant(); }

        static void MenuSammle(List<MenuPunkt> l, string weg, List<KeyValuePair<string, MenuPunkt>> aus)
        {
            foreach (var p in l)
            {
                if (p.Trenner) continue;
                string w = weg.Length > 0 ? weg + " > " + p.Text : p.Text;
                aus.Add(new KeyValuePair<string, MenuPunkt>(w, p));
                if (p.Kinder != null) MenuSammle(p.Kinder, w, aus);
            }
        }

        static MenuPunkt MenuFinde(List<MenuPunkt> baum, string pfad, out string weg)
        {
            var teile = pfad.Split('>').Select(t => t.Trim()).Where(t => t.Length > 0).ToArray();
            if (teile.Length == 0) throw new Exception("Die Angabe waehlen ist leer.");
            var ebene = baum;
            MenuPunkt p = null;
            var namen = new List<string>();
            for (int i = 0; i < teile.Length; i++)
            {
                if (ebene == null) throw new Exception("„" + string.Join(" > ", namen) + "“ hat kein Untermenü.");
                string k = MenuKern(teile[i]);
                var kand = ebene.Where(x => !x.Trenner && MenuKern(x.Text) == k).ToList();
                if (kand.Count == 0) kand = ebene.Where(x => !x.Trenner && MenuKern(x.Text).StartsWith(k, StringComparison.Ordinal)).ToList();
                if (kand.Count == 0) kand = ebene.Where(x => !x.Trenner && MenuKern(x.Text).Contains(k)).ToList();
                if (kand.Count == 0 && teile.Length == 1)
                {
                    // Nur ein Name angegeben: im ganzen Menü suchen.
                    var alle = new List<KeyValuePair<string, MenuPunkt>>();
                    MenuSammle(baum, "", alle);
                    var tr = alle.Where(a => MenuKern(a.Value.Text) == k).ToList();
                    if (tr.Count == 1) { weg = tr[0].Key; return tr[0].Value; }
                    if (tr.Count > 1) throw new Exception("Mehrere Menüpunkte heißen so: " + string.Join("; ", tr.Select(a => a.Key)) + ". Bitte den Weg angeben (Menü > Eintrag).");
                }
                if (kand.Count == 0)
                    throw new Exception("Kein Menüpunkt „" + teile[i] + "“" + (namen.Count > 0 ? " in „" + string.Join(" > ", namen) + "“" : "") + ". Vorhanden: " +
                                        string.Join(", ", ebene.Where(x => !x.Trenner && x.Text.Length > 0).Select(x => x.Text)) + ".");
                if (kand.Count > 1) throw new Exception("„" + teile[i] + "“ passt auf mehrere Menüpunkte: " + string.Join(", ", kand.Select(x => x.Text)) + ".");
                p = kand[0];
                namen.Add(p.Text);
                ebene = p.Kinder;
            }
            weg = string.Join(" > ", namen);
            return p;
        }

        /// <summary>Gerade offene Aufklappmenüs eines Programms (z. B. nach einem Rechtsklick), das zuletzt aufgegangene zuerst.</summary>
        static List<IntPtr> OffeneMenues(IntPtr fenster)
        {
            uint pid;
            uint faden = GetWindowThreadProcessId(fenster, out pid);
            var l = new List<IntPtr>();
            IntPtr h = IntPtr.Zero;
            for (int i = 0; i < 300; i++)
            {
                h = FindWindowExW(IntPtr.Zero, h, "#32768", null);
                if (h == IntPtr.Zero) break;
                uint p2;
                if (GetWindowThreadProcessId(h, out p2) == faden && IsWindowVisible(h)) l.Add(h);
            }
            return l;
        }

        static string MenuAusloesen(IntPtr fenster, MenuPunkt p, string weg)
        {
            if (p.Kinder != null)
            {
                var sb = new StringBuilder("„" + weg + "“ ist ein Menü der klassischen Menüleiste. Es wird nicht aufgeklappt, seine Einträge sind:\n");
                int z = 0;
                MenuZeilen(p.Kinder, 1, sb, ref z);
                sb.Append("Auslösen mit dem Werkzeug menue: waehlen=\"" + weg + " > Eintrag\".\n");
                return sb.ToString();
            }
            if (p.Aus) throw new Exception("Der Menüpunkt „" + weg + "“ ist gerade deaktiviert.");
            Schutz(fenster, "Einen Menüpunkt zu wählen");      // kann ein Fenster öffnen, das sich nach vorn holt
            Program.Unterwegs = true;
            PostMessageW(fenster, 0x0111, (IntPtr)(p.Id & 0xFFFF), IntPtr.Zero);      // WM_COMMAND: so erfährt das Programm von einem gewählten Menüpunkt
            return "Menüpunkt „" + weg + "“ gewählt.";
        }

        static List<MenuPunkt> Leiste(IntPtr fenster)
        {
            IntPtr leiste = GetMenu(fenster);
            if (leiste == IntPtr.Zero || GetMenuItemCount(leiste) <= 0) return null;
            IntPtr r;
            SendeNachricht(fenster, 0x0116, leiste, IntPtr.Zero, 2, 1500, out r);      // WM_INITMENU
            return MenuBaum(fenster, leiste, 0);
        }

        /// <summary>Werkzeug menue: klassische Menüleiste oder offenes Aufklappmenü lesen (waehlen leer) oder einen Punkt auslösen.</summary>
        public static string Menue(IntPtr fenster, string waehlen)
        {
            if (fenster == IntPtr.Zero || !IsWindow(fenster)) throw new Exception("Es fehlt die Angabe fenster.");
            IntPtr wurzel = GetAncestor(fenster, 2);
            if (wurzel != IntPtr.Zero) fenster = wurzel;
            Program.Ziel = fenster;
            bool lesen = string.IsNullOrWhiteSpace(waehlen);

            var offen = OffeneMenues(fenster);
            if (offen.Count > 0)
            {
                // Das zuletzt aufgegangene Menü liegt ganz vorn: darin wird gewählt.
                IntPtr vorn = offen[0], hm;
                SendeNachricht(vorn, 0x01E1, IntPtr.Zero, IntPtr.Zero, 2, 1500, out hm);      // MN_GETHMENU
                if (hm == IntPtr.Zero) throw new Exception("Das offene Aufklappmenü lässt sich nicht lesen. Schließen mit tasten und taste=esc.");
                var punkte = MenuBaum(IntPtr.Zero, hm, 5);
                if (lesen)
                {
                    var sb = new StringBuilder("Offenes Aufklappmenü. Wählen mit waehlen=\"Eintrag\", schließen mit tasten und taste=esc:\n");
                    int z = 0;
                    MenuZeilen(punkte, 1, sb, ref z);
                    return sb.ToString();
                }
                string w;
                var p = MenuFinde(punkte, waehlen, out w);
                if (p.Aus) throw new Exception("Der Menüpunkt „" + w + "“ ist gerade deaktiviert.");
                Program.Unterwegs = true;
                IntPtr r;
                SendeNachricht(vorn, 0x01E5, (IntPtr)p.Pos, IntPtr.Zero, 2, 1500, out r);      // MN_SELECTITEM: Eintrag anwählen …
                TastePost(vorn, "enter");                                                      // … und bestätigen
                return p.Kinder != null ? "Untermenü „" + w + "“ geöffnet. Mit menue weiterlesen." : "Menüpunkt „" + w + "“ gewählt.";
            }

            var baum = Leiste(fenster);
            if (baum == null)
                throw new Exception("Dieses Fenster hat keine klassische Menüleiste und gerade kein offenes Aufklappmenü. Menüs moderner Programme stehen in lesen und gehen mit druecken.");
            if (lesen)
            {
                var sb = new StringBuilder("Menüleiste, als Text gelesen (nichts wurde aufgeklappt). Auslösen mit waehlen=\"Menü > Eintrag\":\n");
                int z = 0;
                MenuZeilen(baum, 1, sb, ref z);
                return sb.ToString();
            }
            string weg;
            var punkt = MenuFinde(baum, waehlen, out weg);
            return MenuAusloesen(fenster, punkt, weg);
        }

        /// <summary>Für druecken auf einen Eintrag der klassischen Menüleiste: direkt auslösen statt aufklappen. null = kein solcher Eintrag.</summary>
        public static string MenueDirekt(IntPtr fenster, string name)
        {
            IntPtr wurzel = GetAncestor(fenster, 2);
            if (wurzel != IntPtr.Zero) fenster = wurzel;
            if (OffeneMenues(fenster).Count > 0) return null;
            var baum = Leiste(fenster);
            if (baum == null) return null;
            string k = MenuKern(name);
            var oben = baum.Where(x => !x.Trenner && MenuKern(x.Text) == k).ToList();
            if (oben.Count != 1) return null;
            return MenuAusloesen(fenster, oben[0], oben[0].Text);
        }
        [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
        [DllImport("user32.dll")] public static extern int GetWindowTextLengthW(IntPtr h);

        [StructLayout(LayoutKind.Sequential)]
        struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }

        [DllImport("user32.dll")] static extern bool GetClipCursor(out RECT r);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int n);

        /// <summary>
        /// Ist der Nutzer gerade in einer Vollbild-Anwendung (Spiel, Film, Präsentation)? Gibt ihren Programmnamen zurück, sonst null.
        /// Dann gilt der Vollbild-Schutz: Geisterhand tut nichts, was ihm Fokus oder Tastatur nehmen könnte.
        /// </summary>
        public static string Vollbild() { string g; return Vollbild(out g); }

        public static string Vollbild(out string grund)
        {
            grund = null;
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return null;
            string kl = Klasse(fg);
            if (kl == "Progman" || kl == "WorkerW" || kl == "Shell_TrayWnd" || kl == "XamlExplorerHostIslandWindow" || kl == "MultitaskingViewFrame") return null;     // Desktop, Taskleiste, Fensterübersicht
            if (Titel(fg) == SchirmVollbild.Titel)
            {
                uint eigen;
                GetWindowThreadProcessId(fg, out eigen);
                if (ProzessName(eigen) == "geisterhand") return null;      // die eigene Vollbild-Ansicht ist kein Spiel
            }
            RECT r;
            if (GetWindowRect(fg, out r))
            {
                IntPtr mon = MonitorFromWindow(fg, 2);
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (mon != IntPtr.Zero && GetMonitorInfoW(mon, ref mi))
                {
                    // Genau so groß wie der Bildschirm = Vollbild. Ein maximiertes Fenster ragt ringsum einige Pixel über den Rand und zählt nicht.
                    var m = mi.rcMonitor;
                    if (Math.Abs(r.Left - m.Left) <= 1 && Math.Abs(r.Top - m.Top) <= 1 && Math.Abs(r.Right - m.Right) <= 1 && Math.Abs(r.Bottom - m.Bottom) <= 1)
                        grund = "das Fenster füllt den ganzen Bildschirm";
                }
            }
            if (grund == null)
            {
                int st;
                try
                {
                    if (SHQueryUserNotificationState(out st) == 0)
                    {
                        if (st == 3) grund = "ein Spiel läuft im Vollbild";
                        else if (st == 4) grund = "der Präsentationsmodus ist an";
                    }
                }
                catch { }
            }
            if (grund == null)
            {
                // Spiele im Fenstermodus fangen die Maus ein: der erlaubte Mausbereich ist dann kleiner als alle Bildschirme zusammen.
                RECT cl;
                try
                {
                    if (GetClipCursor(out cl))
                    {
                        int vw = GetSystemMetrics(78), vh = GetSystemMetrics(79);
                        if (vw > 0 && vh > 0 && (cl.Right - cl.Left < vw - 2 || cl.Bottom - cl.Top < vh - 2)) grund = "das Programm hält die Maus fest";
                    }
                }
                catch { }
            }
            if (grund == null) return null;
            uint pid;
            GetWindowThreadProcessId(fg, out pid);
            return ProzessName(pid);
        }

        /// <summary>
        /// Der Vollbild-Schutz ist von Haus aus aus: Geisterhand soll auch arbeiten, während der Nutzer spielt. Drängelt sich ein
        /// Programm nach vorn, bekommt er den Fokus sofort zurück. Einschalten: Einstellung vollbildschutz=an.
        /// </summary>
        public static bool SchutzAn
        {
            get { string s; return Einstellung.HoleSicher("vollbildschutz", out s) && s == "an"; }
        }

        /// <summary>
        /// Vollbild-Schutz. Wirft, wenn der Nutzer im Vollbild ist und die Aktion ein anderes Fenster betrifft.
        /// Aufgerufen vor allem, was einem Fenster den Fokus geben kann (Bedienschnittstelle, Programmstart, nach vorn holen).
        /// </summary>
        public static void Schutz(IntPtr ziel, string was)
        {
            if (Program.AmSchirm || !SchutzAn) return;    // der versteckte Bildschirm ist unsichtbar: dort gibt es nichts zu schützen
            string voll = Vollbild();
            if (voll == null) return;
            if (ziel != IntPtr.Zero && GetAncestor(ziel, 2) == GetAncestor(GetForegroundWindow(), 2)) return;     // das Vollbild-Fenster selbst ist das Ziel
            throw new Exception("Aufgeschoben (Vollbild-Schutz): Der Nutzer ist gerade im Vollbild (" + voll + "). " + was +
                                " könnte ihm Fokus oder Tastatur nehmen, deshalb macht Geisterhand das jetzt nicht. Später erneut versuchen, wenn das Vollbild beendet ist.");
        }

        /// <summary>true, solange der Vollbild-Schutz für dieses Zielfenster gilt.</summary>
        public static bool Geschuetzt(IntPtr ziel)
        {
            if (Program.AmSchirm || !SchutzAn) return false;
            if (Vollbild() == null) return false;
            return ziel == IntPtr.Zero || GetAncestor(ziel, 2) != GetAncestor(GetForegroundWindow(), 2);
        }

        /// <summary>
        /// Verbietet anderen Programmen für den Moment, sich selbst nach vorn zu holen (an), bzw. erlaubt es wieder (aus).
        /// Wechselt der Nutzer selbst das Fenster (Klick, Alt+Tab), hebt Windows die Sperre von allein auf.
        /// </summary>
        public static void FokusSperre(bool an)
        {
            try { LockSetForegroundWindow(an ? 1u : 2u); } catch { }
        }
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);

        /// <summary>Merkt sich den Stand von Maustasten, Alt und Windows-Taste, damit später erkennbar ist, ob der Nutzer selbst das Fenster gewechselt hat.</summary>
        public static void KlickMerker()
        {
            foreach (int t in new[] { 1, 2, 4, 0x12, 0x5B, 0x5C }) GetAsyncKeyState(t);
        }

        static bool Gedrueckt(params int[] tasten)
        {
            bool ja = false;
            foreach (int t in tasten) if ((GetAsyncKeyState(t) & 0x8001) != 0) ja = true;      // alle abfragen, damit der Merker neu steht
            return ja;
        }

        /// <summary>
        /// true, wenn der Nutzer offenbar selbst zu diesem Fenster gewechselt hat: per Alt+Tab bzw. Windows-Taste,
        /// oder mit einem Mausklick auf das Fenster. Dann nimmt Geisterhand es ihm nicht wieder weg.
        /// </summary>
        static bool NutzerKlick(IntPtr fenster)
        {
            if (Gedrueckt(0x12, 0x5B, 0x5C)) return true;
            if (!Gedrueckt(1, 2, 4)) return false;
            POINT p;
            if (!GetCursorPos(out p)) return false;
            IntPtr unter = WindowFromPoint(p);
            return unter != IntPtr.Zero && GetAncestor(unter, 2) == GetAncestor(fenster, 2);
        }

        /// <summary>Beobachtet kurz, ob das Zielfenster dem Nutzer den Fokus nimmt, und gibt ihn dann sofort zurück.</summary>
        public static string FokusWache(IntPtr vorher, IntPtr ziel, int ms)
        {
            if (vorher == IntPtr.Zero || !IsWindow(vorher)) return null;
            uint zielPid = 0;
            if (ziel != IntPtr.Zero) GetWindowThreadProcessId(ziel, out zielPid);
            var bis = DateTime.UtcNow.AddMilliseconds(ms);
            while (true)
            {
                IntPtr fg = GetForegroundWindow();
                if (fg != IntPtr.Zero && fg != vorher)
                {
                    uint p;
                    GetWindowThreadProcessId(fg, out p);
                    if (fg != ziel && (zielPid == 0 || p != zielPid)) return null;      // der Nutzer hat selbst gewechselt
                    if (NutzerKlick(fg)) return null;                                    // der Nutzer hat das Zielfenster selbst angeklickt
                    return NachVorn(vorher)
                        ? "Hinweis: Das Zielfenster kam dabei nach vorn, der Fokus ist wieder beim Nutzer. Falls dadurch ein Menü zugeklappt ist: die Schritte mit folge in einem Zug ausführen."
                        : "Achtung: Das Zielfenster hat den Fokus genommen, und Windows hat das Zurückgeben abgelehnt.";
                }
                if (DateTime.UtcNow >= bis) return null;
                Thread.Sleep(25);
            }
        }

        /// <summary>Bild eines Fensters, auch wenn es verdeckt ist (nicht, wenn es minimiert ist).</summary>
        [DllImport("user32.dll", EntryPoint = "GetSystemMetrics")] static extern int Metrik(int n);

        /// <summary>Größe des Hauptbildschirms in Bildpunkten.</summary>
        public static Size Bildschirm() { return new Size(Math.Max(1, Metrik(0)), Math.Max(1, Metrik(1))); }

        /// <summary>Fotografiert ein Fenster in ein Bitmap (ohne echte Maus, ohne Fokus; funktioniert auch auf dem versteckten Bildschirm).</summary>
        public static Bitmap Aufnahme(IntPtr hwnd)
        {
            RECT r;
            GetWindowRect(hwnd, out r);
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            if (w <= 0 || h <= 0) throw new Exception("Das Fenster hat keine Fläche.");
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(bmp))
            {
                IntPtr dc = g.GetHdc();
                try { PrintWindow(hwnd, dc, 2); } finally { g.ReleaseHdc(dc); }
            }
            return bmp;
        }

        public static byte[] Bild(IntPtr hwnd, string bereich, int maxBreite, out string info)
        {
            if (IsIconic(hwnd)) throw new Exception("Das Fenster ist minimiert, davon gibt es kein Bild. Erst fensteraktion mit aktion=zeigen.");
            RECT r;
            GetWindowRect(hwnd, out r);
            int w = r.Right - r.Left, h = r.Bottom - r.Top;
            if (w <= 0 || h <= 0) throw new Exception("Das Fenster hat keine Fläche.");
            using (var bmp = Aufnahme(hwnd))
            {
                Bitmap aus = bmp;
                int ox = 0, oy = 0;
                if (!string.IsNullOrWhiteSpace(bereich))
                {
                    var t = bereich.Split(',');
                    if (t.Length != 4) throw new Exception("bereich braucht vier Zahlen: x,y,breite,höhe (in Fensterpunkten).");
                    int bx = int.Parse(t[0].Trim()), by = int.Parse(t[1].Trim()), bb = int.Parse(t[2].Trim()), bh = int.Parse(t[3].Trim());
                    bx = Math.Max(0, Math.Min(bx, w - 1)); by = Math.Max(0, Math.Min(by, h - 1));
                    bb = Math.Max(1, Math.Min(bb, w - bx)); bh = Math.Max(1, Math.Min(bh, h - by));
                    aus = bmp.Clone(new Rectangle(bx, by, bb, bh), bmp.PixelFormat);
                    ox = bx; oy = by;
                }
                double f = 1.0;
                if (maxBreite > 0 && aus.Width > maxBreite)
                {
                    f = (double)maxBreite / aus.Width;
                    var klein = new Bitmap(aus, new Size(maxBreite, Math.Max(1, (int)(aus.Height * f))));
                    if (!ReferenceEquals(aus, bmp)) aus.Dispose();
                    aus = klein;
                }
                using (var ms = new MemoryStream())
                {
                    aus.Save(ms, ImageFormat.Jpeg);
                    info = "Bild " + aus.Width + "x" + aus.Height + " vom Fenster \"" + Titel(hwnd) + "\"" +
                           (ox != 0 || oy != 0 ? ", Ausschnitt ab " + ox + "," + oy : "") +
                           (f < 0.999 ? ", verkleinert auf " + f.ToString("0.###", CultureInfo.InvariantCulture) + " (Fensterpunkt = Bildpunkt / " + f.ToString("0.###", CultureInfo.InvariantCulture) + ")" : ", Bildpunkt = Fensterpunkt");
                    if (!ReferenceEquals(aus, bmp)) aus.Dispose();
                    return ms.ToArray();
                }
            }
        }

        /// <summary>Klick als Fensternachricht an das Kindfenster unter dem Punkt. Bewegt die echte Maus nicht.</summary>
        public static string KlickPost(IntPtr top, POINT schirm, bool doppelt, bool rechts)
        {
            IntPtr ziel = top;
            for (int n = 0; n < 20; n++)
            {
                POINT p = schirm;
                ScreenToClient(ziel, ref p);
                IntPtr k = ChildWindowFromPointEx(ziel, p, 1 | 4);
                if (k == IntPtr.Zero || k == ziel) break;
                ziel = k;
            }
            // Vollbild-Schutz: Nur bei Browser-Fenstern ist nachgewiesen, dass ein Klick als Nachricht kein Fenster nach vorn holt.
            if (!IstChromium(ziel) && !IstChromium(top)) Schutz(top, "Ein Klick in dieses Fenster");
            POINT c = schirm;
            ScreenToClient(ziel, ref c);
            c = FuerProgramm(ziel, c);
            IntPtr l = (IntPtr)(((c.Y & 0xFFFF) << 16) | (c.X & 0xFFFF));
            uint runter = rechts ? 0x0204u : 0x0201u, hoch = rechts ? 0x0205u : 0x0202u;
            IntPtr taste = (IntPtr)(rechts ? 2 : 1);
            Program.Unterwegs = true;
            OhneZusatz(ziel, () =>
            {
            PostMessageW(ziel, 0x0200, IntPtr.Zero, l);
            PostMessageW(ziel, runter, taste, l);
            PostMessageW(ziel, hoch, IntPtr.Zero, l);
            if (doppelt)
            {
                PostMessageW(ziel, rechts ? 0x0206u : 0x0203u, taste, l);
                PostMessageW(ziel, hoch, IntPtr.Zero, l);
            }
            });
            return "Klick an Fensterteil \"" + Klasse(ziel) + "\" bei " + c.X + "," + c.Y;
        }

        static readonly Dictionary<string, int> Vk = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            { "enter", 0x0D }, { "eingabe", 0x0D }, { "tab", 0x09 }, { "esc", 0x1B }, { "escape", 0x1B },
            { "backspace", 0x08 }, { "rueck", 0x08 }, { "entf", 0x2E }, { "delete", 0x2E },
            { "pos1", 0x24 }, { "home", 0x24 }, { "ende", 0x23 }, { "end", 0x23 },
            { "links", 0x25 }, { "left", 0x25 }, { "hoch", 0x26 }, { "up", 0x26 },
            { "rechts", 0x27 }, { "right", 0x27 }, { "runter", 0x28 }, { "down", 0x28 },
            { "bildauf", 0x21 }, { "pageup", 0x21 }, { "bildab", 0x22 }, { "pagedown", 0x22 },
            { "leer", 0x20 }, { "space", 0x20 }
        };

        static int TasteVk(string name, bool auchZeichen)
        {
            int vk;
            if (Vk.TryGetValue(name, out vk)) return vk;
            int fn;
            if (name.Length >= 2 && (name[0] == 'f' || name[0] == 'F') && int.TryParse(name.Substring(1), out fn) && fn >= 1 && fn <= 12) return 0x6F + fn;
            if (auchZeichen && name.Length == 1 && char.IsLetterOrDigit(name[0]) && name[0] < 128) return char.ToUpperInvariant(name[0]);
            throw new Exception("Unbekannte Taste: " + name + ". Bekannt: " + string.Join(", ", Vk.Keys) + ", f1 bis f12" +
                                (auchZeichen ? ", in Tastenkürzeln auch Buchstaben und Ziffern." : ". Tastenkürzel: strg+s, alt+f4, strg+umschalt+t."));
        }

        [StructLayout(LayoutKind.Sequential)]
        struct GUITHREADINFO
        {
            public int cbSize;
            public uint flags;
            public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
            public RECT rcCaret;
        }
        [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
        [DllImport("user32.dll")] static extern bool IsChild(IntPtr eltern, IntPtr kind);

        /// <summary>Das Teilfenster, in dem ein echter Tastendruck in diesem Fenster landen würde. Lässt sich das nicht sagen: das Fenster selbst.</summary>
        public static IntPtr TastenZiel(IntPtr fenster)
        {
            try
            {
                uint pid;
                uint faden = GetWindowThreadProcessId(fenster, out pid);
                var g = new GUITHREADINFO();
                g.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
                if (faden != 0 && GetGUIThreadInfo(faden, ref g) && g.hwndFocus != IntPtr.Zero && g.hwndFocus != fenster && IsChild(fenster, g.hwndFocus))
                    return g.hwndFocus;
            }
            catch { }
            return fenster;
        }

        /// <summary>Läuft in diesem Fenster gerade ein klassisches Menü? Dann das Fenster, dem es gehört.</summary>
        public static IntPtr MenueBesitzer(IntPtr fenster)
        {
            uint pid;
            uint faden = GetWindowThreadProcessId(fenster, out pid);
            var g = new GUITHREADINFO();
            g.cbSize = Marshal.SizeOf(typeof(GUITHREADINFO));
            return faden != 0 && GetGUIThreadInfo(faden, ref g) ? g.hwndMenuOwner : IntPtr.Zero;
        }

        static bool Erweitert(int vk) { return vk == 0x2E || vk == 0x24 || vk == 0x23 || (vk >= 0x25 && vk <= 0x28) || vk == 0x21 || vk == 0x22; }

        public static void TastePost(IntPtr h, string name)
        {
            if (name.Length > 2 && name.IndexOf('+') > 0 && !name.EndsWith("+", StringComparison.Ordinal)) { KuerzelPost(h, name); return; }
            int vk = TasteVk(name, false);
            uint sc = MapVirtualKeyW((uint)vk, 0);
            long l = 1 | ((long)sc << 16) | (Erweitert(vk) ? 1L << 24 : 0);
            Program.Unterwegs = true;
            PostMessageW(h, 0x0100, (IntPtr)vk, (IntPtr)l);
            PostMessageW(h, 0x0101, (IntPtr)vk, (IntPtr)(l | (1L << 30) | (1L << 31)));
        }

        /// <summary>
        /// Tastenkürzel wie strg+s ohne echte Tastatur: Dem Zielprogramm wird für einen Augenblick vorgespielt, die Zusatztaste sei gedrückt,
        /// dann kommt die Taste als Fensternachricht. Das betrifft nur das Zielprogramm – deshalb nie das Fenster, in dem der Nutzer gerade selbst tippt.
        /// </summary>
        static void KuerzelPost(IntPtr h, string name)
        {
            var teile = name.Split('+');
            bool strg = false, alt = false, um = false;
            for (int i = 0; i < teile.Length - 1; i++)
            {
                switch (teile[i].Trim().ToLowerInvariant())
                {
                    case "strg": case "ctrl": case "steuerung": strg = true; break;
                    case "alt": alt = true; break;
                    case "umschalt": case "shift": um = true; break;
                    default: throw new Exception("Unbekannte Zusatztaste: " + teile[i] + ". Bekannt: strg, alt, umschalt.");
                }
            }
            Kuerzel(h, TasteVk(teile[teile.Length - 1].Trim(), true), strg, alt, um);
        }

        /// <summary>Eine Taste nach ihrer Windows-Nummer, mit oder ohne Zusatztasten.</summary>
        public static void TasteRoh(IntPtr h, int vk, bool strg, bool alt, bool um)
        {
            if (strg || alt || um || ZusatzHaengt(h)) { Kuerzel(h, vk, strg, alt, um); return; }
            uint sc = MapVirtualKeyW((uint)vk, 0);
            long l = 1 | ((long)sc << 16) | (Erweitert(vk) ? 1L << 24 : 0);
            PostMessageW(h, 0x0100, (IntPtr)vk, (IntPtr)l);
            PostMessageW(h, 0x0101, (IntPtr)vk, (IntPtr)(l | (1L << 30) | (1L << 31)));
        }

        static readonly int[] Zusatz = { 0x10, 0xA0, 0xA1, 0x11, 0xA2, 0xA3, 0x12, 0xA4, 0xA5, 0x5B, 0x5C };

        /// <summary>
        /// Hält das Programm auf dem versteckten Bildschirm Umschalt, Strg oder Alt für gedrückt, obwohl das nur vom Nutzer nebenan kommt
        /// (etwa Umschalt im Spiel)? Sonst würde aus Esc ein Umschalt+Esc.
        /// </summary>
        static bool ZusatzHaengt(IntPtr h)
        {
            if (!Program.AmSchirm) return false;
            uint pid;
            uint ziel = GetWindowThreadProcessId(h, out pid), ich = GetCurrentThreadId();
            if (ziel == 0 || ziel == ich) return false;
            var z = new byte[256];
            GetKeyboardState(z);
            if (!AttachThreadInput(ich, ziel, true)) return false;
            try { GetKeyboardState(z); foreach (int t in Zusatz) if ((z[t] & 0x80) != 0) return true; return false; }
            finally { AttachThreadInput(ich, ziel, false); }
        }

        /// <summary>
        /// Führt etwas aus, während das Zielprogramm Umschalt, Strg und Alt für losgelassen hält. Sonst wird aus einem Klick ein Umschalt-Klick
        /// (neues Fenster, Bereich markiert), nur weil der Nutzer im Spiel nebenan gerade rennt. Das Programm, in dem der Nutzer selbst arbeitet, bleibt unberührt.
        /// </summary>
        static void OhneZusatz(IntPtr h, Action tun)
        {
            uint pid, p2;
            uint ziel = GetWindowThreadProcessId(h, out pid), ich = GetCurrentThreadId();
            bool dran = false;
            if (ziel != 0 && ziel != ich)
            {
                IntPtr fg = Program.AmSchirm ? IntPtr.Zero : GetForegroundWindow();
                if (fg == IntPtr.Zero || (GetWindowThreadProcessId(fg, out p2) != ziel && p2 != pid))
                {
                    GetKeyboardState(new byte[256]);
                    dran = AttachThreadInput(ich, ziel, true);
                }
            }
            if (!dran) { tun(); return; }
            try
            {
                Loslassen();
                tun();
                for (int i = 0; i < 4; i++)              // das Programm holt den Klick ab, solange die Tasten als losgelassen gelten
                {
                    Thread.Sleep(12);
                    Loslassen();
                    IntPtr r;
                    SendeNachricht(h, 0, IntPtr.Zero, IntPtr.Zero, 2, 300, out r);
                }
            }
            finally { AttachThreadInput(ich, ziel, false); }
        }

        static void Loslassen()
        {
            var z = new byte[256];
            GetKeyboardState(z);
            bool um = false;
            foreach (int t in Zusatz) if ((z[t] & 0x80) != 0) { z[t] &= 0x7F; um = true; }
            if (um) SetKeyboardState(z);
        }

        static void Kuerzel(IntPtr h, int vk, bool strg, bool alt, bool um)
        {
            uint pid;
            uint ziel = GetWindowThreadProcessId(h, out pid), ich = GetCurrentThreadId();
            if (ziel == 0) throw new Exception("Das Fenster gibt es nicht mehr.");
            if (!Program.AmSchirm)
            {
                IntPtr fg = GetForegroundWindow();
                uint p2;
                if (fg != IntPtr.Zero && (GetWindowThreadProcessId(fg, out p2) == ziel || p2 == pid))      // gleiches Programm zählt auch: seine Fenster teilen sich oft die Tastatur
                    throw new Exception("Tastenkürzel mit Strg, Alt oder Umschalt schicke ich nicht an das Programm, in dem der Nutzer gerade selbst arbeitet: " +
                                        "Das würde seine eigene Tastatur stören. Auf dem versteckten Bildschirm und bei Fenstern im Hintergrund geht es.");
            }
            var vorher = new byte[256];
            GetKeyboardState(vorher);                   // legt nebenbei die Nachrichtenschlange dieses Threads an, ohne die das Verbinden scheitert
            bool dran = ziel != ich && AttachThreadInput(ich, ziel, true);
            if (ziel != ich && !dran) throw new Exception("Das Programm lässt keine Tastenkürzel zu (Zugriff auf seinen Tastaturzustand abgelehnt). Läuft es als Administrator?");
            try
            {
                GetKeyboardState(vorher);
                if (Program.AmSchirm) foreach (int t in Zusatz) vorher[t] &= 0x7F;      // was der Nutzer nebenan drückt, gehört nicht hierher
                var neu = (byte[])vorher.Clone();
                if (strg) { neu[0x11] |= 0x80; neu[0xA2] |= 0x80; }
                if (alt) { neu[0x12] |= 0x80; neu[0xA4] |= 0x80; }
                if (um) { neu[0x10] |= 0x80; neu[0xA0] |= 0x80; }
                SetKeyboardState(neu);
                uint sc = MapVirtualKeyW((uint)vk, 0);
                long l = 1 | ((long)sc << 16) | (Erweitert(vk) ? 1L << 24 : 0) | (alt ? 1L << 29 : 0);
                bool sys = alt && !strg;                // Alt-Kürzel kommen als Systemtaste an
                Program.Unterwegs = true;
                PostMessageW(h, sys ? 0x0104u : 0x0100u, (IntPtr)vk, (IntPtr)l);
                // Das Programm muss die Taste abholen, solange die Zusatztaste noch als gedrückt gilt.
                for (int i = 0; i < 4; i++)
                {
                    System.Threading.Thread.Sleep(20);
                    IntPtr r;
                    SendeNachricht(h, 0, IntPtr.Zero, IntPtr.Zero, 2, 300, out r);
                }
                PostMessageW(h, sys ? 0x0105u : 0x0101u, (IntPtr)vk, (IntPtr)(l | (1L << 30) | (1L << 31)));
                System.Threading.Thread.Sleep(30);
            }
            finally
            {
                SetKeyboardState(vorher);
                if (dran) AttachThreadInput(ich, ziel, false);
            }
        }

        public static void ZeichenPost(IntPtr h, char c)
        {
            Program.Unterwegs = true;
            if (IstChromium(h))
            {
                // Webseiten erwarten vor jedem Zeichen einen Tastendruck, sonst hält manche Seite die zuletzt gedrückte Taste (etwa Enter) für wiederholt.
                // VK_PACKET ist der Tastendruck für ein beliebiges Zeichen. Als Nachricht macht Windows daraus kein Zeichen, deshalb kommt es eigens hinterher.
                PostMessageW(h, 0x0100, (IntPtr)0xE7, (IntPtr)1);
                PostMessageW(h, 0x0102, (IntPtr)c, (IntPtr)1);
                PostMessageW(h, 0x0101, (IntPtr)0xE7, unchecked((IntPtr)(int)0xC0000001));
                return;
            }
            PostMessageW(h, 0x0102, (IntPtr)c, (IntPtr)1);
        }

        /// <summary>Nur das Geisterhand-Fenster oder die Vollbild-Ansicht dieser exe, nichts anderes.</summary>
        static bool EigeneAnsicht(string pfad, string argumente)
        {
            string a = (argumente ?? "").Trim();
            if (a != "" && a != "vollbild") return false;
            try { return string.Equals(System.IO.Path.GetFullPath(pfad), Environment.ProcessPath, StringComparison.OrdinalIgnoreCase); } catch { return false; }
        }

        /// <summary>Programm oder Datei öffnen, ohne das neue Fenster in den Vordergrund zu holen.</summary>
        public static string Starten(string pfad, string argumente, string ordner, bool vorn)
        {
            if (string.IsNullOrWhiteSpace(pfad)) throw new Exception("Es fehlt die Angabe pfad.");
            if (EigeneAnsicht(pfad, argumente))
            {
                // Das eigene Fenster geht so auf, dass es keinen Fokus nimmt. Deshalb darf es auch auf, während der Nutzer spielt.
                var s = new ProcessStartInfo { FileName = Environment.ProcessPath, Arguments = (argumente ?? "").Trim(), UseShellExecute = false };
                s.Environment["GEISTERHAND_LEISE"] = "1";
                using (var p = Process.Start(s)) return "Geisterhand gestartet (PID " + p.Id + "), ohne dem Nutzer den Fokus zu nehmen.";
            }
            Sperre.PruefeStart(pfad, argumente);
            Schutz(IntPtr.Zero, "Ein Programm oder eine Datei zu öffnen");
            if (!Program.AmSchirm && Monitore.Gewaehlt() != null) EigenesFenster(ref pfad, ref argumente);
            string meldung = null;
            Exception fehler = null;
            var t = new Thread(() =>
            {
                try
                {
                    IntPtr vorher = GetForegroundWindow();
                    var bekannt = new HashSet<IntPtr>(Liste().Select(f => f.H));
                    string konsole;
                    if (Konsole.Ist(pfad, ordner, out konsole))
                    {
                        int kp = Schirm.StarteKonsole(konsole, argumente, ordner);
                        meldung = "Gestartet (PID " + kp + ")" + (Monitore.Gewaehlt() != null ? ", das Textfenster liegt auf dem Bildschirm, den der Nutzer dafür festgelegt hat." : ", das Textfenster liegt minimiert in der Taskleiste.") +
                                  " Für Hintergrundarbeit besser schirm aktion=start benutzen.";
                        Thread.Sleep(500);
                        if (!vorn && vorher != IntPtr.Zero && GetForegroundWindow() != vorher && !NutzerKlick(GetForegroundWindow())) NachVorn(vorher);
                        return;
                    }
                    var i = new SHELLEXECUTEINFO();
                    i.cbSize = Marshal.SizeOf(typeof(SHELLEXECUTEINFO));
                    i.fMask = 0x40 | 0x400;      // Prozess-Handle zurückgeben, keine Fehlerfenster
                    i.lpVerb = "open";
                    i.lpFile = pfad;
                    i.lpParameters = argumente;
                    i.lpDirectory = ordner;
                    i.nShow = 4;                 // SW_SHOWNOACTIVATE
                    if (!ShellExecuteExW(ref i))
                        throw new Exception("Start fehlgeschlagen (Windows-Fehler " + Marshal.GetLastWin32Error() + ").");
                    uint pid = 0;
                    if (i.hProcess != IntPtr.Zero) { pid = GetProcessId(i.hProcess); CloseHandle(i.hProcess); }
                    meldung = "Gestartet" + (pid != 0 ? " (PID " + pid + ")" : "") + ". Mit warten auf das Fenster warten.";

                    // Manche Programme drängeln sich trotz allem nach vorn – mit einem neuen Fenster oder, wie Browser,
                    // mit ihrem schon offenen. Dann bekommt der Nutzer sein Fenster sofort zurück.
                    var platz = Program.AmSchirm ? null : Monitore.Gewaehlt();
                    var verlegt = new HashSet<IntPtr>();
                    if ((!vorn && vorher != IntPtr.Zero) || platz != null)
                    {
                        var bis = DateTime.UtcNow.AddMilliseconds(platz != null ? 5000 : 3000);
                        DateTime? neuSeit = null;
                        bool zurueck = false;
                        while (DateTime.UtcNow < bis)
                        {
                            IntPtr fg = GetForegroundWindow();
                            // Neue Fenster dieses Programms gehören auf den Bildschirm, den der Nutzer festgelegt hat.
                            if (platz != null)
                                foreach (var f in Liste())
                                    if (!bekannt.Contains(f.H) && !verlegt.Contains(f.H) && GehoertZu(f, pid, pfad))
                                    {
                                        verlegt.Add(f.H);
                                        neuSeit = DateTime.UtcNow;
                                        if (Verlege(f.H, platz)) meldung += " Fenster 0x" + f.H.ToInt64().ToString("X") + " liegt auf dem Bildschirm, den der Nutzer dafür festgelegt hat.";
                                    }
                            if (!vorn && vorher != IntPtr.Zero && fg != IntPtr.Zero && fg != vorher)
                            {
                                if (NutzerKlick(fg)) break;                       // der Nutzer hat selbst gewechselt
                                bool ok = NachVorn(vorher);
                                if (!bekannt.Contains(fg)) SetWindowPos(fg, vorher, 0, 0, 0, 0, 1 | 2 | 0x10);
                                if (!zurueck)
                                    meldung += ok ? " Das Programm hatte sich nach vorn gedrängelt, der Fokus ist zurückgegeben."
                                                  : " Achtung: Das Programm hat den Fokus genommen und ich konnte ihn nicht zurückgeben.";
                                zurueck = true;
                                bis = DateTime.UtcNow.AddMilliseconds(500);      // kurz weiter aufpassen, manche drängeln zweimal
                                continue;
                            }
                            if (neuSeit == null && Liste().Any(f => !bekannt.Contains(f.H))) neuSeit = DateTime.UtcNow;
                            if (!zurueck && neuSeit != null && (DateTime.UtcNow - neuSeit.Value).TotalMilliseconds > 900) break;
                            Thread.Sleep(30);
                        }
                    }
                }
                catch (Exception ex) { fehler = ex; }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join();
            if (fehler != null) throw fehler;
            return meldung;
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] static extern int AssocQueryStringW(uint flags, int art, string was, string verb, StringBuilder aus, ref uint laenge);

        /// <summary>
        /// Webseiten im Browser des Nutzers als eigenes Fenster öffnen statt als Tab in einem Fenster, das er gerade benutzt.
        /// Nur ein eigenes Fenster lässt sich auf den Bildschirm legen, der Geisterhand gehört.
        /// </summary>
        static void EigenesFenster(ref string pfad, ref string argumente)
        {
            string p = pfad.Trim();
            Uri u;
            if (!string.IsNullOrEmpty(argumente) || !Uri.TryCreate(p, UriKind.Absolute, out u) || (u.Scheme != "http" && u.Scheme != "https")) return;
            var sb = new StringBuilder(1024);
            uint n = 1024;
            if (AssocQueryStringW(0, 2, u.Scheme, "open", sb, ref n) != 0 || !System.IO.File.Exists(sb.ToString())) return;
            string name = System.IO.Path.GetFileNameWithoutExtension(sb.ToString()).ToLowerInvariant();
            string neu = name == "msedge" || name == "chrome" || name == "brave" || name == "vivaldi" ? "--new-window" : name == "firefox" ? "-new-window" : null;
            if (neu == null) return;
            pfad = sb.ToString();
            argumente = neu + " \"" + u.AbsoluteUri.Replace("\"", "%22") + "\"";
        }

        static bool GehoertZu(Fenster f, uint pid, string pfad)
        {
            if (f.Klasse == "#32768" || f.Prozess == "geisterhand") return false;
            if (pid != 0 && f.Pid == pid) return true;
            try { return string.Equals(f.Prozess, System.IO.Path.GetFileNameWithoutExtension(pfad.Trim('"')), StringComparison.OrdinalIgnoreCase); } catch { return false; }
        }

        [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);

        /// <summary>Legt ein Fenster mittig auf diesen Bildschirm, ohne ihm den Fokus zu geben. false, wenn es schon dort liegt oder sich nicht verlegen lässt.</summary>
        static bool Verlege(IntPtr h, System.Windows.Forms.Screen wohin)
        {
            if (IsIconic(h)) return false;
            if (System.Windows.Forms.Screen.FromHandle(h).DeviceName == wohin.DeviceName) return false;
            if (IsZoomed(h)) ShowWindow(h, 4);
            RECT r;
            if (!GetWindowRect(h, out r) || r.Right - r.Left < 60 || r.Bottom - r.Top < 40) return false;
            var p = Monitore.Platz(wohin, r.Right - r.Left, r.Bottom - r.Top);
            bool ok = SetWindowPos(h, IntPtr.Zero, p.X, p.Y, p.Width, p.Height, 4 | 0x10);
            // Auf einem Bildschirm mit anderer Vergrößerung ändert Windows die Größe noch einmal: einmal nachsetzen.
            SetWindowPos(h, IntPtr.Zero, p.X, p.Y, p.Width, p.Height, 4 | 0x10);
            return ok;
        }

        public static string Aktion(IntPtr h, string aktion, int x, int y, int b, int hoehe)
        {
            const uint NOSIZE = 1, NOMOVE = 2, NOZORDER = 4, NOACTIVATE = 0x10;
            switch ((aktion ?? "").ToLowerInvariant())
            {
                case "zeigen": ShowWindow(h, 4); return "Fenster wird gezeigt, ohne es nach vorn zu holen.";
                case "minimieren": ShowWindow(h, 7); return "Fenster minimiert.";
                case "schliessen": case "schließen": PostMessageW(h, 0x0010, IntPtr.Zero, IntPtr.Zero); return "Schließen angefordert.";
                case "vorn":
                    if (Program.AmSchirm)
                    {
                        // Auf dem versteckten Bildschirm gibt es keinen Eingabe-Vordergrund: das Fenster wird obenauf gelegt.
                        if (IsIconic(h)) ShowWindow(h, 4);
                        SetWindowPos(h, (IntPtr)(-1), 0, 0, 0, 0, NOSIZE | NOMOVE | NOACTIVATE);      // kurz „immer oben“ …
                        SetWindowPos(h, (IntPtr)(-2), 0, 0, 0, 0, NOSIZE | NOMOVE | NOACTIVATE);      // … und wieder normal: so liegt es über allen anderen
                        return "Fenster liegt jetzt obenauf.";
                    }
                    Schutz(h, "Ein Fenster nach vorn zu holen");
                    return NachVorn(h) ? "Fenster ist jetzt vorn." : "Windows hat das Nach-vorn-Holen abgelehnt.";
                case "hinten": SetWindowPos(h, (IntPtr)1, 0, 0, 0, 0, NOSIZE | NOMOVE | NOACTIVATE); return "Fenster nach hinten gelegt.";
                case "verschieben": SetWindowPos(h, IntPtr.Zero, x, y, 0, 0, NOSIZE | NOZORDER | NOACTIVATE); return "Fenster verschoben nach " + x + "," + y + ".";
                case "groesse": case "größe": SetWindowPos(h, IntPtr.Zero, 0, 0, b, hoehe, NOMOVE | NOZORDER | NOACTIVATE); return "Fenstergröße gesetzt auf " + b + "x" + hoehe + ".";
                default: throw new Exception("Unbekannte aktion. Möglich: zeigen, minimieren, schliessen, vorn, hinten, verschieben, groesse.");
            }
        }
    }
}
