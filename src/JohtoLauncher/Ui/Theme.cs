using System;
using System.Drawing;
using System.Runtime.InteropServices;

namespace JohtoLauncher.Ui
{
    /// <summary>Colores, fuentes y escala de pantalla del launcher (inspiración: arte tradicional japonés).</summary>
    internal static class Theme
    {
        [DllImport("user32.dll")] private static extern bool SetProcessDPIAware();

        /// <summary>Factor de escala de la pantalla (1 = 96 ppp, 1,25 = 125 %, 1,5 = 150 %).</summary>
        public static float S { get; private set; } = 1f;

        /// <summary>Activa la escala nítida de Windows. Debe llamarse antes de crear la primera ventana.</summary>
        public static void InitDpi()
        {
            try { SetProcessDPIAware(); } catch (Exception) { }
            try { using (var g = Graphics.FromHwnd(IntPtr.Zero)) S = Math.Max(1f, g.DpiX / 96f); } catch (Exception) { S = 1f; }
        }

        public static int D(float v) => (int)Math.Round(v * S);
        public static float F(float v) => v * S;

        // Paleta: sumi (tinta), urushi (laca), shu (bermellón), beni (carmesí), kin (oro), washi (papel).
        public static readonly Color Sumi = Color.FromArgb(20, 10, 11);
        public static readonly Color SumiDeep = Color.FromArgb(14, 6, 7);
        public static readonly Color Lacquer = Color.FromArgb(30, 14, 15);
        public static readonly Color LacquerHi = Color.FromArgb(44, 20, 20);
        public static readonly Color Line = Color.FromArgb(62, 32, 30);
        public static readonly Color Shu = Color.FromArgb(217, 69, 43);
        public static readonly Color Beni = Color.FromArgb(176, 30, 60);
        public static readonly Color Plum = Color.FromArgb(92, 31, 74);
        public static readonly Color Urushi = Color.FromArgb(142, 28, 24);
        public static readonly Color Gold = Color.FromArgb(212, 165, 55);
        public static readonly Color GoldSoft = Color.FromArgb(232, 196, 120);
        public static readonly Color Washi = Color.FromArgb(245, 230, 200);
        public static readonly Color Muted = Color.FromArgb(184, 153, 134);
        public static readonly Color Faint = Color.FromArgb(122, 92, 80);
        public static readonly Color Matcha = Color.FromArgb(120, 200, 120);
        public static readonly Color Ai = Color.FromArgb(52, 72, 120);
        public static readonly Color Ok = Color.FromArgb(140, 214, 150);
        public static readonly Color Warn = Color.FromArgb(240, 180, 80);
        public static readonly Color Bad = Color.FromArgb(255, 120, 100);
        public static readonly Color Field = Color.FromArgb(18, 8, 9);

        public static Font Font(float pt, bool semibold = false, FontStyle style = FontStyle.Regular)
            => new Font(semibold ? "Yu Gothic UI Semibold" : "Yu Gothic UI", pt, style);

        /// <summary>Gótica japonesa fina para los títulos grandes.</summary>
        public static Font Light(float pt) => new Font("Yu Gothic UI Light", pt);

        public static readonly Font Body = Font(9.75f);
        public static readonly Font Small = Font(8.75f);
        public static readonly Font SmallSemi = Font(8.75f, true);
        public static readonly Font BodySemi = Font(9.75f, true);
        public static readonly Font Heading = Font(13f, true);
        public static readonly Font Title = Light(15f);
        public static readonly Font Welcome = Light(22f);
        public static readonly Font PageTitle = Light(21f);
        public static readonly Font ColumnTitle = Font(14f, true);
        // Las fuentes japonesas dibujan «\» como «¥»: los textos con rutas de Windows usan Segoe UI.
        public static readonly Font PathBody = new Font("Segoe UI", 9.75f);
        public static readonly Font PathSmall = new Font("Segoe UI", 8.75f);
        public static readonly Font Mono = new Font("Consolas", 9.25f);
    }
}
