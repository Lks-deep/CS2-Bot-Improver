using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace BotUpdater
{
    internal sealed class StudioComboBox : ComboBox
    {
        internal StudioComboBox()
        {
            DropDownStyle = ComboBoxStyle.DropDownList;
            FlatStyle = FlatStyle.Flat;
            IntegralHeight = false;
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = 25;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SelectedIndexChanged += delegate { Invalidate(); };
        }

        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (Width < 2 || Height < 2) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Enabled ? StudioTheme.Input : StudioTheme.Control);
            using (var pen = new Pen(Focused ? Color.FromArgb(118, 120, 126) : StudioTheme.Border))
            using (var outline = StudioTheme.RoundPath(new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), 10f))
                g.DrawPath(pen, outline);
            string text = SelectedIndex >= 0 ? StudioLocale.Display(GetItemText(Items[SelectedIndex])) : "";
            TextRenderer.DrawText(g, text, Font, new Rectangle(11, 0, Math.Max(1, Width - 40), Height),
                Enabled ? StudioTheme.Text : StudioTheme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            int cx = Width - 21, cy = Height / 2;
            using (var chevron = new Pen(Enabled ? StudioTheme.Muted : StudioTheme.Border, 1.6f))
            {
                chevron.StartCap = chevron.EndCap = LineCap.Round;
                chevron.LineJoin = LineJoin.Round;
                g.DrawLines(chevron, new[] {
                    new PointF(cx - 4, cy - 2), new PointF(cx, cy + 2), new PointF(cx + 4, cy - 2)
                });
            }
            if (Focused)
                using (var rim = new Pen(Color.FromArgb(78, 255, 255, 255)))
                    g.DrawLine(rim, 11, 1.5f, Width - 11, 1.5f);
        }
    }
}
