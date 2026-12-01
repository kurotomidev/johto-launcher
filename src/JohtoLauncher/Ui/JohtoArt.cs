using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace JohtoLauncher.Ui
{
    /// <summary>
    /// Ilustraciones propias dibujadas con GDI+ al estilo de la estampa japonesa (ukiyo-e):
    /// sol bermellón, nubes de pan de oro (suyari-gasumi), montañas a la tinta, torii, hojas de arce,
    /// ondas seigaiha, sellos hanko y la pincelada del botón «Jugar». Sin imágenes externas.
    /// </summary>
    internal static class JohtoArt
    {
        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            rad = Math.Max(0.5f, Math.Min(rad, Math.Min(r.Width, r.Height) / 2));
            float d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void Fill(Graphics g, Color c, RectangleF r, float rad)
        {
            using (var p = Round(r, rad)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        public static void Stroke(Graphics g, Color c, RectangleF r, float rad, float w = 1)
        {
            using (var p = Round(r, rad)) using (var pen = new Pen(c, w)) g.DrawPath(pen, p);
        }

        public static void Quality(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        }

        // ---------------- Motivos ----------------

        public static void Leaf(Graphics g, float cx, float cy, float size, float angle, Color c)
        {
            var pts = new PointF[20];
            for (int i = 0; i < 20; i++)
            {
                double a = Math.PI * 2 * i / 20 - Math.PI / 2;
                float r = i % 4 == 0 ? size : (i % 4 == 2 ? size * 0.42f : size * 0.68f);
                if (i == 10) r = size * 0.25f;
                pts[i] = new PointF((float)(Math.Cos(a) * r), (float)(Math.Sin(a) * r));
            }
            var st = g.Save();
            g.TranslateTransform(cx, cy);
            g.RotateTransform(angle);
            using (var b = new SolidBrush(c)) g.FillPolygon(b, pts);
            using (var pen = new Pen(c, Math.Max(1, size / 8))) g.DrawLine(pen, 0, size * 0.2f, 0, size * 1.1f);
            g.Restore(st);
        }

        public static void Leaves(Graphics g, int seed, RectangleF area, int n, float min, float max, Color[] colors)
        {
            var rnd = new Random(seed);
            for (int i = 0; i < n; i++)
                Leaf(g, area.X + (float)rnd.NextDouble() * area.Width, area.Y + (float)rnd.NextDouble() * area.Height,
                     min + (float)rnd.NextDouble() * (max - min), rnd.Next(360), colors[rnd.Next(colors.Length)]);
        }

        public static void Torii(Graphics g, float x, float baseY, float w, Color c)
        {
            float h = w * 0.95f;
            using (var b = new SolidBrush(c))
            {
                float pw = w * 0.085f;
                g.FillRectangle(b, x + w * 0.16f, baseY - h * 0.88f, pw, h * 0.88f);
                g.FillRectangle(b, x + w * 0.84f - pw, baseY - h * 0.88f, pw, h * 0.88f);
                g.FillRectangle(b, x + w * 0.06f, baseY - h * 0.70f, w * 0.88f, h * 0.06f);
                using (var top = new GraphicsPath())
                {
                    top.AddBezier(x - w * 0.05f, baseY - h * 0.97f, x + w * 0.3f, baseY - h * 0.88f, x + w * 0.7f, baseY - h * 0.88f, x + w * 1.05f, baseY - h * 0.97f);
                    top.AddLine(x + w * 1.05f, baseY - h * 0.97f, x + w * 0.98f, baseY - h * 0.86f);
                    top.AddBezier(x + w * 0.98f, baseY - h * 0.86f, x + w * 0.7f, baseY - h * 0.80f, x + w * 0.3f, baseY - h * 0.80f, x + w * 0.02f, baseY - h * 0.86f);
                    top.CloseFigure();
                    g.FillPath(b, top);
                }
                g.FillRectangle(b, x + w * 0.47f, baseY - h * 0.84f, w * 0.06f, h * 0.15f);
            }
        }

        /// <summary>Nube de pan de oro alargada con extremos escalonados (suyari-gasumi).</summary>
        public static void GoldCloud(Graphics g, float x, float y, float w, float h, int alpha)
        {
            using (var path = new GraphicsPath { FillMode = FillMode.Winding })
            {
                path.AddPath(Round(new RectangleF(x, y, w, h), h / 2), false);
                path.AddPath(Round(new RectangleF(x + w * 0.12f, y - h * 0.55f, w * 0.46f, h * 0.9f), h * 0.45f), false);
                path.AddPath(Round(new RectangleF(x + w * 0.5f, y + h * 0.55f, w * 0.42f, h * 0.85f), h * 0.42f), false);
                var r = path.GetBounds();
                using (var b = new LinearGradientBrush(r, Color.FromArgb(alpha, 236, 198, 104), Color.FromArgb(alpha, 186, 134, 42), LinearGradientMode.Vertical))
                    g.FillPath(b, path);
                using (var pen = new Pen(Color.FromArgb(Math.Min(255, alpha), 150, 104, 30), Math.Max(1f, h / 18)))
                    g.DrawPath(pen, path);
                // Pan de oro: motas brillantes.
                var st = g.Save();
                g.SetClip(path);
                var rnd = new Random((int)(x * 7 + y * 13));
                using (var fleck = new SolidBrush(Color.FromArgb(alpha / 2, 255, 236, 170)))
                    for (int i = 0; i < (int)(w / 6); i++)
                    {
                        float s = 1 + (float)rnd.NextDouble() * h / 10;
                        g.FillRectangle(fleck, r.X + (float)rnd.NextDouble() * r.Width, r.Y + (float)rnd.NextDouble() * r.Height, s, s);
                    }
                g.Restore(st);
            }
        }

        /// <summary>Cordillera a la tinta: cumbres oscuras que se desvanecen en la niebla.</summary>
        public static void InkMountains(Graphics g, float w, float baseY, float height, int seed, Color ink, float mistBottom)
        {
            var rnd = new Random(seed);
            var pts = new List<PointF> { new PointF(-10, mistBottom) };
            float x = -10;
            while (x < w + 10)
            {
                float peakW = height * (1.2f + (float)rnd.NextDouble() * 1.6f);
                float peakH = height * (0.45f + (float)rnd.NextDouble() * 0.55f);
                pts.Add(new PointF(x, baseY - height * 0.15f));
                pts.Add(new PointF(x + peakW * 0.42f, baseY - peakH));
                pts.Add(new PointF(x + peakW * 0.55f, baseY - peakH * 0.96f));
                x += peakW;
            }
            pts.Add(new PointF(w + 10, baseY - height * 0.15f));
            pts.Add(new PointF(w + 10, mistBottom));
            using (var path = new GraphicsPath())
            {
                path.AddCurve(pts.GetRange(1, pts.Count - 2).ToArray(), 0.35f);
                path.AddLine(w + 10, mistBottom, -10, mistBottom);
                path.CloseFigure();
                var top = baseY - height;
                using (var b = new LinearGradientBrush(new RectangleF(0, top - 1, w, mistBottom - top + 2), ink, Color.FromArgb(0, ink), LinearGradientMode.Vertical))
                {
                    var blend = new Blend { Factors = new[] { 0f, 0.15f, 1f }, Positions = new[] { 0f, 0.55f, 1f } };
                    b.Blend = blend;
                    g.FillPath(b, path);
                }
            }
        }

        /// <summary>Patrón de ondas seigaiha.</summary>
        public static void Seigaiha(Graphics g, RectangleF area, float radius, Color a, Color b, Color line)
        {
            var st = g.Save();
            g.SetClip(area);
            int row = 0;
            using (var ba = new SolidBrush(a)) using (var bb = new SolidBrush(b)) using (var pen = new Pen(line, Math.Max(1f, radius / 22)))
                for (float y = area.Bottom + radius; y > area.Top - radius * 2; y -= radius * 0.5f, row++)
                    for (float x = area.Left + (row % 2 == 0 ? 0 : radius) - radius; x < area.Right + radius * 2; x += radius * 2)
                        for (int k = 4; k >= 1; k--)
                        {
                            float rr = radius * k / 4f;
                            g.FillPie(k % 2 == 0 ? ba : bb, x - rr, y - rr, rr * 2, rr * 2, 180, 180);
                            g.DrawArc(pen, x - rr, y - rr, rr * 2, rr * 2, 180, 180);
                        }
            g.Restore(st);
        }

        /// <summary>Fibras de papel washi muy suaves.</summary>
        public static void WashiTexture(Graphics g, RectangleF area, int seed, int alpha)
        {
            var rnd = new Random(seed);
            int n = (int)(area.Width * area.Height / 900);
            using (var light = new Pen(Color.FromArgb(alpha, 255, 240, 210), 1))
            using (var dark = new Pen(Color.FromArgb(alpha, 0, 0, 0), 1))
                for (int i = 0; i < n; i++)
                {
                    float x0 = area.X + (float)rnd.NextDouble() * area.Width, y0 = area.Y + (float)rnd.NextDouble() * area.Height;
                    g.DrawLine(rnd.Next(2) == 0 ? light : dark, x0, y0, x0 + rnd.Next(-14, 14), y0 + rnd.Next(-3, 4));
                }
        }

        // ---------------- Escenas ----------------

        /// <summary>Fondo de la página de inicio: atardecer con sol bermellón, nubes de oro, montañas a la tinta y torii.</summary>
        public static void HomeScene(Graphics g, int w, int h)
        {
            Quality(g);
            float s = Theme.S;
            var sky = new RectangleF(0, 0, w, h);
            using (var b = new LinearGradientBrush(sky, Color.Black, Color.Black, LinearGradientMode.Vertical))
            {
                b.InterpolationColors = new ColorBlend
                {
                    Colors = new[] { Color.FromArgb(38, 12, 20), Color.FromArgb(92, 26, 30), Color.FromArgb(150, 58, 34), Color.FromArgb(40, 14, 14), Theme.Sumi },
                    Positions = new[] { 0f, 0.28f, 0.5f, 0.72f, 1f }
                };
                g.FillRectangle(b, sky);
            }
            WashiTexture(g, sky, 5, 10);

            float sunX = w * 0.76f, sunY = h * 0.30f, sunR = Math.Min(w, h) * 0.17f;
            for (int i = 7; i >= 1; i--)
            {
                float rr = sunR + i * 12 * s;
                using (var b = new SolidBrush(Color.FromArgb(14, 255, 140, 80))) g.FillEllipse(b, sunX - rr, sunY - rr, rr * 2, rr * 2);
            }
            using (var b = new LinearGradientBrush(new RectangleF(sunX - sunR, sunY - sunR, sunR * 2, sunR * 2), Color.FromArgb(236, 92, 52), Color.FromArgb(196, 44, 36), LinearGradientMode.Vertical))
                g.FillEllipse(b, sunX - sunR, sunY - sunR, sunR * 2, sunR * 2);
            using (var pen = new Pen(Color.FromArgb(120, 240, 200, 120), 1.5f * s))
                g.DrawEllipse(pen, sunX - sunR - 6 * s, sunY - sunR - 6 * s, (sunR + 6 * s) * 2, (sunR + 6 * s) * 2);

            GoldCloud(g, w * 0.60f, h * 0.10f, w * 0.22f, 16 * s, 150);
            InkMountains(g, w, h * 0.50f, h * 0.20f, 3, Color.FromArgb(150, 70, 22, 30), h * 0.75f);
            GoldCloud(g, w * 0.74f, h * 0.38f, w * 0.30f, 18 * s, 190);
            InkMountains(g, w, h * 0.58f, h * 0.16f, 8, Color.FromArgb(220, 34, 10, 14), h * 0.85f);
            Torii(g, w * 0.83f, h * 0.60f, 92 * s, Color.FromArgb(235, 22, 8, 10));
            InkMountains(g, w, h * 0.66f, h * 0.08f, 21, Color.FromArgb(255, 20, 8, 10), h);
            GoldCloud(g, w * 0.62f, h * 0.47f, w * 0.16f, 12 * s, 130);

            Leaves(g, 11, new RectangleF(w * 0.60f, 6 * s, w * 0.38f, h * 0.55f), 14, 4 * s, 9 * s,
                   new[] { Color.FromArgb(200, 222, 82, 46), Color.FromArgb(180, 236, 160, 60), Color.FromArgb(200, 176, 40, 34) });

            // Fundido a tinta en la mitad izquierda y abajo para que el texto se lea bien.
            using (var b = new LinearGradientBrush(new RectangleF(0, 0, w * 0.62f, h), Color.FromArgb(150, 16, 6, 8), Color.FromArgb(0, 16, 6, 8), LinearGradientMode.Horizontal))
                g.FillRectangle(b, 0, 0, w * 0.62f - 1, h);
            using (var b = new LinearGradientBrush(new RectangleF(0, h * 0.6f, w, h * 0.4f + 1), Color.FromArgb(0, Theme.Sumi), Theme.Sumi, LinearGradientMode.Vertical))
                g.FillRectangle(b, 0, h * 0.6f + 1, w, h * 0.4f);
        }

        /// <summary>Fondo sobrio de las demás páginas: tinta, olas seigaiha muy tenues y unas hojas.</summary>
        public static void PlainScene(Graphics g, int w, int h, int seed)
        {
            Quality(g);
            using (var b = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(44, 16, 20), Theme.Sumi, 75f)) g.FillRectangle(b, 0, 0, w, h);
            WashiTexture(g, new RectangleF(0, 0, w, h), seed, 8);
            float r = 34 * Theme.S;
            Seigaiha(g, new RectangleF(0, h - r * 3.2f, w, r * 3.2f), r, Color.FromArgb(10, 255, 220, 200), Color.FromArgb(4, 255, 220, 200), Color.FromArgb(18, 212, 165, 55));
            using (var b = new LinearGradientBrush(new RectangleF(0, h - r * 3.3f, w, r * 1.6f), Theme.Sumi, Color.FromArgb(0, Theme.Sumi), LinearGradientMode.Vertical))
                g.FillRectangle(b, 0, h - r * 3.3f, w, r * 1.6f);
            Leaves(g, seed, new RectangleF(w * 0.55f, 0, w * 0.45f, h * 0.5f), 6, 4 * Theme.S, 8 * Theme.S,
                   new[] { Color.FromArgb(70, 222, 82, 46), Color.FromArgb(60, 236, 160, 60) });
        }

        public static void Sidebar(Graphics g, int w, int h)
        {
            Quality(g);
            using (var b = new SolidBrush(Theme.SumiDeep)) g.FillRectangle(b, 0, 0, w, h);
            float r = 16 * Theme.S;
            Seigaiha(g, new RectangleF(0, 0, w, h), r, Color.FromArgb(8, 212, 165, 55), Color.FromArgb(3, 212, 165, 55), Color.FromArgb(14, 212, 165, 55));
            using (var b = new LinearGradientBrush(new Rectangle(0, 0, w, h), Color.FromArgb(0, Theme.SumiDeep), Color.FromArgb(200, Theme.SumiDeep), LinearGradientMode.Horizontal))
                g.FillRectangle(b, 0, 0, w, h);
            using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, w - 1, 0, w - 1, h);
        }

        // ---------------- Sellos y pincelada ----------------

        private static readonly Color[] SealColors =
        {
            Color.FromArgb(190, 48, 36), Color.FromArgb(52, 72, 120), Color.FromArgb(86, 118, 52),
            Color.FromArgb(150, 104, 30), Color.FromArgb(110, 40, 86), Color.FromArgb(160, 36, 64)
        };

        public static Color SealColor(string name)
        {
            int h = 17;
            foreach (var ch in name ?? "") h = h * 31 + ch;
            return SealColors[(h & 0x7fffffff) % SealColors.Length];
        }

        /// <summary>Sello hanko: cuadrado de tinta roja con borde gastado y la inicial.</summary>
        public static void Seal(Graphics g, RectangleF r, string name, Font font, Color? color = null)
        {
            var c = color ?? SealColor(name);
            Fill(g, c, r, r.Width * 0.18f);
            using (var pen = new Pen(Color.FromArgb(150, Theme.Washi), Math.Max(1f, r.Width / 22)))
            {
                var inner = RectangleF.Inflate(r, -r.Width * 0.1f, -r.Height * 0.1f);
                using (var p = Round(inner, r.Width * 0.12f)) g.DrawPath(pen, p);
            }
            var initial = string.IsNullOrEmpty(name) ? "?" : name.Substring(0, 1).ToUpperInvariant();
            using (var b = new SolidBrush(Theme.Washi))
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                g.DrawString(initial, font, b, new RectangleF(r.X, r.Y + r.Height * 0.03f, r.Width, r.Height), sf);
            // Desgaste de la tinta.
            var rnd = new Random((name ?? "").Length * 97 + 3);
            using (var b = new SolidBrush(Color.FromArgb(70, 0, 0, 0)))
                for (int i = 0; i < 6; i++)
                    g.FillEllipse(b, r.X + (float)rnd.NextDouble() * r.Width, r.Y + (float)rnd.NextDouble() * r.Height, r.Width / 14, r.Width / 14);
        }

        /// <summary>
        /// Trazo de pincel de caligrafía: cabeza redondeada donde se apoya el pincel, cuerpo ligeramente arqueado
        /// y cola que se abre en cerdas secas (kasure). Se rellena con un degradado de varios colores y motas de oro.
        /// </summary>
        public static GraphicsPath BrushPath(RectangleF r, int seed)
        {
            var rnd = new Random(seed);
            var path = new GraphicsPath { FillMode = FillMode.Winding };
            // Cuerpo macizo: la cabeza redonda donde apoya el pincel y el centro cargado de tinta.
            float k0 = r.Height * 0.06f;
            path.AddEllipse(r.X + k0, r.Y + r.Height * 0.06f, r.Height * 0.95f, r.Height * 0.86f);
            var core = new List<PointF>();
            for (float cx = r.X + r.Height * 0.45f; cx <= r.X + r.Width * 0.74f; cx += r.Width / 60f)
            {
                float kk = (cx - r.X) / r.Width;
                float arch0 = -(float)Math.Sin(Math.PI * kk) * r.Height * 0.07f + kk * r.Height * 0.04f;
                core.Add(new PointF(cx, r.Y + r.Height * 0.12f + arch0));
            }
            for (int i = core.Count - 1; i >= 0; i--)
            {
                float kk = (core[i].X - r.X) / r.Width;
                float arch0 = -(float)Math.Sin(Math.PI * kk) * r.Height * 0.07f + kk * r.Height * 0.04f;
                core.Add(new PointF(core[i].X, r.Y + r.Height * 0.88f + arch0));
            }
            path.AddPolygon(core.ToArray());
            int bristles = 40;
            float bh = r.Height / bristles;
            float step = Math.Max(3f, r.Width / 90f);
            for (int i = 0; i < bristles; i++)
            {
                float t = (i + 0.5f) / bristles, u = 2 * t - 1;
                float head = (float)(1 - Math.Sqrt(Math.Max(0, 1 - u * u))) * r.Height * 0.42f;
                float startX = r.X + r.Height * 0.2f + head * 0.6f + (float)rnd.NextDouble() * r.Height * 0.03f;
                float endX = r.Right - u * u * r.Width * 0.16f - (float)rnd.NextDouble() * r.Width * 0.05f;
                bool dry = rnd.NextDouble() < 0.3 && Math.Abs(u) > 0.2;
                float gapStart = dry ? endX - r.Width * (0.06f + (float)rnd.NextDouble() * 0.14f) : float.MaxValue;
                float gapLen = r.Width * (0.01f + (float)rnd.NextDouble() * 0.03f);
                float phase = (float)rnd.NextDouble() * 6;
                var top = new List<PointF>();
                var bottom = new List<PointF>();
                Action flush = () =>
                {
                    if (top.Count > 1)
                    {
                        var poly = new List<PointF>(top);
                        bottom.Reverse();
                        poly.AddRange(bottom);
                        path.AddPolygon(poly.ToArray());
                    }
                    top.Clear(); bottom.Clear();
                };
                for (float x = startX; x <= endX; x += step)
                {
                    if (x > gapStart && x < gapStart + gapLen) { flush(); continue; }
                    float k = (x - r.X) / r.Width;
                    float arch = -(float)Math.Sin(Math.PI * k) * r.Height * 0.07f + k * r.Height * 0.04f;
                    float tail = Math.Max(0f, (x - (endX - r.Width * 0.18f)) / (r.Width * 0.18f));
                    float thick = bh * (1.9f - 1.3f * tail);
                    float y = r.Y + t * r.Height + arch + (float)Math.Sin(x / (r.Height * 0.9f) + phase) * bh * 0.35f;
                    y += u * tail * r.Height * 0.05f;
                    top.Add(new PointF(x, y - thick / 2));
                    bottom.Add(new PointF(x, y + thick / 2));
                }
                flush();
            }
            return path;
        }

        public static void PaintBrushStroke(Graphics g, RectangleF r, int seed, float brightness, bool enabled)
        {
            using (var path = BrushPath(r, seed))
            {
                // Sombra de tinta bajo el trazo.
                var st = g.Save();
                g.TranslateTransform(Theme.F(2), Theme.F(4));
                using (var sh = new SolidBrush(Color.FromArgb(enabled ? 90 : 50, 0, 0, 0))) g.FillPath(sh, path);
                g.Restore(st);

                Color[] colors = enabled
                    ? new[] { Color.FromArgb(240, 164, 58), Color.FromArgb(222, 74, 44), Color.FromArgb(178, 30, 60), Color.FromArgb(96, 30, 78) }
                    : new[] { Color.FromArgb(120, 100, 90), Color.FromArgb(104, 80, 74), Color.FromArgb(88, 64, 64), Color.FromArgb(66, 50, 56) };
                using (var b = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y, r.Width + 2, r.Height), Color.Black, Color.Black, LinearGradientMode.Horizontal))
                {
                    b.InterpolationColors = new ColorBlend { Colors = colors, Positions = new[] { 0f, 0.3f, 0.68f, 1f } };
                    g.FillPath(b, path);
                }
                // Volumen: brillo arriba, tinta más densa abajo.
                using (var b = new LinearGradientBrush(new RectangleF(r.X, r.Y - r.Height * 0.2f, r.Width, r.Height * 1.4f), Color.FromArgb(70, 255, 236, 200), Color.FromArgb(90, 20, 0, 10), LinearGradientMode.Vertical))
                {
                    b.Blend = new Blend { Factors = new[] { 0f, 0.5f, 1f }, Positions = new[] { 0f, 0.45f, 1f } };
                    g.FillPath(b, path);
                }
                if (brightness != 0)
                    using (var b = new SolidBrush(brightness > 0 ? Color.FromArgb((int)(brightness * 255), 255, 230, 190) : Color.FromArgb((int)(-brightness * 255), 0, 0, 0)))
                        g.FillPath(b, path);

                if (enabled)
                {
                    st = g.Save();
                    g.SetClip(path);
                    var rnd = new Random(seed * 3 + 1);
                    using (var gold = new SolidBrush(Color.FromArgb(150, 255, 214, 120)))
                        for (int i = 0; i < 46; i++)
                        {
                            float x = r.X + (float)rnd.NextDouble() * r.Width, y = r.Y + (float)rnd.NextDouble() * r.Height;
                            float sz = Theme.F(1f + (float)rnd.NextDouble() * 2.6f);
                            g.FillPolygon(gold, new[] { new PointF(x, y), new PointF(x + sz, y + sz * 0.3f), new PointF(x + sz * 0.7f, y + sz), new PointF(x - sz * 0.2f, y + sz * 0.6f) });
                        }
                    g.Restore(st);
                }
            }
        }

        /// <summary>Tipografía del texto del botón «Jugar» (familia, estilo, tamaño en puntos y espaciado entre letras en em).</summary>
        public static string PlayFamily = "Yu Gothic UI";
        public static FontStyle PlayStyle = FontStyle.Bold;
        public static float PlayPoints = 26f, PlayTracking = 0.16f;
        public static string PlaySubFamily = "Yu Gothic UI Semibold";

        /// <summary>
        /// Escribe «JUGAR» y el subtítulo centrados ópticamente sobre la pincelada: se mide la tinta real de las letras
        /// (no la caja de la fuente) para que el margen de arriba y el de abajo sean iguales.
        /// </summary>
        public static void PaintPlayLabel(Graphics g, RectangleF r, string text, string subtitle, bool enabled)
        {
            var label = (text ?? "").ToUpperInvariant();
            float areaX = r.X + r.Height * 0.25f, areaW = r.Width * 0.84f - r.Height * 0.25f;
            float cx = areaX + areaW / 2;
            float k = (cx - r.X) / r.Width;
            float cy = r.Y + r.Height * 0.5f - (float)Math.Sin(Math.PI * k) * r.Height * 0.07f + k * r.Height * 0.04f;

            using (var fam = SafeFamily(PlayFamily))
            using (var subFam = SafeFamily(PlaySubFamily))
            using (var title = new GraphicsPath())
            using (var sub = new GraphicsPath())
            {
                float em = PlayPoints * 96f / 72f * Theme.S, x = 0, tracking = em * PlayTracking;
                foreach (var ch in label)
                {
                    using (var cp = new GraphicsPath())
                    {
                        cp.AddString(ch.ToString(), fam, (int)PlayStyle, em, PointF.Empty, StringFormat.GenericTypographic);
                        var b = cp.GetBounds();
                        if (b.Width <= 0) { x += em * 0.3f; continue; }
                        using (var m = new Matrix()) { m.Translate(x - b.X, 0); cp.Transform(m); }
                        title.AddPath(cp, false);
                        x += b.Width + tracking;
                    }
                }
                var tb = title.GetBounds();
                bool hasSub = !string.IsNullOrEmpty(subtitle);
                RectangleF sb = RectangleF.Empty;
                if (hasSub)
                {
                    sub.AddString(subtitle, subFam, (int)FontStyle.Regular, 8.75f * 96f / 72f * Theme.S, PointF.Empty, StringFormat.GenericTypographic);
                    sb = sub.GetBounds();
                }
                float gap = hasSub ? tb.Height * 0.32f : 0;
                float block = tb.Height + (hasSub ? gap + sb.Height : 0);
                float top = cy - block / 2;
                using (var m = new Matrix()) { m.Translate(cx - tb.Width / 2 - tb.X, top - tb.Y); title.Transform(m); }
                var color = enabled ? Theme.Washi : Color.FromArgb(190, 175, 160);
                var st = g.Save();
                g.TranslateTransform(Theme.F(1.5f), Theme.F(2));
                using (var shadow = new SolidBrush(Color.FromArgb(120, 40, 0, 10))) g.FillPath(shadow, title);
                g.Restore(st);
                using (var b = new SolidBrush(color)) g.FillPath(b, title);
                if (hasSub)
                {
                    using (var m = new Matrix()) { m.Translate(cx - sb.Width / 2 - sb.X, top + tb.Height + gap - sb.Y); sub.Transform(m); }
                    using (var b = new SolidBrush(enabled ? Color.FromArgb(240, 255, 226, 196) : color)) g.FillPath(b, sub);
                }
            }
        }

        /// <summary>Sello rojo con el kanji 遊 («jugar») apoyado en la cabeza de la pincelada.</summary>
        public static void PaintPlaySeal(Graphics g, RectangleF r, bool enabled)
        {
            float size = r.Height * 0.44f;
            float cy = r.Y + r.Height * 0.5f - (float)Math.Sin(Math.PI * 0.05) * r.Height * 0.07f;
            var box = new RectangleF(r.X + r.Height * 0.1f, cy - size / 2, size, size);
            var st = g.Save();
            g.TranslateTransform(box.X + size / 2, box.Y + size / 2);
            g.RotateTransform(-4);
            g.TranslateTransform(-(box.X + size / 2), -(box.Y + size / 2));
            using (var sh = new SolidBrush(Color.FromArgb(90, 0, 0, 0))) using (var p = Round(new RectangleF(box.X + Theme.F(2), box.Y + Theme.F(3), size, size), size * 0.18f)) g.FillPath(sh, p);
            using (var f = new Font(SafeFamily("Yu Gothic UI"), size * 0.52f, FontStyle.Bold, GraphicsUnit.Pixel))
                Seal(g, box, "遊", f, enabled ? Color.FromArgb(200, 40, 34) : Color.FromArgb(110, 80, 74));
            g.Restore(st);
        }

        private static FontFamily SafeFamily(string name)
        {
            try { return new FontFamily(name); } catch (ArgumentException) { return new FontFamily("Segoe UI"); }
        }

        // ---------------- Iconos de trazo fino ----------------

        public static void Icon(Graphics g, string kind, float cx, float cy, float size, Color c)
        {
            float k = size / 20f;
            using (var p = new Pen(c, Math.Max(1.2f, 1.6f * k)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                switch (kind)
                {
                    case "home":
                        g.DrawLines(p, new[] { new PointF(cx - 9 * k, cy - 1 * k), new PointF(cx, cy - 9 * k), new PointF(cx + 9 * k, cy - 1 * k) });
                        g.DrawRectangle(p, cx - 6 * k, cy - 2 * k, 12 * k, 10 * k);
                        break;
                    case "mods":
                        g.DrawPolygon(p, new[] { new PointF(cx, cy - 8 * k), new PointF(cx + 9 * k, cy - 3 * k), new PointF(cx, cy + 2 * k), new PointF(cx - 9 * k, cy - 3 * k) });
                        g.DrawLines(p, new[] { new PointF(cx - 9 * k, cy + 2 * k), new PointF(cx, cy + 7 * k), new PointF(cx + 9 * k, cy + 2 * k) });
                        break;
                    case "term":
                        g.DrawRectangle(p, cx - 9 * k, cy - 7 * k, 18 * k, 14 * k);
                        g.DrawLines(p, new[] { new PointF(cx - 5 * k, cy - 3 * k), new PointF(cx - 2 * k, cy), new PointF(cx - 5 * k, cy + 3 * k) });
                        g.DrawLine(p, cx, cy + 3 * k, cx + 4 * k, cy + 3 * k);
                        break;
                    case "folder":
                        g.DrawLines(p, new[] { new PointF(cx - 9 * k, cy + 7 * k), new PointF(cx - 9 * k, cy - 6 * k), new PointF(cx - 3 * k, cy - 6 * k), new PointF(cx - 1 * k, cy - 3 * k), new PointF(cx + 9 * k, cy - 3 * k), new PointF(cx + 9 * k, cy + 7 * k), new PointF(cx - 9 * k, cy + 7 * k) });
                        break;
                    case "gear":
                        g.DrawEllipse(p, cx - 4 * k, cy - 4 * k, 8 * k, 8 * k);
                        for (int i = 0; i < 8; i++)
                        {
                            double a = i * Math.PI / 4;
                            g.DrawLine(p, cx + (float)Math.Cos(a) * 7 * k, cy + (float)Math.Sin(a) * 7 * k, cx + (float)Math.Cos(a) * 10 * k, cy + (float)Math.Sin(a) * 10 * k);
                        }
                        break;
                    case "copy":
                        g.DrawRectangle(p, cx - 6 * k, cy - 3 * k, 10 * k, 10 * k);
                        g.DrawLines(p, new[] { new PointF(cx - 3 * k, cy - 6 * k), new PointF(cx + 7 * k, cy - 6 * k), new PointF(cx + 7 * k, cy + 4 * k) });
                        break;
                    case "refresh":
                        g.DrawArc(p, cx - 7 * k, cy - 7 * k, 14 * k, 14 * k, -60, 300);
                        g.DrawLines(p, new[] { new PointF(cx + 2 * k, cy - 9 * k), new PointF(cx + 5 * k, cy - 6 * k), new PointF(cx + 1 * k, cy - 4 * k) });
                        break;
                }
            }
        }
    }
}
