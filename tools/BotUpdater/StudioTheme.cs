using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace BotUpdater
{
    internal static class StudioTheme
    {
        internal static readonly Color Canvas = Color.FromArgb(17, 18, 21);
        internal static readonly Color Sidebar = Color.FromArgb(23, 25, 29);
        internal static readonly Color Card = Color.FromArgb(27, 30, 35);
        internal static readonly Color Control = Color.FromArgb(37, 41, 48);
        internal static readonly Color Border = Color.FromArgb(55, 60, 69);
        internal static readonly Color Text = Color.FromArgb(237, 240, 244);
        internal static readonly Color Muted = Color.FromArgb(164, 174, 186);
        internal static readonly Color Accent = Color.FromArgb(190, 235, 133);
        internal static readonly Color Alert = Color.FromArgb(247, 188, 111);

        private static bool wheelInstalled;
        internal static void InstallWheelGuard()
        {
            if (wheelInstalled) return;
            wheelInstalled = true;
            Application.AddMessageFilter(new StudioWheelGuard());
        }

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
            StyleInput(child);
            child.SetBounds(x, y, w, h);
            parent.Controls.Add(child);
        }

        internal static void StyleInput(Control control)
        {
            var label = control as Label;
            if (label != null) label.UseMnemonic = false;
            var button = control as ButtonBase;
            if (button != null) button.UseMnemonic = false;
            StudioLocale.Bind(control);
            if (control is ComboBox || control is TextBox || control is ListBox || control is NumericUpDown)
            {
                control.BackColor = Control;
                control.ForeColor = Text;
                control.Font = Type(10);
            }
            var combo = control as ComboBox;
            if (combo != null)
            {
                combo.FlatStyle = FlatStyle.Flat;
                combo.IntegralHeight = false;
                combo.DropDownHeight = 290;
                combo.DrawMode = DrawMode.OwnerDrawFixed;
                combo.ItemHeight = 24;
                combo.DrawItem += DrawChoice;
                UseDarkChrome(combo);
            }
            var box = control as TextBox;
            if (box != null) box.BorderStyle = BorderStyle.FixedSingle;
            var list = control as ListBox;
            if (list != null) { list.BorderStyle = BorderStyle.FixedSingle; UseDarkChrome(list); }
            var check = control as CheckBox;
            if (check != null)
            {
                check.ForeColor = Text;
                check.FlatStyle = FlatStyle.Flat;
                check.FlatAppearance.CheckedBackColor = Accent;
                check.Cursor = Cursors.Hand;
            }
        }

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
        private static extern int SetWindowTheme(IntPtr handle, string subAppName, string subIdList);

        internal static void UseDarkChrome(Control control)
        {
            if (SystemInformation.HighContrast) return;
            EventHandler apply = delegate {
                try { SetWindowTheme(control.Handle, "DarkMode_Explorer", null); }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
            };
            control.HandleCreated += apply;
            if (control.IsHandleCreated) apply(control, EventArgs.Empty);
        }

        private static void DrawChoice(object sender, DrawItemEventArgs e)
        {
            var combo = (ComboBox)sender;
            bool selected = (e.State & DrawItemState.Selected) != 0 &&
                (e.State & DrawItemState.ComboBoxEdit) == 0;
            using (var brush = new SolidBrush(selected ? Border : Control))
                e.Graphics.FillRectangle(brush, e.Bounds);
            if (e.Index < 0) return;
            var area = new Rectangle(e.Bounds.X + 6, e.Bounds.Y, Math.Max(1,e.Bounds.Width - 12), e.Bounds.Height);
            TextRenderer.DrawText(e.Graphics, StudioLocale.Display(combo.GetItemText(combo.Items[e.Index])), combo.Font, area,
                combo.Enabled ? Text : Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        internal static Label Help(string text, float size = 9)
        {
            var label = Label(text, size);
            label.ForeColor = Muted;
            label.AutoEllipsis = false;
            label.TextAlign = ContentAlignment.TopLeft;
            return label;
        }

        internal static void Stretch(Control container, Action<int> layout)
        {
            container.SizeChanged += delegate { layout(container.ClientSize.Width); };
            layout(container.ClientSize.Width);
        }
    }

    // A closed combo box changes its selection when the wheel passes over it. Capture
    // those wheel messages before WinForms turns them into a value change or a page scroll.
    internal sealed class StudioWheelGuard : IMessageFilter
    {
        private const int WmMouseWheel = 0x020A;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, StringBuilder name, int capacity);

        public bool PreFilterMessage(ref Message message)
        {
            if (message.Msg != WmMouseWheel) return false;
            for (Control control = Control.FromHandle(message.HWnd); control != null; control = control.Parent)
                if (control is ComboBox) return true;
            var name = new StringBuilder(32);
            return GetClassName(message.HWnd, name, name.Capacity) > 0 &&
                name.ToString() == "ComboLBox";
        }
    }

    // All settings sections use the same single-column scrolling layout.
    internal class StudioStack : Panel
    {
        private bool fitting;
        internal StudioStack()
        {
            Dock = DockStyle.Fill;
            AutoScroll = true;
            BackColor = StudioTheme.Canvas;
            StudioTheme.UseDarkChrome(this);
            Resize += delegate { Fit(); };
            VisibleChanged += delegate
            {
                if (!Visible) return;
                Fit();
                if (IsHandleCreated) BeginInvoke(new Action(Fit));
            };
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Visible && !fitting) Fit();
        }

        internal StudioCard AddSection(string title, string description, int height)
        {
            var card = new StudioCard { Height = height, Margin = new Padding(0, 0, 0, 12) };
            StudioTheme.Put(card, StudioTheme.Label(title, 12, true), 18, 13, 320, 28);
            if (!string.IsNullOrEmpty(description))
            {
                var help = StudioTheme.Help(description);
                StudioTheme.Put(card, help, 18, 45, 340, 43);
                StudioTheme.Stretch(card, w => help.Width = Math.Max(1, w - 36));
            }
            Controls.Add(card);
            Fit();
            return card;
        }

        internal void Fit()
        {
            if (fitting) return;
            fitting = true;
            SuspendLayout();
            try
            {
                int width = Math.Max(1, ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 7);
                int y = 0;
                int top = AutoScrollPosition.Y;
                foreach (Control child in Controls)
                {
                    child.SetBounds(0, y + top, width, child.Height);
                    y += child.Height + child.Margin.Bottom;
                }
                AutoScrollMinSize = new Size(width, y);
                if (AutoScrollPosition.X != 0) AutoScrollPosition = new Point(0, -top);
            }
            finally
            {
                ResumeLayout(true);
                AdjustFormScrollbars(true);
                fitting = false;
            }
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

    internal sealed class StudioNavButton : Button
    {
        private readonly string icon;
        private bool hover;
        internal StudioNavButton(string icon)
        {
            this.icon = icon;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            bool active = ForeColor == StudioTheme.Accent;
            e.Graphics.Clear(active || hover ? StudioTheme.Control : StudioTheme.Sidebar);
            if (active)
                using (var brush = new SolidBrush(StudioTheme.Accent)) e.Graphics.FillRectangle(brush, 0, 8, 3, Height - 16);
            using (var glyph = new Font("Segoe MDL2 Assets", 12))
                TextRenderer.DrawText(e.Graphics, icon, glyph, new Rectangle(13, 0, 22, Height), ForeColor,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(43, 0, Width - 48, Height), ForeColor,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, new Rectangle(4, 2, Width - 8, Height - 4));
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
