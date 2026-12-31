using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using BotStudio;

namespace BotUpdater
{
    internal sealed class StudioCommandsView : Panel
    {
        private const string All = "全部分类";
        private const string Teams = "职业队伍";
        private const string Buy = "统一买枪";
        private static readonly Dictionary<string, string> SectionTitles = new Dictionary<string, string> {
            { "GAME MODE", "对局玩法" }, { "CONNECTION", "房间信息" }, { "BOT AIM STYLE", "人机瞄准" },
            { "BOT NADE THROWING", "人机投掷物" }, { "BOT MANAGEMENT", "人机人数与重开" },
            { "ADD TEAMS", Teams }, { "COORDINATED BUY", Buy }
        };
        private static readonly Dictionary<string, string> Explanations = new Dictionary<string, string> {
            { "scouts_on", "开启小狙跳狙玩法。大家拿鸟狙、能跳得更高，当前对局会重开。" },
            { "scouts_off", "关闭小狙跳狙玩法，恢复常规武器和重力设置。" },
            { "status", "在控制台查看当前房间、地图和连接的玩家。" },
            { "bot_aim head", "让原版人机优先瞄头。" },
            { "bot_aim body", "让原版人机优先瞄胸口。" },
            { "bot_aim mixed", "让原版人机在瞄头和瞄身体之间切换。" },
            { "bot_nades off", "关掉人机按预设安排的道具投掷。" },
            { "bot_nades less", "让人机较少尝试使用烟、闪和手雷。" },
            { "bot_nades normal", "让人机按默认频率尝试使用烟、闪和手雷。" },
            { "bot_nades more", "让人机更常找机会使用烟、闪和手雷。" },
            { "bot_nades max", "让人机最积极地找机会使用背包里的道具。" },
            { "bot_kick", "在命令后填人机名字可移除这名人机。直接执行会移除所有人机。" },
            { "bot_kick t", "移除匪方人机。" },
            { "bot_kick ct", "移除警方人机。" },
            { "bot_add", "添加一名人机。也可以在命令后填名字。" },
            { "bot_add_t", "给匪方添加一名人机。也可以在命令后填名字。" },
            { "bot_add_ct", "给警方添加一名人机。也可以在命令后填名字。" },
            { "bot_quota", "在命令后填整数，例如 9，设置房间要补多少名人机。" },
            { "br_reroll", "安排所有人机在下次安全出生时重新随机饰品。" },
            { "mp_restartgame 1", "等待一秒后重新开赛，重置比分。" },
            { "bot_buy", "执行原版的默认统一买枪方案。" },
            { "bot_loadout \"\"", "清除之前指定的统一买枪装备。" }
        };
        private static readonly HashSet<string> TakesArgument = new HashSet<string> {
            "bot_kick", "bot_kick t", "bot_kick ct", "bot_add", "bot_add_t", "bot_add_ct", "bot_quota"
        };

        internal sealed class Entry
        {
            internal readonly string Category, Name, Command, Description, TeamSide;

            internal Entry(string category, string name, string command, string description, string teamSide = "")
            {
                Category = category;
                Name = name;
                Command = command;
                Description = description;
                TeamSide = teamSide;
            }
        }

        private static Entry[] entries;

        internal static Entry[] Catalog()
        {
            if (entries != null) return entries;
            var source = typeof(StudioCommandsView).Assembly.GetManifestResourceStream("Studio.PanelCommands");
            if (source == null) throw new InvalidDataException("缺少内置指令目录。");
            using (var reader = new StreamReader(source))
            {
                var result = new List<Entry>();
                string section = "", team = "", line;
                while ((line = reader.ReadLine()) != null)
                {
                    string command = line.Trim();
                    if (command.Length == 0 || command.StartsWith("//", StringComparison.Ordinal)) continue;
                    string title;
                    if (SectionTitles.TryGetValue(command, out title)) { section = title; continue; }
                    if (section == Teams)
                    {
                        var heading = Regex.Match(command, @"^\d+\.\s*(.+)$");
                        if (heading.Success) { team = heading.Groups[1].Value; continue; }
                        string side = command.StartsWith("bot_add_ct ", StringComparison.Ordinal) ? "警方" : "匪方";
                        result.Add(new Entry(section, team + " · " + side, command,
                            "把该队的五名人机加到" + side + "，同时设置队名和队标。", side));
                        continue;
                    }
                    if (!Explanations.TryGetValue(command, out title))
                        title = section == Buy ? "让人机尝试购买 " + command + " 以及护甲。" : "执行该项房间指令。";
                    result.Add(new Entry(section, command, command + (TakesArgument.Contains(command) ? " " : ""), title));
                }
                return entries = result.ToArray();
            }
        }

        private readonly TextBox search = new TextBox();
        private readonly ComboBox category = new StudioComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        private readonly ListView results = new ListView { View = View.Details, FullRowSelect = true,
            MultiSelect = false, HideSelection = false, BorderStyle = BorderStyle.FixedSingle };
        private readonly TextBox commandText = new TextBox { ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.None };
        private readonly Label description = StudioTheme.Help("");
        private readonly Label feedback = StudioTheme.Help("");
        private readonly Button copy = StudioTheme.Button("复制指令", true);

        internal StudioCommandsView()
        {
            BackColor = StudioTheme.Canvas;
            var filters = new StudioCard { Dock = DockStyle.Top, Height = 88 };
            var detail = new StudioCard { Dock = DockStyle.Bottom, Height = 136 };
            var listArea = new StudioCard { Dock = DockStyle.Fill, Padding = new Padding(8, 12, 8, 12) };
            Controls.Add(listArea);
            Controls.Add(detail);
            Controls.Add(filters);

            var instructions = StudioTheme.Help("进 Studio 离线房后按 ~ 打开开发者控制台，粘贴并回车。瞄准和道具想长期生效，请保存预设。");
            StudioTheme.Put(filters, instructions, 13, 12, 625, 27);
            StudioTheme.Put(filters, StudioTheme.Label("搜索", 9, true), 14, 48, 38, 28);
            StudioTheme.Put(filters, search, 56, 49, 320, 26);
            category.Items.Add(All);
            category.Items.AddRange(Catalog().Select(entry => entry.Category).Distinct().Cast<object>().ToArray());
            category.SelectedIndex = 0;
            StudioTheme.Put(filters, category, 392, 48, 190, 29);
            search.AccessibleName = "按指令、用途或队伍搜索";
            StudioTheme.Stretch(filters, width => {
                instructions.Width = Math.Max(100, width - 26);
                category.Left = Math.Max(250, width - 206);
                search.Width = Math.Max(140, category.Left - 68);
            });

            results.Dock = DockStyle.Fill;
            results.BackColor = StudioTheme.Input;
            results.ForeColor = StudioTheme.Text;
            results.Font = StudioTheme.Type(9);
            results.OwnerDraw = true;
            results.Columns.Add(StudioLocale.Display("指令或队名"), 190);
            results.Columns.Add(StudioLocale.Display("这条指令会做什么"), 326);
            results.Columns.Add(StudioLocale.Display("分类"), 122);
            results.DrawColumnHeader += delegate(object sender, DrawListViewColumnHeaderEventArgs e)
            {
                using (var brush = new SolidBrush(StudioTheme.CardTop)) e.Graphics.FillRectangle(brush, e.Bounds);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, results.Font,
                    new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 16, e.Bounds.Height), StudioTheme.Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
            results.DrawItem += delegate { };
            results.DrawSubItem += delegate(object sender, DrawListViewSubItemEventArgs e)
            {
                Color back = e.Item.Selected ? StudioTheme.ControlHover : StudioTheme.Input;
                using (var brush = new SolidBrush(back)) e.Graphics.FillRectangle(brush, e.Bounds);
                TextRenderer.DrawText(e.Graphics, StudioLocale.Display(e.SubItem.Text), results.Font,
                    new Rectangle(e.Bounds.X + 10, e.Bounds.Y, e.Bounds.Width - 16, e.Bounds.Height),
                    StudioTheme.Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                using (var line = new Pen(StudioTheme.BorderSoft)) e.Graphics.DrawLine(line, e.Bounds.Left + 10, e.Bounds.Bottom - 1, e.Bounds.Right - 10, e.Bounds.Bottom - 1);
            };
            StudioTheme.StyleInput(results);
            listArea.Controls.Add(results);
            results.SizeChanged += delegate {
                results.Columns[1].Width = Math.Max(280, results.ClientSize.Width - 328);
            };
            StudioTheme.Put(detail, description, 13, 10, 580, 25);
            StudioTheme.Put(detail, commandText, 13, 40, 565, 49);
            StudioTheme.Put(detail, copy, 595, 40, 103, 34);
            StudioTheme.Put(detail, feedback, 13, 101, 600, 26);
            StudioTheme.Stretch(detail, width => {
                copy.Left = width - 116;
                commandText.Width = Math.Max(100, copy.Left - 22);
                description.Width = feedback.Width = Math.Max(100, width - 26);
            });
            search.TextChanged += delegate { Filter(); };
            category.SelectedIndexChanged += delegate { Filter(); };
            results.SelectedIndexChanged += delegate { ShowSelection(); };
            results.DoubleClick += delegate { CopySelection(); };
            copy.Click += delegate { CopySelection(); };
            Filter();
        }

        private void Filter()
        {
            string query = search.Text.Trim();
            string group = (string)category.SelectedItem;
            results.BeginUpdate();
            try
            {
                results.Items.Clear();
                foreach (var entry in Catalog())
                {
                    if (group != All && group != entry.Category) continue;
                    string haystack = entry.Name + " " + entry.Description + " " + entry.Command + " " + entry.Category;
                    if (haystack.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                        StudioLocale.Display(haystack).IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var row = new ListViewItem(StudioLocale.Display(entry.Name)) { Tag = entry };
                    row.SubItems.Add(StudioLocale.Display(entry.Description));
                    row.SubItems.Add(StudioLocale.Display(entry.Category));
                    results.Items.Add(row);
                }
                if (results.Items.Count != 0) results.Items[0].Selected = true;
            }
            finally { results.EndUpdate(); }
            ShowSelection();
        }

        private Entry Selection()
        {
            return results.SelectedItems.Count == 0 ? null : (Entry)results.SelectedItems[0].Tag;
        }

        private void ShowSelection()
        {
            Entry entry = Selection();
            description.Text = StudioLocale.Display(entry == null ? "没有找到符合条件的指令。" : entry.Description);
            commandText.Text = entry == null ? "" : entry.Command;
            copy.Enabled = entry != null;
            feedback.Text = StudioLocale.Display("找到 " + results.Items.Count + " 条指令");
        }

        private void CopySelection()
        {
            var entry = Selection();
            if (entry != null) CopyCommand(entry.Command, feedback);
        }

        internal static void CopyCommand(string command, Label feedback)
        {
            try
            {
                Clipboard.SetDataObject(command, true, 3, 60);
                feedback.Text = StudioLocale.Display("指令已复制。可以切回游戏粘贴。");
            }
            catch (ExternalException)
            {
                feedback.Text = StudioLocale.Display("剪贴板暂时不可用，请再试一次。");
            }
        }
    }

    internal sealed class StudioPresetsView : Panel
    {
        private static readonly string[] ItemKeys = StudioSettings.Keys
            .Concat(Enumerable.Range(1, 5).Select(n => "F" + n))
            .Concat(Enumerable.Range('A', 26).Select(n => ((char)n).ToString()))
            .Concat(Enumerable.Range(0, 10).Select(n => n.ToString())).ToArray();
        private static readonly KeyValuePair<int, string>[] Knives = ProfilesWindow.KnifeNames
            .OrderBy(item => item.Key).ToArray();
        private readonly ComboBox aim = Choice(), utility = Choice(), key = Choice();
        private readonly Dictionary<int, CheckBox> knives = new Dictionary<int, CheckBox>();
        private readonly Button save = StudioTheme.Button("保存预设", true);
        private readonly Label notice = StudioTheme.Help("");
        private readonly StudioStack stack = new StudioStack();
        private readonly string game;
        private readonly Func<bool> running;
        private bool loading, edited;

        internal event EventHandler Saved;

        internal StudioPresetsView(string gameDirectory, Func<bool> isRunning)
        {
            game = gameDirectory;
            running = isRunning;
            Controls.Add(stack);
            var footer = new StudioCard { Dock = DockStyle.Bottom, Height = 57 };
            Controls.Add(footer);
            StudioTheme.Put(footer, notice, 18, 20, 490, 36);
            StudioTheme.Put(footer, save, 540, 11, 118, 34);
            StudioTheme.Stretch(footer, width => {
                save.Left = width - 136;
                notice.Width = Math.Max(150, save.Left - 27);
            });
            save.Click += delegate { Save(); };
            var combat = stack.AddSection("瞄准与投掷物", "", 183);
            aim.Items.AddRange(new object[] { "混合选择", "优先瞄头", "优先瞄身体" });
            utility.Items.AddRange(new object[] { "关闭购买和脚本投掷", "较少", "正常", "较多", "最多" });
            AddParameter(combat, "AimMode", aim, 49);
            AddParameter(combat, "UtilityMode", utility, 111);

            var drops = stack.AddSection("按键发刀", "在离线房按绑定键，选中的刀会出现在准星指向的前方。适合试玩不同刀型或发给朋友。", 354);
            key.Items.AddRange(ItemKeys.Cast<object>().ToArray());
            StudioTheme.Put(drops, StudioTheme.Label("发刀按键", 10, true), 18, 97, 100, 30);
            StudioTheme.Put(drops, key, 118, 96, 123, 30);
            var selectAll = StudioTheme.Button("全选");
            var clear = StudioTheme.Button("清空");
            StudioTheme.Put(drops, selectAll, 252, 96, 70, 30);
            StudioTheme.Put(drops, clear, 329, 96, 70, 30);
            var keyHelp = StudioTheme.Help("清空后停用本预设的按键。选用已占用的键会覆盖 Studio 游戏内该键的动作。向队友要刀请去外观设置。");
            StudioTheme.Put(drops, keyHelp, 18, 137, 620, 34);
            for (int i = 0; i < Knives.Length; i++)
            {
                var knife = Knives[i];
                var check = new StudioCheckBox { Text = StudioLocale.Display(knife.Value) };
                knives.Add(knife.Key, check);
                StudioTheme.Put(drops, check, 18, 178 + (i / 4) * 31, 127, 28);
                check.CheckedChanged += delegate { MarkEdited(); };
            }
            StudioTheme.Stretch(drops, width => {
                keyHelp.Width = Math.Max(200, width - 36);
                int columnWidth = Math.Max(100, (width - 36) / 4);
                for (int i = 0; i < Knives.Length; i++)
                {
                    var check = knives[Knives[i].Key];
                    check.Left = 18 + (i % 4) * columnWidth;
                    check.Width = columnWidth - 5;
                }
            });
            selectAll.Click += delegate { foreach (var check in knives.Values) check.Checked = true; };
            clear.Click += delegate { foreach (var check in knives.Values) check.Checked = false; };
            foreach (var box in new[] { aim, utility, key }) box.SelectedIndexChanged += delegate { MarkEdited(); };

            BuildTeams();
            RefreshFromDisk();
        }

        private static ComboBox Choice() { return new StudioComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; }

        private static void AddParameter(StudioCard card, string parameter, ComboBox box, int top)
        {
            var item = TuningCatalog.Parameters.First(entry => entry.Key == parameter);
            StudioTheme.Put(card, StudioTheme.Label(item.Label, 10, true), 18, top, 430, 24);
            var detail = StudioTheme.Help(item.Detail);
            StudioTheme.Put(card, detail, 18, top + 25, 443, 30);
            StudioTheme.Put(card, box, 475, top + 8, 165, 31);
            StudioTheme.Stretch(card, width => {
                box.Left = Math.Max(280, width - 184);
                detail.Width = box.Left - 29;
            });
        }

        private void BuildTeams()
        {
            var card = stack.AddSection("职业队伍", "选择一支队伍和阵营，复制指令，回游戏控制台粘贴执行。", 178);
            var team = Choice();
            var side = Choice();
            var feedback = StudioTheme.Help("");
            var copy = StudioTheme.Button("复制队伍指令");
            var byTeam = StudioCommandsView.Catalog().Where(entry => entry.TeamSide != "")
                .GroupBy(entry => entry.Name.Substring(0, entry.Name.LastIndexOf(" · ", StringComparison.Ordinal))).ToArray();
            team.Items.AddRange(byTeam.Select(group => (object)group.Key).ToArray());
            side.Items.AddRange(new object[] { "警方（CT）", "匪方（T）" });
            team.SelectedIndex = 0;
            side.SelectedIndex = 0;
            StudioTheme.Put(card, team, 18, 96, 224, 31);
            StudioTheme.Put(card, side, 251, 96, 135, 31);
            StudioTheme.Put(card, copy, 398, 95, 134, 34);
            StudioTheme.Put(card, feedback, 18, 137, 520, 24);
            copy.Click += delegate {
                string selectedSide = side.SelectedIndex == 0 ? "警方" : "匪方";
                var action = byTeam[team.SelectedIndex].FirstOrDefault(entry => entry.TeamSide == selectedSide);
                if (action != null) StudioCommandsView.CopyCommand(action.Command, feedback);
            };
        }

        private void MarkEdited()
        {
            if (loading) return;
            edited = true;
            notice.Text = StudioLocale.Display("有未保存的修改。保存后下次启动生效。");
        }

        internal void RefreshFromDisk()
        {
            if (edited) return;
            var value = StudioSettings.Load(Path.Combine(game, StudioSettings.PathInGame));
            loading = true;
            try
            {
                aim.SelectedIndex = value.Value("AimMode");
                utility.SelectedIndex = value.Value("UtilityMode");
                key.SelectedItem = Array.IndexOf(ItemKeys, value.ItemDropKey) >= 0 ? value.ItemDropKey : "F8";
                foreach (var pair in knives) pair.Value.Checked = value.ItemDropKnives.Contains(pair.Key);
                notice.Text = StudioLocale.Display(!value.Allows("LongUtility")
                    ? "投掷规则已停用。可在设置的行为规则中恢复。" : "保存后下次启动 Studio 对局生效。");
            }
            finally { loading = false; }
        }

        internal void SetAvailability(bool available) { save.Enabled = available; }

        private void Save()
        {
            try
            {
                if (running()) throw new IOException("请先退出 CS2，再保存预设。");
                string settingsPath = Path.Combine(game, StudioSettings.PathInGame);
                var current = StudioSettings.Load(settingsPath);
                string selectedKey = (string)key.SelectedItem;
                var selected = knives.Where(pair => pair.Value.Checked).Select(pair => pair.Key).OrderBy(id => id).ToList();
                if (selected.Count > 0 && current.KnifeDrop && current.DropKey == selectedKey)
                    throw new IOException("这个键已用于向人机队友要刀，请选择另一个发刀按键。");
                current.Tuning["AimMode"] = aim.SelectedIndex;
                current.Tuning["UtilityMode"] = utility.SelectedIndex;
                current.ItemDropKey = selectedKey;
                current.ItemDropKnives = selected;
                StudioSettings.SaveFile(settingsPath, StudioSettings.Serialize(current));
                ProfilesWindow.WriteBind(game, current);
                edited = false;
                notice.Text = StudioLocale.Display("预设已保存。下次启动 Studio 对局生效。");
                if (Saved != null) Saved(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, StudioLocale.Display(ex.Message), StudioLocale.Display("预设保存失败"));
            }
        }

        internal static bool ItemDropUsesKey(StudioSettings settings, string key)
        {
            return key == settings.ItemDropKey && settings.ItemDropKnives != null &&
                Knives.Any(knife => settings.ItemDropKnives.Contains(knife.Key));
        }

        internal static string ItemDropBindings(StudioSettings settings)
        {
            var config = new StringBuilder();
            // The client's private game settings can remember earlier binds. Keep their aliases inert.
            for (int i = 0; i < ItemKeys.Length; i++) config.AppendFormat("alias studio_item_drop_{0} \"\"\n", i);
            int key = Array.IndexOf(ItemKeys, settings.ItemDropKey);
            if (key < 0 || settings.KnifeDrop && settings.DropKey == settings.ItemDropKey ||
                !ItemDropUsesKey(settings, settings.ItemDropKey)) return config.ToString();
            var commands = Knives.Where(knife => settings.ItemDropKnives.Contains(knife.Key))
                .Select(knife => "subclass_create " + knife.Key).ToArray();
            config.Append("mp_drop_knife_enable 1\n");
            config.AppendFormat("alias studio_item_drop_{0} \"{1}\"\n", key, string.Join(";", commands));
            config.AppendFormat("bind {0} \"studio_item_drop_{1}\"\n", ItemKeys[key], key);
            return config.ToString();
        }
    }
}
