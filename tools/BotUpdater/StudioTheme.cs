using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BotUpdater
{
    internal static class StudioTheme
    {
        internal static readonly Color Canvas = Color.FromArgb(17, 20, 24);
        internal static readonly Color Sidebar = Color.FromArgb(22, 26, 31);
        internal static readonly Color Card = Color.FromArgb(29, 34, 40);
        internal static readonly Color Control = Color.FromArgb(39, 46, 54);
        internal static readonly Color Border = Color.FromArgb(55, 64, 74);
        internal static readonly Color Text = Color.FromArgb(235, 241, 245);
        internal static readonly Color Muted = Color.FromArgb(158, 172, 185);
        internal static readonly Color Accent = Color.FromArgb(186, 240, 125);
        internal static readonly Color Alert = Color.FromArgb(247, 188, 111);

        internal static Font Type(float size, FontStyle style = FontStyle.Regular)
        {
            return new Font("Microsoft YaHei UI", size, style);
        }

        internal static Label Label(string text, float size = 10, bool strong = false)
        {
            return new Label { Text = text, AutoEllipsis = true, Font = Type(size, strong ? FontStyle.Bold : FontStyle.Regular),
                ForeColor = Text, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft };
        }

        internal static Button Button(string text, bool primary = false)
        {
            var button = new StudioButton { Text = text, FlatStyle = FlatStyle.Flat, Font = Type(10, FontStyle.Bold),
                UseVisualStyleBackColor = false, Cursor = Cursors.Hand, TextAlign = ContentAlignment.MiddleCenter,
                BackColor = primary ? Accent : Control, ForeColor = primary ? Canvas : Text };
            button.FlatAppearance.BorderColor = Border;
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(210, 249, 160) : Border;
            return button;
        }

        internal static void Put(Control parent, Control child, int x, int y, int w, int h)
        {
            child.SetBounds(x, y, w, h);
            parent.Controls.Add(child);
        }
    }

    internal sealed class StudioButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if (Enabled) { base.OnPaint(e); return; }
            e.Graphics.Clear(StudioTheme.Control);
            using (var pen = new Pen(StudioTheme.Border)) e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
            TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, StudioTheme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }

    internal class StudioCard : Panel
    {
        internal StudioCard()
        {
            BackColor = StudioTheme.Card;
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (ClientSize.Width > 1 && ClientSize.Height > 1)
                using (var pen = new Pen(StudioTheme.Border)) e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
        }
    }

    internal sealed class StudioSlider : Control
    {
        private readonly int min, max, step;
        private int value;
        internal event EventHandler Changed;

        internal StudioSlider(int min, int max, int step)
        {
            this.min = min; this.max = max; this.step = step;
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
            BackColor = StudioTheme.Card;
            Cursor = Cursors.Hand;
            TabStop = true;
            value = min;
        }

        internal int Value
        {
            get { return value; }
            set
            {
                int next = Math.Max(min, Math.Min(max, value));
                if (next == this.value) return;
                this.value = next;
                Invalidate();
                if (Changed != null) Changed(this, EventArgs.Empty);
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Home || keyData == Keys.End ||
                base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Value -= step;
            else if (e.KeyCode == Keys.Right) Value += step;
            else if (e.KeyCode == Keys.Home) Value = min;
            else if (e.KeyCode == Keys.End) Value = max;
            else { base.OnKeyDown(e); return; }
            e.Handled = true;
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        private void SetPixel(int x)
        {
            double ratio = (x - 9.0) / Math.Max(1, Width - 18);
            Value = x >= Width - 9 ? max : min + step * (int)Math.Round(ratio * (max - min) / step);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus(); Capture = true; SetPixel(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Capture = false; }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Capture && e.Button == MouseButtons.Left) SetPixel(e.X);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width <= 18) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int center = Height / 2;
            int x = 9 + (Width - 18) * (value - min) / (max - min);
            using (var track = new Pen(StudioTheme.Border, 4))
            using (var fill = new Pen(StudioTheme.Accent, 4))
            using (var knob = new SolidBrush(Enabled ? StudioTheme.Accent : StudioTheme.Muted))
            {
                track.StartCap = track.EndCap = fill.StartCap = fill.EndCap = LineCap.Round;
                g.DrawLine(track, 9, center, Width - 9, center);
                g.DrawLine(fill, 9, center, x, center);
                g.FillEllipse(knob, x - 6, center - 6, 12, 12);
            }
            if (Focused) ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }
    }
}
