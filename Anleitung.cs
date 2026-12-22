// Die Anleitung für die KI steht nur an einer Stelle: skills/geisterhand/SKILL.md. Der Teil zwischen den Marken geht als Kurzfassung
// an jede verbundene KI, die ganze Datei ist der Skill für Claude Code.
using System;
using System.IO;
using System.Text;

namespace Geisterhand
{
    static class Anleitung
    {
        static string kurz;

        public static string Kurz
        {
            get
            {
                if (kurz != null) return kurz;
                try
                {
                    using (var s = typeof(Anleitung).Assembly.GetManifestResourceStream("SKILL.md"))
                    using (var r = new StreamReader(s, Encoding.UTF8))
                    {
                        string t = r.ReadToEnd().Replace("\r\n", "\n");
                        const string A = "<!-- short -->", E = "<!-- /short -->";
                        int a = t.IndexOf(A, StringComparison.Ordinal), e = t.IndexOf(E, StringComparison.Ordinal);
                        kurz = a >= 0 && e > a ? t.Substring(a + A.Length, e - a - A.Length).Trim() : t;
                    }
                }
                catch { kurz = ""; }
                return kurz;
            }
        }
    }
}
