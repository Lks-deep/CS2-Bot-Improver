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
            private readonly Label display, detail;
            private readonly StudioSlider slider;
            private readonly NumericUpDown number;
            private bool updating;
            internal event EventHandler Changed;

            internal ParameterRow(TuningParameter entry)
            {
                this.entry = entry;
                Height = 106;
                Margin = new Padding(0, 0, 0, 10);
                StudioTheme.Put(this, StudioTheme.Label(entry.Label, 11, true), 17, 10, 465, 25);
                display = StudioTheme.Label("", 10, true);
                display.ForeColor = StudioTheme.Accent;
                display.TextAlign = ContentAlignment.MiddleRight;
                StudioTheme.Put(this, display, 0, 10, 126, 25);
                detail = StudioTheme.Label(entry.Detail, 9);
                detail.ForeColor = StudioTheme.Muted;
                StudioTheme.Put(this, detail, 17, 36, 480, 25);
                slider = new StudioSlider(entry.Min, entry.Max, entry.Step) { AccessibleName = entry.Label };
                number = new NumericUpDown { Minimum = entry.Min, Maximum = entry.Max, Increment = entry.Step,
                    BackColor = StudioTheme.Control, ForeColor = StudioTheme.Text, Font = StudioTheme.Type(10),
                    TextAlign = HorizontalAlignment.Center, AccessibleName = entry.Label + "，输入数值" };
                StudioTheme.Put(this, slider, 17, 68, 360, 26);
                StudioTheme.Put(this, number, 0, 69, 87, 26);
                slider.Changed += delegate { Set(slider.Value, true); };
                number.ValueChanged += delegate { Set((int)number.Value, true); };
                Set(entry.Default, false);
                SizeChanged += delegate { ResizeFields(); };
                ResizeFields();
            }

            private void ResizeFields()
            {
                display.Left = Math.Max(18, Width - 145);
                detail.Width = Math.Max(1, Width - 34);
                number.Left = Math.Max(18, Width - 105);
                slider.Width = Math.Max(1, Width - 134);
            }

            internal int Value { get { return (int)number.Value; } }

            internal void Set(int value, bool notify)
            {
                if (updating) return;
                updating = true;
                try
                {
                    int clamped = entry.Clamp(value);
                    slider.Value = clamped;
                    number.Value = clamped;
                    display.Text = TuningCatalog.Display(entry, clamped);
                }
                finally { updating = false; }
                if (notify && Changed != null) Changed(this, EventArgs.Empty);
            }
        }

        private readonly FlowLayoutPanel list;
        private readonly Dictionary<string, ParameterRow> rows = new Dictionary<string, ParameterRow>();
        private readonly Label status;
        private readonly Button save;
        internal event EventHandler SaveRequested;

        internal TuningView(string group)
        {
            BackColor = StudioTheme.Canvas;
            Dock = DockStyle.Fill;
            var bar = new StudioCard { Dock = DockStyle.Bottom, Height = 62 };
            status = StudioTheme.Label("参数随下次启动载入", 9);
            status.ForeColor = StudioTheme.Muted;
            StudioTheme.Put(bar, status, 16, 12, 460, 36);
            save = StudioTheme.Button("保存参数", true);
            StudioTheme.Put(bar, save, 0, 11, 122, 39);
            var reset = StudioTheme.Button("本页恢复默认");
            StudioTheme.Put(bar, reset, 0, 11, 130, 39);
            bar.Resize += delegate { save.Left = bar.Width - 136; reset.Left = save.Left - 142; status.Width = Math.Max(10, reset.Left - 32); };
            save.Click += delegate { if (SaveRequested != null) SaveRequested(this, EventArgs.Empty); };
            reset.Click += delegate
            {
                foreach (var item in TuningCatalog.Parameters.Where(p => p.Group == group))
                    rows[item.Key].Set(item.Default, false);
                status.Text = "本页已恢复默认，点击保存应用";
            };

            list = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = false,
                FlowDirection = FlowDirection.TopDown, BackColor = StudioTheme.Canvas, Padding = new Padding(0, 0, 5, 6) };
            foreach (var entry in TuningCatalog.Parameters.Where(p => p.Group == group))
            {
                var row = new ParameterRow(entry);
                row.Changed += delegate { status.Text = "参数已修改，点击保存应用"; };
                list.Controls.Add(row);
                rows.Add(entry.Key, row);
            }
            list.Resize += delegate { SizeRows(); };
            Controls.Add(list);
            Controls.Add(bar);
        }

        private void SizeRows()
        {
            int width = Math.Max(320, list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 7);
            foreach (ParameterRow row in list.Controls) row.Width = width;
        }

        internal void Load(StudioSettings value)
        {
            foreach (var row in rows) row.Value.Set(value.Value(row.Key), false);
            status.Text = "参数随下次启动载入";
            SizeRows();
        }

        internal void ReadInto(StudioSettings value)
        {
            foreach (var row in rows) value.Tuning[row.Key] = row.Value.Value;
        }

        internal void SetAvailability(bool available) { save.Enabled = available; }
        internal void Saved() { status.Text = "已保存，下次启动 CS2 时生效"; }
    }
}
