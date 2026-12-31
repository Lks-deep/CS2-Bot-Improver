using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BotUpdater
{
    internal sealed class StudioNumericUpDown : NumericUpDown
    {
        internal StudioNumericUpDown()
        {
            BorderStyle = BorderStyle.None;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width < 30 || Height < 16) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int box = Math.Min(24, Width / 3);
            var area = new Rectangle(Width - box, 1, box - 1, Height - 2);
            using (var fill = new SolidBrush(StudioTheme.Input)) g.FillRectangle(fill, area);
            using (var divider = new Pen(StudioTheme.BorderSoft))
                g.DrawLine(divider, area.Left, 3, area.Left, Height - 4);
            using (var edge = new Pen(StudioTheme.Border))
            using (var outline = StudioTheme.RoundPath(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 10f))
                g.DrawPath(edge, outline);
            float cx = area.Left + area.Width / 2f;
            float cy = Height / 2f;
            using (var arrow = new Pen(Enabled ? StudioTheme.Muted : StudioTheme.Border, 1.4f))
            {
                arrow.StartCap = arrow.EndCap = LineCap.Round;
                arrow.LineJoin = LineJoin.Round;
                g.DrawLines(arrow, new[] { new PointF(cx - 3.5f, cy - 4f), new PointF(cx, cy - 7f), new PointF(cx + 3.5f, cy - 4f) });
                g.DrawLines(arrow, new[] { new PointF(cx - 3.5f, cy + 4f), new PointF(cx, cy + 7f), new PointF(cx + 3.5f, cy + 4f) });
            }
        }
    }
}
