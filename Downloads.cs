// Downloads für die KI: Ist die Datei fertig, und wo liegt sie? Geisterhand lädt selbst nichts herunter, es sieht nur im Ordner nach.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Geisterhand
{
    static class Downloads
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint f, IntPtr token, out IntPtr pfad);

        public static string Ordner()
        {
            IntPtr p = IntPtr.Zero;
            try { if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out p) == 0) return Marshal.PtrToStringUni(p); }
            catch { }
            finally { if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p); }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }

        static readonly string[] Halbfertig = { ".crdownload", ".part", ".partial", ".download", ".opdownload" };
        static bool IstHalb(FileInfo f) { return Halbfertig.Contains(f.Extension, StringComparer.OrdinalIgnoreCase); }
        static DateTime Zeit(FileInfo f) { return f.CreationTimeUtc > f.LastWriteTimeUtc ? f.CreationTimeUtc : f.LastWriteTimeUtc; }

        static List<FileInfo> Dateien(string ordner)
        {
            if (!Directory.Exists(ordner)) throw new Exception("Der Ordner " + ordner + " wurde nicht gefunden.");
            return new DirectoryInfo(ordner).GetFiles().Where(f => (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0).OrderByDescending(Zeit).ToList();
        }

        static string Groesse(long b)
        {
            return b < 1024 ? b + " Byte" : b < 1048576 ? (b / 1024.0).ToString("0.#") + " KB" : b < 1073741824 ? (b / 1048576.0).ToString("0.#") + " MB" : (b / 1073741824.0).ToString("0.##") + " GB";
        }

        static string Zeile(FileInfo f) { return (IstHalb(f) ? "[läuft] " : "[fertig] ") + f.FullName + "  " + Groesse(f.Length) + "  " + f.LastWriteTime.ToString("dd.MM.yyyy HH:mm:ss"); }

        static bool Frei(FileInfo f)
        {
            try { using (new FileStream(f.FullName, FileMode.Open, FileAccess.Read, FileShare.Read)) return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        public static string Liste(string ordner, int anzahl)
        {
            var l = Dateien(ordner).Take(Math.Max(1, Math.Min(anzahl, 50))).ToList();
            return l.Count == 0 ? "Im Ordner " + ordner + " liegt nichts." : "Die neuesten Dateien in " + ordner + ":\n" + string.Join("\n", l.Select(Zeile));
        }

        /// <summary>Wartet auf eine Datei, die seit „seit“ Sekunden neu ist und fertig geladen wurde.</summary>
        public static string Warte(string ordner, string name, int seit, int sekunden)
        {
            DateTime ab = DateTime.UtcNow.AddSeconds(-Math.Max(0, seit)), ende = DateTime.UtcNow.AddSeconds(Math.Max(1, Math.Min(sekunden, 300)));
            while (true)
            {
                Program.StoppPruefen();
                var neu = Dateien(ordner).Where(f => Zeit(f) >= ab).ToList();
                var halb = neu.Where(IstHalb).ToList();
                var fertig = neu.Where(f => !IstHalb(f) && !f.Extension.Equals(".tmp", StringComparison.OrdinalIgnoreCase) &&
                                            (string.IsNullOrEmpty(name) || f.Name.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                // Chromium legt die fertige Datei erst leer an und füllt sie über die .crdownload-Datei: solange eine läuft, zählt eine leere Datei nicht.
                var gut = fertig.Where(f => (f.Length > 0 || halb.Count == 0) && Frei(f)).ToList();
                if (gut.Count > 0)
                {
                    long vorher = gut[0].Length;
                    Thread.Sleep(400);
                    var f = new FileInfo(gut[0].FullName);
                    if (f.Exists && f.Length == vorher) return "Fertig heruntergeladen:\n" + string.Join("\n", gut.Take(5).Select(Zeile)) + (halb.Count > 0 ? "\nEs läuft noch ein weiterer Download." : "");
                }
                if (DateTime.UtcNow >= ende)
                {
                    if (halb.Count > 0) throw new Exception("Der Download läuft noch: " + halb[0].Name + ", bisher " + Groesse(halb[0].Length) + ".");
                    throw new Exception("Kein Download angekommen. In den letzten " + (seit + sekunden) + " Sekunden kam keine neue Datei in " + ordner + ".");
                }
                Thread.Sleep(300);
            }
        }
    }
}
