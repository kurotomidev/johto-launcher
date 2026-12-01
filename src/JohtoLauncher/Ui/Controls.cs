using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace JohtoLauncher.Ui
{
    internal enum Scene { Home, Plain, Sidebar, Column }

    /// <summary>Panel con fondo ilustrado. La ilustración se dibuja una vez por tamaño y se guarda.</summary>
    internal class ArtPanel : Panel
    {
        private readonly Scene _scene;
        private readonly int _seed;
        private Bitmap _cache;

        public ArtPanel(Scene scene, int seed = 1)
        {
            _scene = scene;
            _seed = seed;
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Theme.Sumi;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            _cache?.Dispose();
            _cache = null;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (Width <= 0 || Height <= 0) return;
            if (_cache == null)
            {
                _cache = new Bitmap(Width, Height);
                using (var g = Graphics.FromImage(_cache))
                {
                    switch (_scene)
                    {
                        case Scene.Home: JohtoArt.HomeScene(g, Width, Height); break;
                        case Scene.Plain: JohtoArt.PlainScene(g, Width, Height, _seed); break;
                        case Scene.Sidebar: JohtoArt.Sidebar(g, Width, Height); break;
                        default:
                            using (var b = new SolidBrush(Color.FromArgb(22, 10, 11))) g.FillRectangle(b, 0, 0, Width, Height);
                            using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, 0, 0, 0, Height);
                            break;
                    }
                }
            }
            e.Graphics.DrawImageUnscaled(_cache, 0, 0);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _cache?.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Tarjeta de laca oscura con filo dorado y título opcional.</summary>
    internal class Card : Panel
    {
        public string Title { get; set; }
        public Color Fill { get; set; } = Color.FromArgb(232, 30, 14, 15);
        public Color Border { get; set; } = Theme.Line;

        public Card()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            var g = e.Graphics;
            JohtoArt.Quality(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            JohtoArt.Fill(g, Fill, r, Theme.F(12));
            JohtoArt.Stroke(g, Border, r, Theme.F(12));
            if (!string.IsNullOrEmpty(Title))
            {
                using (var b = new SolidBrush(Theme.Gold)) g.FillRectangle(b, Theme.F(16), Theme.F(17), Theme.F(3), Theme.F(16));
                TextRenderer.DrawText(g, Title, Theme.Heading, new Point(Theme.D(25), Theme.D(12)), Theme.Washi, TextFormatFlags.NoPadding);
            }
        }
    }

    /// <summary>Base de los botones pintados a mano: siguen siendo Button (responden a BN_CLICKED).</summary>
    internal abstract class PaintedButton : Button
    {
        protected bool Hover, Pressed;

        protected PaintedButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Color.Transparent;
            ForeColor = Theme.Washi;
            Cursor = Cursors.Hand;
            UseVisualStyleBackColor = false;
        }

        protected override void OnMouseEnter(EventArgs e) { Hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { Hover = false; Pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { Pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { Pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
        protected override bool ShowFocusCues => false;

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            var g = e.Graphics;
            JohtoArt.Quality(g);
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            Draw(g);
            if (Focused && !Pressed)
                using (var pen = new Pen(Color.FromArgb(140, Theme.Gold)) { DashStyle = DashStyle.Dot })
                    g.DrawRectangle(pen, 1, 1, Width - 3, Height - 3);
        }

        protected abstract void Draw(Graphics g);
    }

    /// <summary>El botón «Jugar»: una pincelada de caligrafía con degradado oro-bermellón-carmesí-ciruela.</summary>
    internal sealed class BrushButton : PaintedButton
    {
        public string Subtitle { get; set; }

        protected override void Draw(Graphics g)
        {
            float pad = Theme.F(6);
            var r = new RectangleF(pad, pad, Width - pad * 2, Height - pad * 2 - Theme.F(4));
            if (Pressed) r.Offset(Theme.F(1), Theme.F(2));
            JohtoArt.PaintBrushStroke(g, r, 7, Enabled ? (Pressed ? -0.12f : Hover ? 0.10f : 0f) : 0f, Enabled);

            var textArea = new RectangleF(r.X + r.Height * 0.25f, r.Y, r.Width * 0.84f - r.Height * 0.25f, r.Height);
            var label = (Text ?? "").ToUpperInvariant();
            using (var font = Theme.Font(24f, true))
            {
                var spacing = Theme.F(10);
                float w = 0;
                var widths = new float[label.Length];
                for (int i = 0; i < label.Length; i++)
                {
                    widths[i] = g.MeasureString(label[i].ToString(), font, PointF.Empty, StringFormat.GenericTypographic).Width;
                    w += widths[i] + (i < label.Length - 1 ? spacing : 0);
                }
                float x = textArea.X + (textArea.Width - w) / 2;
                float y = textArea.Y + textArea.Height / 2 - font.GetHeight(g) * (string.IsNullOrEmpty(Subtitle) ? 0.5f : 0.68f);
                var color = Enabled ? Theme.Washi : Color.FromArgb(190, 175, 160);
                using (var shadow = new SolidBrush(Color.FromArgb(120, 40, 0, 10)))
                using (var b = new SolidBrush(color))
                    for (int i = 0; i < label.Length; i++)
                    {
                        g.DrawString(label[i].ToString(), font, shadow, x + Theme.F(1.5f), y + Theme.F(2), StringFormat.GenericTypographic);
                        g.DrawString(label[i].ToString(), font, b, x, y, StringFormat.GenericTypographic);
                        x += widths[i] + spacing;
                    }
                if (!string.IsNullOrEmpty(Subtitle))
                    using (var b = new SolidBrush(Enabled ? Color.FromArgb(240, 255, 226, 196) : color))
                    using (var sf = new StringFormat { Alignment = StringAlignment.Center })
                        g.DrawString(Subtitle, Theme.SmallSemi, b, new RectangleF(textArea.X, y + font.GetHeight(g) + Theme.F(2), textArea.Width, Theme.F(22)), sf);
            }
        }
    }

    internal enum PillStyle { Outline, Link, Solid }

    /// <summary>Botón secundario: contorno fino, enlace dorado o relleno bermellón.</summary>
    internal sealed class PillButton : PaintedButton
    {
        public PillStyle Style { get; set; } = PillStyle.Outline;

        public PillButton()
        {
            Font = Theme.BodySemi;
            Padding = new Padding(Theme.D(14), Theme.D(5), Theme.D(14), Theme.D(5));
        }

        public override Size GetPreferredSize(Size proposed)
        {
            var t = TextRenderer.MeasureText(Text ?? "", Font, Size.Empty, TextFormatFlags.NoPadding);
            return Style == PillStyle.Link
                ? new Size(t.Width + Theme.D(8), t.Height + Theme.D(8))
                : new Size(t.Width + Padding.Horizontal, t.Height + Padding.Vertical + Theme.D(4));
        }

        protected override void Draw(Graphics g)
        {
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            Color text;
            if (Style == PillStyle.Solid)
            {
                JohtoArt.Fill(g, !Enabled ? Theme.LacquerHi : Pressed ? Theme.Urushi : Hover ? Color.FromArgb(232, 84, 54) : Theme.Shu, r, Theme.F(8));
                text = Enabled ? Theme.Washi : Theme.Faint;
            }
            else if (Style == PillStyle.Outline)
            {
                if (Hover && Enabled) JohtoArt.Fill(g, Pressed ? Theme.Line : Theme.LacquerHi, r, Theme.F(8));
                JohtoArt.Stroke(g, Enabled ? (Hover ? Theme.Gold : Color.FromArgb(110, 70, 52)) : Theme.Line, r, Theme.F(8));
                text = Enabled ? Theme.Washi : Theme.Faint;
            }
            else
            {
                text = !Enabled ? Theme.Faint : Hover ? Theme.GoldSoft : Theme.Gold;
            }
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
            var font = Style == PillStyle.Link && Hover && Enabled ? new Font(Font, FontStyle.Underline) : Font;
            TextRenderer.DrawText(g, Text, font, Rectangle.Round(r), text, flags);
            if (!ReferenceEquals(font, Font)) font.Dispose();
        }
    }

    /// <summary>Botón cuadrado con icono. El Text se conserva (lo leen las pruebas y la ayuda emergente).</summary>
    internal sealed class IconButton : PaintedButton
    {
        private static readonly ToolTip Tips = new ToolTip();
        public string IconKind { get; set; }

        protected override void OnTextChanged(EventArgs e) { Tips.SetToolTip(this, Text); base.OnTextChanged(e); }

        protected override void Draw(Graphics g)
        {
            var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            if (Hover && Enabled) JohtoArt.Fill(g, Theme.LacquerHi, r, Theme.F(7));
            JohtoArt.Stroke(g, Hover && Enabled ? Theme.Gold : Theme.Line, r, Theme.F(7));
            JohtoArt.Icon(g, IconKind, Width / 2f, Height / 2f, Math.Min(Width, Height) * 0.5f, Enabled ? (Hover ? Theme.Washi : Theme.Muted) : Theme.Faint);
        }
    }

    /// <summary>Entrada de la barra lateral.</summary>
    internal sealed class NavButton : PaintedButton
    {
        private static readonly ToolTip Tips = new ToolTip();
        public string IconKind { get; set; }
        private bool _active;
        public bool Active { get => _active; set { _active = value; Invalidate(); } }

        protected override void OnTextChanged(EventArgs e) { Tips.SetToolTip(this, Text); AccessibleName = Text; base.OnTextChanged(e); }

        protected override void Draw(Graphics g)
        {
            float box = Theme.F(36);
            var r = new RectangleF((Width - box) / 2, (Height - box) / 2, box, box);
            if (_active) JohtoArt.Fill(g, Color.FromArgb(70, 142, 28, 24), r, Theme.F(9));
            else if (Hover) JohtoArt.Fill(g, Theme.Lacquer, r, Theme.F(9));
            if (_active) using (var b = new SolidBrush(Theme.Gold)) g.FillRectangle(b, 0, Height / 2f - Theme.F(9), Theme.F(3), Theme.F(18));
            JohtoArt.Icon(g, IconKind, Width / 2f, Height / 2f, Theme.F(16), _active ? Theme.Gold : Hover ? Theme.Washi : Theme.Muted);
        }
    }

    /// <summary>Barra de progreso pintada: trazo de tinta bermellón a oro con punta de pincel. Sigue siendo ProgressBar.</summary>
    internal sealed class InkProgressBar : ProgressBar
    {
        private readonly Timer _timer = new Timer { Interval = 30 };
        private float _phase;

        public InkProgressBar()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            _timer.Tick += (s, e) => { _phase = (_phase + 0.012f) % 1.4f; Invalidate(); };
        }

        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); UpdateTimer(); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); UpdateTimer(); }
        private void UpdateTimer() { _timer.Enabled = Visible && IsHandleCreated; }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var b = new SolidBrush(Parent?.BackColor.A == 255 ? Parent.BackColor : Theme.Lacquer)) g.FillRectangle(b, ClientRectangle);
            JohtoArt.Quality(g);
            var track = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            JohtoArt.Fill(g, Color.FromArgb(58, 26, 26), track, track.Height / 2);
            RectangleF fill;
            if (Style == ProgressBarStyle.Marquee)
            {
                float w = track.Width * 0.3f;
                fill = new RectangleF(track.X + (_phase - 0.3f) * track.Width, track.Y, w, track.Height);
                g.SetClip(track);
            }
            else
            {
                float v = Maximum > Minimum ? (float)(Value - Minimum) / (Maximum - Minimum) : 0;
                fill = new RectangleF(track.X, track.Y, Math.Max(track.Height, track.Width * v), track.Height);
                if (v <= 0) return;
            }
            using (var b = new LinearGradientBrush(new RectangleF(track.X - 1, track.Y, track.Width + 2, track.Height), Theme.Shu, Theme.Gold, LinearGradientMode.Horizontal))
            {
                b.InterpolationColors = new ColorBlend { Colors = new[] { Theme.Beni, Theme.Shu, Color.FromArgb(246, 196, 83) }, Positions = new[] { 0f, 0.5f, 1f } };
                using (var p = new GraphicsPath())
                {
                    float h = fill.Height, x2 = fill.Right;
                    p.AddArc(fill.X, fill.Y, h, h, 90, 180);
                    p.AddLine(fill.X + h / 2, fill.Y, x2 - h * 0.8f, fill.Y);
                    p.AddBezier(x2 - h * 0.8f, fill.Y, x2, fill.Y + h * 0.1f, x2 + h * 0.3f, fill.Y + h * 0.5f, x2 - h * 0.2f, fill.Bottom);
                    p.AddLine(x2 - h * 0.2f, fill.Bottom, fill.X + h / 2, fill.Bottom);
                    p.CloseFigure();
                    g.FillPath(b, p);
                    using (var hi = new SolidBrush(Color.FromArgb(60, 255, 255, 255)))
                        g.FillRectangle(hi, fill.X + h / 2, fill.Y + h * 0.18f, Math.Max(0, fill.Width - h * 1.3f), h * 0.22f);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _timer.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Interruptor. Sigue siendo CheckBox (texto en Text).</summary>
    internal sealed class ToggleCheckBox : CheckBox
    {
        public ToggleCheckBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            ForeColor = Theme.Washi;
            Cursor = Cursors.Hand;
        }

        public override Size GetPreferredSize(Size proposed)
        {
            var t = TextRenderer.MeasureText(Text ?? "", Font);
            return new Size(t.Width + Theme.D(58), Math.Max(t.Height, Theme.D(24)) + Theme.D(4));
        }

        protected override void OnCheckedChanged(EventArgs e) { Invalidate(); base.OnCheckedChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            var g = e.Graphics;
            JohtoArt.Quality(g);
            float w = Theme.F(40), h = Theme.F(22), y = (Height - h) / 2;
            var r = new RectangleF(1, y, w, h);
            JohtoArt.Fill(g, Checked ? Theme.Shu : Color.FromArgb(70, 40, 36), r, h / 2);
            float knob = h - Theme.F(6);
            using (var b = new SolidBrush(Theme.Washi))
                g.FillEllipse(b, Checked ? r.Right - knob - Theme.F(3) : r.X + Theme.F(3), y + Theme.F(3), knob, knob);
            var tr = new Rectangle((int)(w + Theme.F(12)), 0, Width - (int)(w + Theme.F(12)), Height);
            TextRenderer.DrawText(g, Text, Font, tr, ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
            if (Focused) using (var pen = new Pen(Color.FromArgb(140, Theme.Gold)) { DashStyle = DashStyle.Dot }) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    /// <summary>Lista pintada con desplazamiento por rueda (registro, mods, jugadores).</summary>
    internal sealed class RowList : Control
    {
        public int RowHeight { get; set; } = 22;
        public int Count { get; private set; }
        public string EmptyText { get; set; } = "";
        public Action<Graphics, int, Rectangle> DrawRow { get; set; }
        private int _offset;

        public RowList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        private int MaxOffset => Math.Max(0, Count * RowHeight - Height);

        public void SetCount(int count, bool scrollToEnd = false)
        {
            bool atEnd = _offset >= MaxOffset - 2;
            Count = count;
            if (scrollToEnd && atEnd) _offset = MaxOffset;
            _offset = Math.Max(0, Math.Min(_offset, MaxOffset));
            Invalidate();
        }

        public void ScrollToEnd() { _offset = MaxOffset; Invalidate(); }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            _offset = Math.Max(0, Math.Min(MaxOffset, _offset - Math.Sign(e.Delta) * RowHeight * 3));
            Invalidate();
            base.OnMouseWheel(e);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            // La rueda llega al control enfocado: lo enfocamos sólo si no se está escribiendo en otro sitio.
            var form = FindForm();
            if (form != null && !(form.ActiveControl is TextBox)) Focus();
            base.OnMouseEnter(e);
        }

        protected override void OnResize(EventArgs e) { _offset = Math.Min(_offset, MaxOffset); base.OnResize(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaintBackground(e);
            var g = e.Graphics;
            JohtoArt.Quality(g);
            if (Count == 0)
            {
                TextRenderer.DrawText(g, EmptyText, Theme.Small, new Rectangle(0, 0, Width - Theme.D(8), Height), Theme.Faint, TextFormatFlags.WordBreak | TextFormatFlags.NoPadding);
                return;
            }
            int first = _offset / RowHeight;
            for (int i = first; i < Count; i++)
            {
                int y = i * RowHeight - _offset;
                if (y > Height) break;
                DrawRow?.Invoke(g, i, new Rectangle(0, y, Width - Theme.D(8), RowHeight));
            }
            if (MaxOffset > 0)
            {
                float track = Height, thumb = Math.Max(Theme.F(24), track * Height / (Count * RowHeight));
                float y = (track - thumb) * _offset / MaxOffset;
                JohtoArt.Fill(g, Color.FromArgb(90, Theme.Gold), new RectangleF(Width - Theme.F(4), y, Theme.F(3), thumb), Theme.F(1.5f));
            }
        }
    }

    /// <summary>Etiqueta transparente con el estilo del launcher.</summary>
    internal static class UiKit
    {
        public static Label Label(string text, Font font, Color color, int maxWidth = 0)
            => new Label { Text = text, Font = font, ForeColor = color, BackColor = Color.Transparent, AutoSize = true, MaximumSize = new Size(maxWidth, 0), Margin = Padding.Empty };
    }
}
