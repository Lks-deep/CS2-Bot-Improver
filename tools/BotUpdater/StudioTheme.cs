using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace BotUpdater
{
    internal static class StudioTheme
    {
        // Solid Glass dark material: a neutral, unlit page with restrained
        // brightness, soft hairlines and colour reserved for meaningful state.
        internal static readonly Color Canvas = Color.FromArgb(10, 11, 13);
        internal static readonly Color Sidebar = Color.FromArgb(15, 16, 18);
        internal static readonly Color Card = Color.FromArgb(25, 26, 29);
        internal static readonly Color CardTop = Color.FromArgb(32, 33, 36);
        internal static readonly Color CardBottom = Color.FromArgb(21, 22, 25);
        internal static readonly Color Control = Color.FromArgb(34, 35, 39);
        internal static readonly Color ControlHover = Color.FromArgb(46, 47, 52);
        internal static readonly Color Input = Color.FromArgb(24, 25, 28);
        internal static readonly Color Border = Color.FromArgb(49, 50, 55);
        internal static readonly Color BorderSoft = Color.FromArgb(37, 38, 42);
        internal static readonly Color Text = Color.FromArgb(247, 247, 248);
        internal static readonly Color Muted = Color.FromArgb(166, 166, 171);
        internal static readonly Color Accent = Color.FromArgb(240, 240, 242);
        internal static readonly Color AccentPressed = Color.FromArgb(218, 219, 222);
        internal static readonly Color AccentText = Color.FromArgb(24, 24, 26);
        internal static readonly Color Alert = Color.FromArgb(230, 175, 102);
        internal static readonly Color Success = Color.FromArgb(101, 190, 145);
        internal static readonly Color Info = Color.FromArgb(135, 166, 242);

        private static readonly List<GCHandle> fontPins = new List<GCHandle>();
        private static PrivateFontCollection fontCollection;
        private static FontFamily geistRegular, geistSemiBold;

        static StudioTheme()
        {
            try
            {
                fontCollection = new PrivateFontCollection();
                AddFont("Studio.Fonts.GeistRegular");
                AddFont("Studio.Fonts.GeistSemiBold");
                foreach (FontFamily family in fontCollection.Families)
                {
                    if (family.Name == "Geist") geistRegular = family;
                    else if (family.Name == "Geist SemiBold") geistSemiBold = family;
                }
            }
            catch
            {
                geistRegular = geistSemiBold = null;
            }
        }

        private static void AddFont(string name)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            {
                if (stream == null) return;
                byte[] bytes = new byte[stream.Length];
                int read = 0;
                while (read < bytes.Length)
                {
                    int count = stream.Read(bytes, read, bytes.Length - read);
                    if (count <= 0) break;
                    read += count;
                }
                if (read != bytes.Length) return;
                GCHandle handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                fontPins.Add(handle);
                fontCollection.AddMemoryFont(handle.AddrOfPinnedObject(), bytes.Length);
            }
        }

        private static bool wheelInstalled;
        internal static void InstallWheelGuard()
        {
            if (wheelInstalled) return;
            wheelInstalled = true;
            Application.AddMessageFilter(new StudioWheelGuard());
        }

        internal static GraphicsPath RoundPath(RectangleF bounds, float radius)
        {
            float limit = Math.Min(bounds.Width, bounds.Height) / 2f;
            radius = Math.Max(0, Math.Min(radius, limit));
            var path = new GraphicsPath();
            if (radius < 0.5f)
            {
                path.AddRectangle(bounds);
                return path;
            }
            float d = radius * 2f;
            path.AddArc(bounds.Left, bounds.Top, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Top, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.Left, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        internal static void RoundControl(Control control, float radius, int insetX = 0, int insetY = 0)
        {
            Action apply = delegate
            {
                if (control.IsDisposed || control.Width <= insetX * 2 || control.Height <= insetY * 2) return;
                var rect = new RectangleF(insetX, insetY, control.Width - insetX * 2, control.Height - insetY * 2);
                Region previous = control.Region;
                using (GraphicsPath path = RoundPath(rect, radius))
                {
                    control.Region = new Region(path);
                    if (previous != null) previous.Dispose();
                }
            };
            control.SizeChanged += delegate { apply(); };
            apply();
        }

        internal static Font Type(float size, FontStyle style = FontStyle.Regular)
        {
            if (StudioLocale.English)
            {
                FontFamily family = (style & FontStyle.Bold) != 0 ? geistSemiBold : geistRegular;
                if (family != null)
                    return new Font(family, size, style & ~FontStyle.Bold);
            }
            return new Font("Microsoft YaHei UI", size, style);
        }

        internal static Label Label(string text, float size = 10, bool strong = false)
        {
            return new Label { Text = text, AutoEllipsis = true, Font = Type(size, strong ? FontStyle.Bold : FontStyle.Regular),
                ForeColor = Text, BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft };
        }

        internal static Button Button(string text, bool primary = false)
        {
            var button = new StudioButton(primary) { Text = text, FlatStyle = FlatStyle.Flat, Font = Type(10, FontStyle.Bold),
                UseVisualStyleBackColor = false, Cursor = Cursors.Hand, TextAlign = ContentAlignment.MiddleCenter,
                BackColor = primary ? Accent : Control, ForeColor = primary ? AccentText : Text };
            button.FlatAppearance.BorderColor = Border;
            button.FlatAppearance.BorderSize = primary ? 0 : 1;
            button.FlatAppearance.MouseOverBackColor = primary ? AccentPressed : ControlHover;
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
            if (label != null)
            {
                label.UseMnemonic = false;
                label.BackColor = Color.Transparent;
            }
            var link = control as LinkLabel;
            if (link != null)
            {
                link.LinkColor = Muted;
                link.VisitedLinkColor = Muted;
                link.ActiveLinkColor = Text;
                link.LinkBehavior = LinkBehavior.HoverUnderline;
                link.BackColor = Color.Transparent;
            }
            var button = control as ButtonBase;
            if (button != null) button.UseMnemonic = false;
            StudioLocale.Bind(control);
            if (control is ComboBox || control is TextBox || control is ListBox || control is NumericUpDown)
            {
                control.BackColor = Input;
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
                combo.ItemHeight = 25;
                combo.DrawItem -= DrawChoice;
                combo.DrawItem += DrawChoice;
                RoundControl(combo, 10);
                UseDarkChrome(combo);
            }
            var box = control as TextBox;
            if (box != null)
            {
                box.BorderStyle = BorderStyle.None;
                RoundControl(box, 10);
            }
            var number = control as NumericUpDown;
            if (number != null)
            {
                number.BorderStyle = BorderStyle.None;
                RoundControl(number, 10);
                UseDarkChrome(number);
            }
            var list = control as ListBox;
            if (list != null)
            {
                list.BorderStyle = BorderStyle.None;
                RoundControl(list, 11);
                UseDarkChrome(list);
            }
            var rows = control as ListView;
            if (rows != null)
            {
                rows.BorderStyle = BorderStyle.None;
                rows.BackColor = Input;
                rows.ForeColor = Text;
                RoundControl(rows, 12);
                UseDarkChrome(rows);
            }
            var check = control as CheckBox;
            if (check != null)
            {
                check.ForeColor = Text;
                check.BackColor = Color.Transparent;
                check.FlatStyle = FlatStyle.Flat;
                check.FlatAppearance.BorderColor = Muted;
                check.FlatAppearance.CheckedBackColor = Accent;
                check.FlatAppearance.MouseOverBackColor = Border;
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
            using (var brush = new SolidBrush(selected ? ControlHover : Input))
                e.Graphics.FillRectangle(brush, e.Bounds);
            if (e.Index < 0) return;
            var area = new Rectangle(e.Bounds.X + 9, e.Bounds.Y, Math.Max(1, e.Bounds.Width - 18), e.Bounds.Height);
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
        private readonly bool primary;
        private bool hover, down;

        internal StudioButton(bool primary = false)
        {
            this.primary = primary;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            StudioTheme.RoundControl(this, 12);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; down = false; Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (e.Button == MouseButtons.Left) { down = true; Invalidate(); } }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); down = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Width < 2 || Height < 2) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Color top, bottom, edge, ink;
            if (!Enabled)
            {
                top = StudioTheme.Control; bottom = StudioTheme.Control; edge = StudioTheme.BorderSoft; ink = StudioTheme.Muted;
            }
            else if (primary)
            {
                top = down ? Color.FromArgb(208, 209, 212) : hover ? Color.FromArgb(232, 233, 235) : StudioTheme.Accent;
                bottom = down ? Color.FromArgb(190, 191, 194) : hover ? Color.FromArgb(214, 215, 219) : Color.FromArgb(218, 219, 222);
                edge = Color.FromArgb(213, 214, 216);
                ink = StudioTheme.AccentText;
            }
            else
            {
                top = down ? StudioTheme.Input : hover ? StudioTheme.ControlHover : StudioTheme.Control;
                bottom = down ? StudioTheme.Control : hover ? StudioTheme.Control : Color.FromArgb(27, 28, 31);
                edge = hover ? Color.FromArgb(70, 71, 77) : StudioTheme.Border;
                ink = StudioTheme.Text;
            }
            var bounds = new RectangleF(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1));
            using (var path = StudioTheme.RoundPath(bounds, Math.Min(12f, Height / 2.6f)))
            using (var fill = new LinearGradientBrush(new RectangleF(0, 0, Width, Height + 1), top, bottom, 90f))
            using (var pen = new Pen(edge))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            using (var rim = new Pen(Color.FromArgb(primary ? 180 : 34, 255, 255, 255)))
                g.DrawLine(rim, Math.Min(12, Width / 4), 1.4f, Width - Math.Min(12, Width / 4), 1.4f);
            using (var shade = new Pen(Color.FromArgb(primary ? 38 : 80, 0, 0, 0)))
                g.DrawLine(shade, Math.Min(12, Width / 4), Height - 2f, Width - Math.Min(12, Width / 4), Height - 2f);
            if (Focused && Enabled)
            {
                var ring = new RectangleF(2, 2, Math.Max(1, Width - 5), Math.Max(1, Height - 5));
                using (var path = StudioTheme.RoundPath(ring, Math.Min(10f, Height / 2.6f - 1)))
                using (var pen = new Pen(Color.FromArgb(128, 255, 255, 255), 1))
                    g.DrawPath(pen, path);
            }
            var textArea = new Rectangle(8, 0, Math.Max(1, Width - 16), Height);
            TextRenderer.DrawText(g, Text, Font, textArea, ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    internal sealed class StudioNavButton : Button
    {
        private readonly string icon;
        private bool hover;
        internal StudioNavButton(string icon)
        {
            this.icon = icon;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            StudioTheme.RoundControl(this, 12, 6, 2);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            bool active = ForeColor.ToArgb() == StudioTheme.Accent.ToArgb();
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (active)
            {
                var bounds = new RectangleF(6, 2, Width - 12, Height - 4);
                using (var path = StudioTheme.RoundPath(bounds, 12))
                using (var fill = new LinearGradientBrush(new RectangleF(0, 0, Width, Height + 1),
                    Color.FromArgb(45, 46, 51), Color.FromArgb(35, 36, 40), 90f))
                using (var pen = new Pen(Color.FromArgb(61, 62, 68)))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(pen, path);
                }
                using (var rim = new Pen(Color.FromArgb(39, 255, 255, 255)))
                    g.DrawLine(rim, 20, 3.5f, Width - 20, 3.5f);
            }
            else g.Clear(hover ? StudioTheme.Control : StudioTheme.Sidebar);
            Color ink = active || hover ? StudioTheme.Text : StudioTheme.Muted;
            using (var glyph = new Font("Segoe MDL2 Assets", 12))
                TextRenderer.DrawText(g, icon, glyph, new Rectangle(15, 0, 22, Height), ink,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            TextRenderer.DrawText(g, Text, Font, new Rectangle(45, 0, Width - 53, Height), ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (Focused) ControlPaint.DrawFocusRectangle(g, new Rectangle(10, 4, Width - 20, Height - 8));
        }
    }

    internal class StudioCard : Panel
    {
        internal StudioCard()
        {
            BackColor = StudioTheme.Card;
            DoubleBuffered = true;
            ResizeRedraw = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(StudioTheme.Canvas);
            if (ClientSize.Width < 4 || ClientSize.Height < 4) return;
            bool well = BackColor.ToArgb() == StudioTheme.Canvas.ToArgb();
            float radius = well ? 14f : 18f;
            var surface = new RectangleF(1.5f, 1f, Width - 3f, Height - 4f);
            if (well)
            {
                using (var path = StudioTheme.RoundPath(surface, radius))
                using (var fill = new SolidBrush(StudioTheme.Input))
                using (var pen = new Pen(StudioTheme.BorderSoft))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(pen, path);
                }
                return;
            }
            var shadow = new RectangleF(2f, 3f, Width - 4f, Height - 4f);
            using (var path = StudioTheme.RoundPath(shadow, radius))
            using (var shade = new SolidBrush(Color.FromArgb(130, 0, 0, 0)))
                g.FillPath(shade, path);
            using (var path = StudioTheme.RoundPath(surface, radius))
            using (var fill = new LinearGradientBrush(new RectangleF(0, 0, Width, Height + 1),
                StudioTheme.CardTop, StudioTheme.CardBottom, 90f))
            using (var pen = new Pen(StudioTheme.Border))
            {
                g.FillPath(fill, path);
                g.DrawPath(pen, path);
            }
            float lineInset = radius + 5f;
            using (var rim = new Pen(Color.FromArgb(46, 255, 255, 255)))
                g.DrawLine(rim, lineInset, 1.8f, Width - lineInset, 1.8f);
            using (var under = new Pen(Color.FromArgb(68, 0, 0, 0)))
                g.DrawLine(under, lineInset, Height - 3.6f, Width - lineInset, Height - 3.6f);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // Keep Paint subscribers working for the recording plot and custom previews.
            base.OnPaint(e);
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
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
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
            if (Width <= 22) return;
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int center = Height / 2;
            int left = 10, right = Width - 10;
            int x = left + (right - left) * (value - min) / Math.Max(1, max - min);
            using (var groove = new Pen(StudioTheme.BorderSoft, 6))
            using (var core = new Pen(StudioTheme.Input, 4))
            {
                groove.StartCap = groove.EndCap = core.StartCap = core.EndCap = LineCap.Round;
                g.DrawLine(groove, left, center, right, center);
                g.DrawLine(core, left, center, right, center);
            }
            if (x > left)
            {
                using (var fill = new Pen(Enabled ? StudioTheme.Accent : StudioTheme.Muted, 4))
                {
                    fill.StartCap = fill.EndCap = LineCap.Round;
                    g.DrawLine(fill, left, center, x, center);
                }
            }
            using (var shadow = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
                g.FillEllipse(shadow, x - 8, center - 7, 16, 16);
            using (var knob = new SolidBrush(Enabled ? StudioTheme.Accent : StudioTheme.Muted))
            using (var rim = new Pen(Enabled ? StudioTheme.Border : StudioTheme.BorderSoft))
            {
                g.FillEllipse(knob, x - 6, center - 6, 12, 12);
                g.DrawEllipse(rim, x - 6, center - 6, 12, 12);
            }
            if (Focused)
                using (var focus = new Pen(Color.FromArgb(150, 255, 255, 255)))
                    g.DrawEllipse(focus, x - 9, center - 9, 18, 18);
        }
    }
}
