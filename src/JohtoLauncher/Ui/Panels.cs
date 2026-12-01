using System;
using System.Drawing;
using System.Windows.Forms;
using JohtoLauncher.Core;

namespace JohtoLauncher.Ui
{
    /// <summary>Control sólo de dibujo (transparente sobre la ilustración).</summary>
    internal abstract class PaintedControl : Control
    {
        protected PaintedControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            SetStyle(ControlStyles.Selectable, false);
            BackColor = Color.Transparent;
            TabStop = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            JohtoArt.Quality(e.Graphics);
            Draw(e.Graphics);
        }

        protected abstract void Draw(Graphics g);
    }

    /// <summary>Sello con la marca del launcher: «J» con una hoja de arce dorada.</summary>
    internal sealed class LogoMark : PaintedControl
    {
        protected override void Draw(Graphics g)
        {
            var r = new RectangleF(Theme.F(2), Theme.F(2), Width - Theme.F(4), Height - Theme.F(4));
            using (var f = Theme.Font(15f, true)) JohtoArt.Seal(g, r, "J", f, Theme.Urushi);
            JohtoArt.Leaf(g, r.Right - Theme.F(7), r.Y + Theme.F(7), Theme.F(5), 20, Theme.Gold);
        }
    }

    /// <summary>Franja superior: marca, versión y jugadores en línea.</summary>
    internal sealed class TopBar : PaintedControl
    {
        public string Version { get; set; } = "";
        public int? Online { get; set; }

        protected override void Draw(Graphics g)
        {
            using (var b = new SolidBrush(Color.FromArgb(150, 10, 4, 5))) g.FillRectangle(b, ClientRectangle);
            using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            int x = Theme.D(18);
            var brand = "Johto · Cobblemon";
            TextRenderer.DrawText(g, brand, Theme.BodySemi, new Rectangle(x, 0, Width, Height), Theme.Washi, flags);
            x += TextRenderer.MeasureText(brand, Theme.BodySemi, Size.Empty, TextFormatFlags.NoPadding).Width + Theme.D(10);
            TextRenderer.DrawText(g, Version, Theme.Small, new Rectangle(x, 0, Width, Height), Theme.Faint, flags);
            x += TextRenderer.MeasureText(Version, Theme.Small, Size.Empty, TextFormatFlags.NoPadding).Width + Theme.D(18);
            var c = Online.HasValue ? Theme.Matcha : Theme.Faint;
            using (var b = new SolidBrush(Color.FromArgb(70, c))) g.FillEllipse(b, x - Theme.F(3), Height / 2f - Theme.F(7), Theme.F(14), Theme.F(14));
            using (var b = new SolidBrush(c)) g.FillEllipse(b, x + Theme.F(1), Height / 2f - Theme.F(3), Theme.F(6), Theme.F(6));
            x += Theme.D(16);
            TextRenderer.DrawText(g, Online.HasValue ? $"{Online} en línea" : "Servidor sin respuesta", Theme.SmallSemi, new Rectangle(x, 0, Width, Height), Online.HasValue ? Theme.Washi : Theme.Muted, flags);
        }
    }

    /// <summary>Cabecera de la columna derecha: «Servidor» y la píldora de estado.</summary>
    internal sealed class ServerHeader : PaintedControl
    {
        public ServerStatus Status { get; set; }
        public bool Checking { get; set; }

        protected override void Draw(Graphics g)
        {
            TextRenderer.DrawText(g, "Servidor", Theme.ColumnTitle, new Rectangle(0, 0, Width, Height), Theme.Washi, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            string text; Color fg, bg;
            if (Checking) { text = "Consultando…"; fg = Theme.Muted; bg = Theme.LacquerHi; }
            else if (Status?.Responded == true) { text = $"En línea · {Status.LatencyMs} ms"; fg = Theme.Ok; bg = Color.FromArgb(30, 74, 42); }
            else if (Status != null) { text = "Sin respuesta"; fg = Theme.Warn; bg = Color.FromArgb(74, 44, 20); }
            else return;
            var size = TextRenderer.MeasureText(text, Theme.SmallSemi, Size.Empty, TextFormatFlags.NoPadding);
            var r = new RectangleF(Width - size.Width - Theme.F(18), (Height - Theme.F(24)) / 2, size.Width + Theme.F(18), Theme.F(24));
            JohtoArt.Fill(g, bg, r, Theme.F(6));
            TextRenderer.DrawText(g, text, Theme.SmallSemi, Rectangle.Round(r), fg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    /// <summary>Tarjeta del servidor: sello, nombre, dirección, lema, jugadores y versión.</summary>
    internal sealed class ServerCard : Card
    {
        public ServerStatus Status { get; set; }
        public ServerPlayersInfo Players { get; set; }
        public string Address { get; set; } = "";
        /// <summary>Altura (en píxeles) donde empieza la línea de jugadores; la calcula la ventana al colocar controles.</summary>
        public int PlayersY { get; set; }
        public bool HasMotd => !string.IsNullOrEmpty(Players?.Motd);

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            var g = e.Graphics;
            float p = Theme.F(14);
            var logo = new RectangleF(p, p, Theme.F(44), Theme.F(44));
            JohtoArt.Fill(g, Theme.Urushi, logo, Theme.F(10));
            JohtoArt.Leaf(g, logo.X + logo.Width / 2, logo.Y + logo.Height / 2 - Theme.F(2), Theme.F(13), 0, Theme.Gold);
            TextRenderer.DrawText(g, "Johto", Theme.Heading, new Point((int)(logo.Right + Theme.F(12)), (int)(p - Theme.F(1))), Theme.Washi, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, Address, Theme.Small, new Rectangle((int)(logo.Right + Theme.F(12)), (int)(p + Theme.F(25)), Width - (int)(logo.Right + Theme.F(56)), Theme.D(20)), Theme.Muted, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);

            if (HasMotd)
            {
                var box = new RectangleF(p, Theme.F(70), Width - p * 2, Theme.F(36));
                JohtoArt.Fill(g, Theme.SumiDeep, box, Theme.F(7));
                TextRenderer.DrawText(g, Players.Motd, Theme.SmallSemi, Rectangle.Round(RectangleF.Inflate(box, -Theme.F(10), 0)), Theme.Gold,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
            }

            int y = PlayersY;
            bool ok = Status?.Responded == true;
            var count = ok ? Status.Online.ToString() : "–";
            var countSize = TextRenderer.MeasureText(count, Theme.Heading, Size.Empty, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, count, Theme.Heading, new Point((int)p, y), Theme.Washi, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, ok ? $"/{Status.Max} jugadores" : " jugadores", Theme.Small, new Point((int)p + countSize.Width, y + Theme.D(5)), Theme.Muted, TextFormatFlags.NoPadding);
            if (ok)
            {
                var ver = Status.Version ?? "";
                var vs = TextRenderer.MeasureText(ver, Theme.SmallSemi, Size.Empty, TextFormatFlags.NoPadding);
                var chip = new RectangleF(Width - p - Theme.F(36) - vs.Width - Theme.F(14), y + Theme.F(1), vs.Width + Theme.F(14), Theme.F(22));
                JohtoArt.Fill(g, Color.FromArgb(70, 142, 28, 24), chip, Theme.F(6));
                TextRenderer.DrawText(g, ver, Theme.SmallSemi, Rectangle.Round(chip), Theme.Gold, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            }
            var bar = new RectangleF(p, y + Theme.F(32), Width - p * 2, Theme.F(5));
            JohtoArt.Fill(g, Color.FromArgb(58, 26, 26), bar, bar.Height / 2);
            if (ok && Status.Max > 0 && Status.Online > 0)
                JohtoArt.Fill(g, Theme.Gold, new RectangleF(bar.X, bar.Y, Math.Max(bar.Height, bar.Width * Math.Min(1f, (float)Status.Online / Status.Max)), bar.Height), bar.Height / 2);
        }
    }

    /// <summary>Pie de la columna derecha con el sello del jugador.</summary>
    internal sealed class AccountFooter : Panel
    {
        public string PlayerName { get; set; }

        public AccountFooter()
        {
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.SumiDeep;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            var g = e.Graphics;
            JohtoArt.Quality(g);
            using (var pen = new Pen(Theme.Line)) { g.DrawLine(pen, 0, 0, Width, 0); g.DrawLine(pen, 0, 0, 0, Height); }
            var r = new RectangleF(Theme.F(16), Theme.F(14), Theme.F(38), Theme.F(38));
            using (var f = Theme.Font(13f, true))
                JohtoArt.Seal(g, r, string.IsNullOrEmpty(PlayerName) ? "?" : PlayerName, f, string.IsNullOrEmpty(PlayerName) ? Color.FromArgb(80, 60, 56) : (Color?)null);
        }
    }
}
