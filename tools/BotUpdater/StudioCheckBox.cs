using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BotUpdater
{
    internal sealed class StudioCheckBox : CheckBox
    {
        private bool hover;
        internal StudioCheckBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            ForeColor = StudioTheme.Text;
            Cursor = Cursors.Hand;
            CheckedChanged += delegate { Invalidate(); };
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int box = 16;
            var rect = new RectangleF(2, Math.Max(1, (Height - box) / 2f), box, box);
            using (var path = StudioTheme.RoundPath(rect, 4f))
            {
                Color fill = Checked ? (Enabled ? StudioTheme.Accent : StudioTheme.Muted) : StudioTheme.Input;
                Color edge = Checked ? StudioTheme.Accent : hover ? Color.FromArgb(112, 113, 119) : StudioTheme.Border;
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                using (var pen = new Pen(edge, 1f)) g.DrawPath(pen, path);
            }
            if (Checked)
            {
                using (var tick = new Pen(StudioTheme.AccentText, 2f))
                {
                    tick.StartCap = tick.EndCap = LineCap.Round;
                    tick.LineJoin = LineJoin.Round;
                    g.DrawLines(tick, new[] {
                        new PointF(rect.Left + 3.5f, rect.Top + 8.2f),
                        new PointF(rect.Left + 6.7f, rect.Top + 11.3f),
                        new PointF(rect.Left + 12.5f, rect.Top + 4.8f)
                    });
                }
            }
            if (Focused)
                using (var focus = new Pen(Color.FromArgb(115, 255, 255, 255)))
                using (var path = StudioTheme.RoundPath(new RectangleF(0.5f, rect.Top - 2f, 19f, 20f), 5f))
                    g.DrawPath(focus, path);
            TextRenderer.DrawText(g, Text, Font,
                new Rectangle(25, 0, Math.Max(1, Width - 27), Height),
                Enabled ? StudioTheme.Text : StudioTheme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}
