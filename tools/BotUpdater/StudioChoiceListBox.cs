using System;
using System.Drawing;
using System.Windows.Forms;

namespace BotUpdater
{
    internal sealed class StudioChoiceListBox : ListBox
    {
        internal StudioChoiceListBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = 26;
            BorderStyle = BorderStyle.None;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool selected = (e.State & DrawItemState.Selected) != 0;
            using (var fill = new SolidBrush(selected ? StudioTheme.ControlHover : StudioTheme.Input))
                e.Graphics.FillRectangle(fill, e.Bounds);
            string text = StudioLocale.Display(GetItemText(Items[e.Index]));
            TextRenderer.DrawText(e.Graphics, text, Font,
                new Rectangle(e.Bounds.X + 9, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 16), e.Bounds.Height),
                Enabled ? StudioTheme.Text : StudioTheme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }
}
