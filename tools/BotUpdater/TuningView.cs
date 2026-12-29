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
            private readonly Label heading, display, detail, defaults;
            private readonly StudioSlider slider;
            private readonly NumericUpDown number;
            private readonly ComboBox choice;
            private readonly decimal scale;
            private int raw;
            private bool updating;
            internal event EventHandler Changed;

            internal ParameterRow(TuningParameter entry)
            {
                this.entry = entry;
                Height = 142;
                Margin = new Padding(0, 0, 0, 10);
                heading = StudioTheme.Label(entry.Label, 11, true);
                StudioTheme.Put(this, heading, 18, 11, 340, 27);
                display = StudioTheme.Label("", 11, true);
                display.ForeColor = StudioTheme.Accent;
                display.TextAlign = ContentAlignment.MiddleRight;
                StudioTheme.Put(this, display, 0, 11, 205, 27);
                detail = StudioTheme.Help(entry.Detail, 10);
                StudioTheme.Put(this, detail, 18, 45, 480, 43);
                scale = entry.Unit == "ms" ? 1000m : entry.Key == "AimFocusInitial" ? 100m : 1m;
                if (entry.Max == 1 || entry.Key == "AimMode" || entry.Key == "UtilityMode" || entry.Key == "OpeningSource")
                {
                    choice = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = entry.Label };
                    for (int i = entry.Min; i <= entry.Max; i++) choice.Items.Add(TuningCatalog.Display(entry, i));
                    StudioTheme.Put(this, choice, 18, 89, entry.Key == "OpeningSource" ? 220 : 180, 30);
                    choice.SelectedIndexChanged += delegate { if (choice.SelectedIndex >= 0) Set(choice.SelectedIndex + entry.Min, true); };
                }
                else
                {
                    slider = new StudioSlider(entry.Min, entry.Max, entry.Step) { AccessibleName = entry.Label };
                    number = new NumericUpDown { Minimum = entry.Min / scale, Maximum = entry.Max / scale, Increment = entry.Step / scale,
                        DecimalPlaces = scale == 1000m ? 3 : scale == 100m ? 2 : 0,
                        TextAlign = HorizontalAlignment.Center, AccessibleName = entry.Label + "，输入数值" };
                    StudioTheme.Put(this, slider, 18, 89, 360, 27);
                    StudioTheme.Put(this, number, 0, 89, 100, 27);
                    slider.Changed += delegate { Set(slider.Value, true); };
                    number.ValueChanged += delegate { Set((int)(number.Value * scale), true); };
                }
                defaults = StudioTheme.Help("默认 " + TuningCatalog.Display(entry, entry.Default), 9);
                defaults.TextAlign = ContentAlignment.MiddleRight;
                StudioTheme.Put(this, defaults, 0, 117, 225, 20);
                Set(entry.Default, false);
                SizeChanged += delegate { ResizeFields(); };
                ResizeFields();
            }

            private void ResizeFields()
            {
                display.Left = Math.Max(18, Width - 223);
                heading.Width = Math.Max(1, display.Left - 26);
                detail.Width = Math.Max(1, Width - 36);
                defaults.Left = Math.Max(18, Width - 243);
                if (number != null)
                {
                    number.Left = Math.Max(18, Width - 118);
                    slider.Width = Math.Max(1, Width - 151);
                }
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
                    display.Text = TuningCatalog.Display(entry, clamped);
                }
                finally { updating = false; }
                if (notify && Changed != null) Changed(this, EventArgs.Empty);
            }
        }

        private readonly StudioStack list;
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

            list = new StudioStack();
            foreach (var entry in TuningCatalog.Parameters.Where(p => p.Group == group))
            {
                var row = new ParameterRow(entry);
                row.Changed += delegate { status.Text = "参数已修改，点击保存应用"; };
                list.Controls.Add(row);
                rows.Add(entry.Key, row);
            }
            Controls.Add(list);
            Controls.Add(bar);
        }

        private void SizeRows()
        {
            list.Fit();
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
