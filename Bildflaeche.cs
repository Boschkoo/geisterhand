// Eine Bildfläche im Arbeitsspeicher, die GDI direkt bemalt und deren Punkte ohne Umweg lesbar sind (DIB-Section, 32 Bit, oberste Zeile zuerst).
// Wird wiederverwendet statt je Bild neu angelegt: Ein Bild in Bildschirmgröße sind rund 8 MB.
using System;
using System.Runtime.InteropServices;

namespace Geisterhand
{
    sealed class Bildflaeche : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct BITMAPINFO
        {
            public int biSize, biWidth, biHeight;
            public short biPlanes, biBitCount;
            public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant, farbe;
        }

        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFO bi, uint art, out IntPtr punkte, IntPtr datei, uint ab);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] public static extern bool GdiFlush();
        [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr ziel, int x, int y, int b, int h, IntPtr von, int vx, int vy, uint art);
        [DllImport("msvcrt.dll", CallingConvention = CallingConvention.Cdecl)] static extern int memcmp(IntPtr a, IntPtr b, UIntPtr n);

        public const uint SRCCOPY = 0x00CC0020;

        public readonly int Breite, Hoehe;
        public IntPtr Dc { get; private set; }
        public IntPtr Punkte { get; private set; }
        IntPtr bild, vorher;

        public int Zeile { get { return Breite * 4; } }

        public Bildflaeche(int breite, int hoehe)
        {
            Breite = breite; Hoehe = hoehe;
            Dc = CreateCompatibleDC(IntPtr.Zero);
            if (Dc == IntPtr.Zero) throw new Exception("Keine Bildfläche bekommen.");
            var bi = new BITMAPINFO { biSize = 40, biWidth = breite, biHeight = -hoehe, biPlanes = 1, biBitCount = 32 };      // negativ = oberste Zeile zuerst
            IntPtr p;
            bild = CreateDIBSection(Dc, ref bi, 0, out p, IntPtr.Zero, 0);
            if (bild == IntPtr.Zero) { DeleteDC(Dc); Dc = IntPtr.Zero; throw new Exception("Keine Bildfläche bekommen (" + breite + " x " + hoehe + ")."); }
            Punkte = p;
            vorher = SelectObject(Dc, bild);
        }

        /// <summary>Welche Zeilen unterscheiden sich? anzahl 0 = beide Bilder sind gleich. Beide müssen gleich groß sein.</summary>
        public static void Unterschied(Bildflaeche a, Bildflaeche b, out int ab, out int anzahl)
        {
            int z = a.Zeile, unten = a.Hoehe - 1;
            var n = (UIntPtr)(uint)z;
            ab = 0; anzahl = 0;
            while (ab <= unten && memcmp(a.Punkte + ab * z, b.Punkte + ab * z, n) == 0) ab++;
            if (ab > unten) { ab = 0; return; }
            while (unten > ab && memcmp(a.Punkte + unten * z, b.Punkte + unten * z, n) == 0) unten--;
            anzahl = unten - ab + 1;
        }

        public void Dispose()
        {
            if (Dc == IntPtr.Zero) return;
            SelectObject(Dc, vorher);
            DeleteObject(bild);
            DeleteDC(Dc);
            Dc = Punkte = bild = IntPtr.Zero;
        }
    }
}
