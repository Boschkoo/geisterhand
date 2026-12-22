// Programme mit schwarzem Textfenster (cmd, PowerShell, dotnet, git …). Windows 11 gibt so ein Fenster sonst an das Windows-Terminal weiter,
// und das geht immer auf dem echten Desktop auf – auch wenn das Programm auf dem versteckten Bildschirm gestartet wurde, mitten über einem Spiel.
// Über conhost gestartet bleibt das Fenster dort, wo es hingehört.
using System;
using System.IO;

namespace Geisterhand
{
    static class Konsole
    {
        public static string Conhost { get { return Path.Combine(Environment.SystemDirectory, "conhost.exe"); } }

        /// <summary>Voller Pfad eines Programms, wie Windows es finden würde (Ordner, System, PATH), oder null.</summary>
        static string Suche(string pfad, string ordner)
        {
            pfad = Environment.ExpandEnvironmentVariables(pfad.Trim().Trim('"'));
            var endungen = Path.HasExtension(pfad) ? new[] { "" } : new[] { ".exe", ".cmd", ".bat", ".com" };
            if (Path.IsPathRooted(pfad)) { foreach (var e in endungen) if (File.Exists(pfad + e)) return pfad + e; return null; }
            var orte = ((ordner ?? "") + ";" + Environment.SystemDirectory + ";" + Environment.GetEnvironmentVariable("PATH")).Split(';');
            foreach (var o in orte)
            {
                if (o.Trim().Length == 0) continue;
                foreach (var e in endungen) { try { string v = Path.Combine(o.Trim().Trim('"'), pfad + e); if (File.Exists(v)) return v; } catch { } }
            }
            return null;
        }

        /// <summary>true, wenn das Programm ein Textfenster aufmacht. voll ist dann sein voller Pfad.</summary>
        public static bool Ist(string pfad, string ordner, out string voll)
        {
            voll = null;
            try
            {
                if (string.IsNullOrWhiteSpace(pfad) || pfad.Contains("://")) return false;
                voll = Suche(pfad, ordner);
                if (voll == null || Path.GetFileName(voll).Equals("conhost.exe", StringComparison.OrdinalIgnoreCase)) return false;
                string e = Path.GetExtension(voll).ToLowerInvariant();
                if (e == ".cmd" || e == ".bat") return true;
                if (e != ".exe" && e != ".com") return false;
                using (var f = new FileStream(voll, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new BinaryReader(f))
                {
                    if (r.ReadUInt16() != 0x5A4D) return false;
                    f.Position = 0x3C;
                    int pe = r.ReadInt32();
                    f.Position = pe;
                    if (r.ReadUInt32() != 0x4550) return false;
                    f.Position = pe + 24 + 68;                  // Subsystem im PE-Kopf: 3 = Textfenster
                    return r.ReadUInt16() == 3;
                }
            }
            catch { return false; }
        }
    }
}
