using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BotUpdater
{
    internal sealed class StudioScrubber : Control
    {
        private int minimum, maximum, value;
        internal event EventHandler Scroll;

        internal StudioScrubber()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = true;
        }

        internal int Minimum
        {
            get { return minimum; }
            set { minimum = value; if (maximum < minimum) maximum = minimum; Value = Math.Max(minimum, value); Invalidate(); }
        }
        internal int Maximum
        {
            get { return maximum; }
            set { maximum = Math.Max(minimum, value); Value = Math.Min(maximum, value); Invalidate(); }
        }
        internal int Value
        {
            get { return value; }
            set
            {
                int next = maximum <= minimum ? minimum : Math.Max(minimum, Math.Min(maximum, value));
                if (next == this.value) return;
                this.value = next;
                Invalidate();
                if (Scroll != null) Scroll(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus(); Capture = true; SetPixel(e.X);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (Capture && e.Button == MouseButtons.Left) SetPixel(e.X);
        }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); Capture = false; }
        protected override bool IsInputKey(Keys keyData)
        {
            return keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Home ||
                keyData == Keys.End || base.IsInputKey(keyData);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            int step = Math.Max(1, (maximum - minimum) / 40);
            if (e.KeyCode == Keys.Left) Value -= step;
            else if (e.KeyCode == Keys.Right) Value += step;
            else if (e.KeyCode == Keys.Home) Value = minimum;
            else if (e.KeyCode == Keys.End) Value = maximum;
            else { base.OnKeyDown(e); return; }
            e.Handled = true;
        }

        private void SetPixel(int x)
        {
            int left = 9, right = Math.Max(left + 1, Width - 9);
            double ratio = Math.Max(0, Math.Min(1, (x - left) / (double)(right - left)));
            Value = minimum + (int)Math.Round(ratio * (maximum - minimum));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width <= 20) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int center = Height / 2, left = 9, right = Width - 9;
            int x = left + (right - left) * (maximum <= minimum ? 0 : value - minimum) / Math.Max(1, maximum - minimum);
            using (var groove = new Pen(StudioTheme.BorderSoft, 6))
            using (var core = new Pen(StudioTheme.Input, 4))
            {
                groove.StartCap = groove.EndCap = core.StartCap = core.EndCap = LineCap.Round;
                g.DrawLine(groove, left, center, right, center);
                g.DrawLine(core, left, center, right, center);
            }
            if (x > left)
            using (var fill = new Pen(Enabled ? StudioTheme.Accent : StudioTheme.Muted, 4))
            {
                fill.StartCap = fill.EndCap = LineCap.Round;
                g.DrawLine(fill, left, center, x, center);
            }
            using (var shadow = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
                g.FillEllipse(shadow, x - 8, center - 7, 16, 16);
            using (var knob = new SolidBrush(Enabled ? StudioTheme.Accent : StudioTheme.Muted))
            using (var rim = new Pen(Enabled ? StudioTheme.Border : StudioTheme.BorderSoft))
            {
                g.FillEllipse(knob, x - 6, center - 6, 12, 12);
                g.DrawEllipse(rim, x - 6, center - 6, 12, 12);
            }
        }
    }
}
