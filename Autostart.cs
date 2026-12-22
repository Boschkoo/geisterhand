// „Mit Windows starten“: ein Eintrag im Autostart des angemeldeten Nutzers, ab Werk aus. Admin-Rechte braucht das nicht.
// Der Start läuft über „geisterhand.exe autostart“: Das Fenster legt sich nur in die Taskleiste und nimmt niemandem den Fokus.
using System;
using System.IO;
using Microsoft.Win32;

namespace Geisterhand
{
    static class Autostart
    {
        const string Zweig = @"Software\Microsoft\Windows\CurrentVersion\Run";
        /// <summary>Hier merkt sich Windows, was der Nutzer im Task-Manager unter „Autostart“ abgeschaltet hat.</summary>
        const string Freigabe = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
        const string Name = "Geisterhand";

        static string Befehl { get { return "\"" + Environment.ProcessPath + "\" autostart"; } }

        static string Eintrag()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(Zweig)) return k == null ? null : k.GetValue(Name) as string;
        }

        /// <summary>Startet Geisterhand wirklich mit Windows? Im Task-Manager abgeschaltet zählt als aus.</summary>
        public static bool An
        {
            get
            {
                try
                {
                    if (string.IsNullOrEmpty(Eintrag())) return false;
                    using (var k = Registry.CurrentUser.OpenSubKey(Freigabe))
                    {
                        var b = k == null ? null : k.GetValue(Name) as byte[];
                        return b == null || b.Length == 0 || (b[0] & 1) == 0;      // ungerade = abgeschaltet
                    }
                }
                catch { return false; }
            }
        }

        /// <summary>Nur auf Knopfdruck des Nutzers. Wirft, wenn Windows den Eintrag nicht zulässt.</summary>
        public static void Setze(bool an)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(Zweig))
                if (an) k.SetValue(Name, Befehl); else k.DeleteValue(Name, false);
            using (var k = Registry.CurrentUser.OpenSubKey(Freigabe, true))
                if (k != null) k.DeleteValue(Name, false);
        }

        /// <summary>Wurde geisterhand.exe verschoben, zeigt der Eintrag ins Leere: dann auf die jetzige Stelle umschreiben. Ohne Eintrag passiert nichts.</summary>
        public static void Nachziehen()
        {
            try
            {
                string e = Eintrag();
                if (string.IsNullOrEmpty(e) || e == Befehl) return;
                var t = e.Split('"');
                if (t.Length > 1 && File.Exists(t[1])) return;      // dort liegt noch eine: die hat der Nutzer so gewollt
                using (var k = Registry.CurrentUser.OpenSubKey(Zweig, true)) if (k != null) k.SetValue(Name, Befehl);
            }
            catch { }
        }
    }
}
