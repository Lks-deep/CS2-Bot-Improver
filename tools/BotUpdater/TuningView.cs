using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using BotStudio;

namespace BotUpdater
{
    internal sealed class TuningView : Panel
    {
        private sealed class ParameterRow : StudioCard
        {
            private readonly TuningParameter entry;
            private readonly Label heading, display, detail;
            private readonly StudioSlider slider;
            private readonly NumericUpDown number;
            private readonly ComboBox choice;
            private readonly decimal scale;
            private int raw;
            private bool updating;
            internal event EventHandler Changed;

            internal ParameterRow(TuningParameter entry, ToolTip help)
            {
                this.entry = entry;
                Height = 63;
                Margin = new Padding(0, 0, 0, 4);
                heading = StudioTheme.Label(entry.Label, 10, true);
                StudioTheme.Put(this, heading, 12, 7, 340, 20);
                display = StudioTheme.Label("", 9);
                display.ForeColor = StudioTheme.Muted;
                display.TextAlign = ContentAlignment.MiddleRight;
                StudioTheme.Put(this, display, 0, 36, 205, 20);
                detail = StudioTheme.Help(entry.Detail, 9);
                StudioTheme.Put(this, detail, 12, 29, 480, 34);
                string label = StudioLocale.Display(entry.Label);
                string description = StudioLocale.Display(entry.Detail);
                scale = entry.Unit == "ms" ? 1000m : entry.Key == "AimFocusInitial" ? 100m : 1m;
                if (entry.Max == 1 || entry.Key == "OpeningSource")
                {
                    choice = new StudioComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = label, AccessibleDescription = description };
                    for (int i = entry.Min; i <= entry.Max; i++) choice.Items.Add(StudioLocale.Display(TuningCatalog.Display(entry, i)));
                    StudioTheme.Put(this, choice, 0, 8, 200, 26);
                    choice.DropDownHeight = choice.Items.Count * choice.ItemHeight + 4;
                    choice.SelectedIndexChanged += delegate { if (choice.SelectedIndex >= 0) Set(choice.SelectedIndex + entry.Min, true); };
                    help.SetToolTip(choice, description);
                }
                else
                {
                    slider = new StudioSlider(entry.Min, entry.Max, entry.Step) { AccessibleName = label, AccessibleDescription = description };
                    number = new StudioNumericUpDown { Minimum = entry.Min / scale, Maximum = entry.Max / scale, Increment = entry.Step / scale,
                        DecimalPlaces = scale == 1000m ? 3 : scale == 100m ? 2 : 0,
                        TextAlign = HorizontalAlignment.Center, AccessibleName = label + StudioLocale.Display("，输入数值"), AccessibleDescription = description };
                    StudioTheme.Put(this, slider, 0, 8, 160, 24);
                    StudioTheme.Put(this, number, 0, 8, 80, 26);
                    slider.Changed += delegate { Set(slider.Value, true); };
                    number.ValueChanged += delegate { Set((int)(number.Value * scale), true); };
                    help.SetToolTip(slider, description);
                    help.SetToolTip(number, description);
                }
                help.SetToolTip(heading, description);
                Set(entry.Default, false);
                SizeChanged += delegate { ResizeFields(); };
                ResizeFields();
            }

            private void ResizeFields()
            {
                const int inset = 12;
                bool stacked = Width < 560;
                int fieldWidth = Math.Max(1, Math.Min(258, stacked ? Width - 2 * inset : Width * 39 / 100));
                int left = Math.Max(inset, Width - fieldWidth - inset);
                int textWidth = Math.Max(1, (stacked ? Width : left) - 2 * inset);
                int detailHeight = TextRenderer.MeasureText(detail.Text, detail.Font, new Size(textWidth, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height + 2;
                int fieldTop = stacked ? detail.Top + detailHeight + 4 : 8;
                heading.Width = textWidth;
                detail.Size = new Size(textWidth, detailHeight);
                display.SetBounds(left, fieldTop + 28, fieldWidth, 20);
                if (number != null)
                {
                    number.SetBounds(Width - inset - number.Width, fieldTop, number.Width, number.Height);
                    slider.SetBounds(left, fieldTop, Math.Max(1, number.Left - left - 8), slider.Height);
                }
                else
                {
                    choice.SetBounds(left, fieldTop, fieldWidth, choice.Height);
                }
                int height = Math.Max(detail.Bottom, display.Bottom) + 7;
                if (Height != height) Height = height;
            }

            internal int Value { get { return raw; } }

            internal void Set(int value, bool notify)
            {
                if (updating) return;
                updating = true;
                try
                {
                    int clamped = entry.Clamp(value);
                    raw = clamped;
                    if (choice != null) choice.SelectedIndex = clamped - entry.Min;
                    else
                    {
                        slider.Value = clamped;
                        number.Value = clamped / scale;
                    }
                    string defaultValue = StudioLocale.Display(TuningCatalog.Display(entry, entry.Default));
                    if (entry.Key == "SprayChance") defaultValue = entry.Default + "%";
                    display.Text = number == null ? StudioLocale.Display("默认") + " " + defaultValue :
                        StudioLocale.Display(TuningCatalog.Display(entry, clamped)) + StudioLocale.Display("  ｜  默认 ") + defaultValue;
                }
                finally { updating = false; }
                if (notify && Changed != null) Changed(this, EventArgs.Empty);
            }
        }

        private readonly StudioStack list;
        private readonly ToolTip help = new ToolTip();
        private readonly Dictionary<string, ParameterRow> rows = new Dictionary<string, ParameterRow>();
        private readonly Label status;
        private readonly Button save;
        internal event EventHandler SaveRequested;

        internal TuningView(string group)
        {
            BackColor = StudioTheme.Canvas;
            Dock = DockStyle.Fill;
            var bar = new StudioCard { Dock = DockStyle.Bottom, Height = 48 };
            status = StudioTheme.Label("参数随下次启动载入", 9);
            status.ForeColor = StudioTheme.Muted;
            StudioTheme.Put(bar, status, 12, 6, 460, 36);
            save = StudioTheme.Button("保存参数", true);
            StudioTheme.Put(bar, save, 0, 7, 116, 34);
            var reset = StudioTheme.Button("本页恢复默认");
            StudioTheme.Put(bar, reset, 0, 7, 126, 34);
            bar.Resize += delegate { save.Left = bar.Width - 136; reset.Left = save.Left - 142; status.Width = Math.Max(10, reset.Left - 32); };
            save.Click += delegate { if (SaveRequested != null) SaveRequested(this, EventArgs.Empty); };
            reset.Click += delegate
            {
                foreach (var item in TuningCatalog.ForPage(group)) rows[item.Key].Set(item.Default, false);
                status.Text = "本页已恢复默认，点击保存应用";
            };

            list = new StudioStack();
            foreach (var section in TuningCatalog.ForPage(group).GroupBy(item => item.Section))
            {
                var header = new Panel { Height = 31, Margin = new Padding(0, 0, 0, 3) };
                StudioTheme.Put(header, StudioTheme.Label(section.Key, 10, true), 1, 5, 210, 24);
                string scope = TuningCatalog.Scope(section.Key);
                if (scope.Length > 0)
                {
                    var note = StudioTheme.Label(scope, 9);
                    note.ForeColor = StudioTheme.Muted;
                    note.TextAlign = ContentAlignment.MiddleRight;
                    StudioTheme.Put(header, note, 0, 5, 202, 24);
                    StudioTheme.Stretch(header, width => note.Left = Math.Max(0, width - note.Width - 12));
                }
                list.Controls.Add(header);
                foreach (var entry in section)
                {
                    var row = new ParameterRow(entry, help);
                    row.Changed += delegate { status.Text = "参数已修改，点击保存应用"; };
                    list.Controls.Add(row);
                    rows.Add(entry.Key, row);
                }
            }
            Controls.Add(list);
            Controls.Add(bar);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) help.Dispose();
            base.Dispose(disposing);
        }

        internal void Load(StudioSettings value)
        {
            foreach (var row in rows) row.Value.Set(value.Value(row.Key), false);
            status.Text = "参数随下次启动载入";
            list.Fit();
        }

        internal void ReadInto(StudioSettings value)
        {
            foreach (var row in rows) value.Tuning[row.Key] = row.Value.Value;
        }

        internal void SetAvailability(bool available) { save.Enabled = available; }
        internal void Saved() { status.Text = "已保存，下次启动 CS2 时生效"; }
    }
}
