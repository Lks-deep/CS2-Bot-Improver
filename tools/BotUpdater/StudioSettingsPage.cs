using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using System.Web.Script.Serialization;
using BotStudio;

namespace BotUpdater
{
    internal sealed class StudioLanguagePage : StudioStack
    {
        internal StudioLanguagePage(string path, Action matchRules, Action botRules)
        {
            var value = StudioLanguage.Load(path);
            var card = AddSection("语言", "软件界面下次打开时换语言。游戏语言只用于从 Studio 启动的独立 CS2。", 268);
            var display = new StudioComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            display.Items.AddRange(new object[] { "简体中文", "繁體中文", "English" });
            display.SelectedIndex = value.Interface == "tchinese" ? 1 : value.Interface == "english" ? 2 : 0;
            var game = new StudioComboBox { DropDownStyle = ComboBoxStyle.DropDownList, FormattingEnabled = true };
            game.Items.AddRange(StudioLanguage.GameNames.Cast<object>().ToArray());
            game.SelectedIndex = Math.Max(0, Array.IndexOf(StudioLanguage.GameCodes, value.Game));
            StudioTheme.Put(card, StudioTheme.Label("软件界面", 10, true), 18, 98, 150, 28);
            StudioTheme.Put(card, display, 190, 96, 260, 30);
            StudioTheme.Put(card, StudioTheme.Label("游戏菜单和文字", 10, true), 18, 141, 165, 28);
            StudioTheme.Put(card, game, 190, 139, 260, 30);
            var save = StudioTheme.Button("保存语言", true);
            var note = StudioTheme.Help("");
            StudioTheme.Put(card, save, 18, 190, 128, 36);
            StudioTheme.Put(card, note, 164, 196, 285, 42);
            save.Click += delegate
            {
                try
                {
                    value.Interface = display.SelectedIndex == 2 ? "english" : display.SelectedIndex == 1 ? "tchinese" : "schinese";
                    value.Game = StudioLanguage.GameCodes[game.SelectedIndex];
                    value.Save(path);
                    note.Text = "已保存。下次打开软件或启动独立游戏时生效。";
                }
                catch (Exception ex) { StudioLocale.Message(this, ex.Message, "语言保存失败"); }
            };

            var rules = AddSection("规则", "对局规则适用于房间里的所有人。人机行为规则只控制 Studio 给人机加的动作。", 156);
            var match = StudioTheme.Button("对局规则");
            var bots = StudioTheme.Button("人机行为规则");
            StudioTheme.Put(rules, match, 18, 98, 142, 36);
            StudioTheme.Put(rules, bots, 172, 98, 160, 36);
            match.Click += delegate { matchRules(); };
            bots.Click += delegate { botRules(); };
        }
    }

    internal sealed class StudioMatchRules : Panel
    {
        private sealed class Rule
        {
            internal readonly string Group, Key, Name, Help;
            internal readonly int Min, Max, Default;
            internal readonly Func<int, string> Format;

            internal Rule(string group, string key, string name, string help, int min, int max, int reset, Func<int, string> format = null)
            {
                Group = group; Key = key; Name = name; Help = help; Min = min; Max = max; Default = reset; Format = format;
            }
        }

        private sealed class Edit
        {
            internal readonly ComboBox Mode;
            internal readonly NumericUpDown Value;
            internal Edit(ComboBox mode, NumericUpDown value) { Mode = mode; Value = value; }
        }

        private static readonly Rule[] Options = {
            new Rule("回合节奏", "mp_freezetime", "开局倒计时（秒）", "每回合刚出生时要等多久才可以走。设为 0 就可以立刻出发。", 0, 60, 15),
            new Rule("回合节奏", "mp_roundtime", "每回合时间（秒）", "正式开打后，这回合可以打多久。炸弹安放后的时间单独算。", 15, 3600, 115,
                seconds => (seconds / 60m).ToString("0.0000", CultureInfo.InvariantCulture)),
            new Rule("回合节奏", "mp_maxrounds", "最多打几回合", "常规比赛最多打这么多回合。设为 0 表示不按回合数结束。", 0, 999, 24),
            new Rule("回合节奏", "mp_c4timer", "下包后多久爆炸（秒）", "炸弹放下后，警察有多少时间找到并拆掉它。", 10, 999, 50),
            new Rule("回合节奏", "mp_halftime", "打到一半交换阵营", "开启后，比赛打到半场时，警匪双方交换。", 0, 1, 1),
            new Rule("回合节奏", "mp_overtime_enable", "打平后加赛", "开启后，双方打平可以继续加时。", 0, 1, 1),
            new Rule("买枪与装备", "mp_startmoney", "开局给多少钱", "比赛或半场刚开始时每人拿到的钱，可以拿来买枪或道具。", 0, 65535, 800),
            new Rule("买枪与装备", "mp_maxmoney", "最多能存多少钱", "每人能存下来的钱的上限。超过上限的奖励留不下来。", 0, 65535, 16000),
            new Rule("买枪与装备", "mp_buytime", "开局能买多久（秒）", "每回合允许逛商店的时间。过了这个时间就买不了东西。", 0, 600, 20),
            new Rule("买枪与装备", "mp_free_armor", "出生时免费护甲", "可以自己买护甲，也可以出生就领防弹衣或防弹衣加头盔。", 0, 2, 0),
            new Rule("买枪与装备", "mp_buy_anywhere", "离开出生点也能买", "开启后，在购买时间内走到地图其他地方仍能买枪。", 0, 1, 0),
            new Rule("队伍与伤害", "mp_friendlyfire", "能否伤到队友", "开启后，枪弹和投掷物可能伤到同队的人。", 0, 1, 0),
            new Rule("队伍与伤害", "mp_solid_teammates", "允许踩队友上高处", "开启后可以踩着队友跳高。关闭后可以从队友身上穿过。", 0, 1, 0,
                enabled => enabled == 1 ? "2" : "0"),
            new Rule("队伍与伤害", "sv_enablebunnyhopping", "连续跳跃可保持速度", "开启后，落地马上再跳更容易保住速度。仍要自己按跳跃。", 0, 1, 0),
            new Rule("队伍与伤害", "inferno_damage", "燃烧伤害（%）", "火烧到人有多疼。100% 是游戏基准，50% 是一半，0% 不扣血。", 0, 10000, 50,
                percentage => (40m * percentage / 100).ToString("0.##", CultureInfo.InvariantCulture)),
            new Rule("队伍与伤害", "mp_autoteambalance", "自动让两边人数接近", "双方人数相差太多时，游戏可以调动队员平衡人数。", 0, 1, 0),
            new Rule("队伍与伤害", "mp_limitteams", "双方人数最多差多少", "差到这个人数时限制加入较多人一队。设为 0 表示不限。", 0, 20, 0)
        };

        private readonly Dictionary<Rule, Edit> controls = new Dictionary<Rule, Edit>();
        private readonly string game;
        private readonly Func<bool> running;
        private readonly Button save = StudioTheme.Button("保存对局规则", true);
        private readonly Label status = StudioTheme.Help("");
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

        private static string RulePath(string game) { return Path.Combine(game, "addons/counterstrikesharp/data/BotCrosshair/match-rules.json"); }
        private static string ConfigPath(string game) { return Path.Combine(game, "cfg", "botstudio_rules.cfg"); }

        internal StudioMatchRules(string gameDirectory, Func<bool> isRunning)
        {
            game = gameDirectory;
            running = isRunning;
            var stack = new StudioStack();
            var bar = new StudioCard { Dock = DockStyle.Bottom, Height = 56 };
            Controls.Add(stack);
            Controls.Add(bar);
            foreach (var group in Options.GroupBy(rule => rule.Group))
            {
                var card = stack.AddSection(group.Key, "", 47 + group.Count() * 58);
                int top = 44;
                foreach (var rule in group)
                {
                    var label = StudioTheme.Label(rule.Name, 10, true);
                    var help = StudioTheme.Help(rule.Help);
                    var mode = new StudioComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
                    mode.Items.Add("沿用游戏模式");
                    if (rule.Max == 1) mode.Items.AddRange(new object[] { "关闭", "开启" });
                    else if (rule.Key == "mp_free_armor")
                        mode.Items.AddRange(new object[] { "不送护甲", "只送防弹衣", "送防弹衣和头盔" });
                    else mode.Items.Add("自己设置");
                    var number = new StudioNumericUpDown { Minimum = rule.Min, Maximum = rule.Max, Value = rule.Default };
                    var separator = new Panel { BackColor = StudioTheme.Border };
                    StudioTheme.Put(card, label, 16, top, 250, 24);
                    StudioTheme.Put(card, help, 16, top + 25, 330, 31);
                    StudioTheme.Put(card, mode, 0, top + 9, 140, 28);
                    StudioTheme.Put(card, number, 0, top + 9, 76, 28);
                    StudioTheme.Put(card, separator, 16, top + 55, 350, 1);
                    bool numeric = mode.Items.Count == 2;
                    number.Visible = numeric;
                    mode.SelectedIndexChanged += delegate { number.Enabled = numeric && mode.SelectedIndex == 1; };
                    StudioTheme.Stretch(card, width =>
                    {
                        mode.Left = width - (numeric ? 248 : 174);
                        number.Left = width - 91;
                        mode.Width = numeric ? 146 : 158;
                        help.Width = Math.Max(1, mode.Left - 26);
                        separator.Width = Math.Max(1, width - 32);
                    });
                    controls.Add(rule, new Edit(mode, number));
                    top += 58;
                }
            }
            var reset = StudioTheme.Button("全部沿用默认");
            StudioTheme.Put(bar, status, 16, 13, 270, 38);
            StudioTheme.Put(bar, reset, 0, 10, 127, 36);
            StudioTheme.Put(bar, save, 0, 10, 135, 36);
            StudioTheme.Stretch(bar, w => { save.Left = w - 146; reset.Left = w - 284; status.Width = Math.Max(1, w - 312); });
            reset.Click += delegate
            {
                foreach (var edit in controls.Values) edit.Mode.SelectedIndex = 0;
                status.Text = "点击保存后，各项恢复当前游戏模式的默认规则。";
            };
            save.Click += delegate { Save(); };
            LoadRules();
        }

        private static Dictionary<string, int> Read(string game)
        {
            string path = RulePath(game);
            return File.Exists(path) ? Json.Deserialize<Dictionary<string, int>>(File.ReadAllText(path)) ??
                new Dictionary<string, int>() : new Dictionary<string, int>();
        }

        private void LoadRules()
        {
            var values = Read(game);
            foreach (var pair in controls)
            {
                var rule = pair.Key;
                var edit = pair.Value;
                int value;
                bool use = values.TryGetValue(rule.Key, out value) && value >= rule.Min && value <= rule.Max;
                edit.Value.Value = use ? value : rule.Default;
                edit.Mode.SelectedIndex = !use ? 0 : edit.Mode.Items.Count == 2 ? 1 : value + 1;
            }
        }

        private void Save()
        {
            try
            {
                if (running()) throw new IOException("请先完全退出 CS2。");
                var values = Read(game);
                foreach (var pair in controls)
                {
                    var edit = pair.Value;
                    int selection = edit.Mode.SelectedIndex;
                    if (selection == 0) values.Remove(pair.Key.Key);
                    else values[pair.Key.Key] = edit.Mode.Items.Count == 2 ? (int)edit.Value.Value : selection - 1;
                }
                StudioSettings.SaveFile(RulePath(game), Json.Serialize(values));
                status.Text = "已保存，下次从 Studio 启动并进入地图时生效。";
            }
            catch (Exception ex) { StudioLocale.Message(this, ex.Message, "对局规则保存失败"); }
        }

        internal void SetAvailability(bool ready) { save.Enabled = ready && !running(); }

        internal static void WriteConfig(string game)
        {
            string path = ConfigPath(game);
            var values = Read(game);
            var lines = new List<string>();
            bool needsPhysicsSettings = false;
            foreach (var rule in Options)
            {
                int value;
                if (!values.TryGetValue(rule.Key, out value) || value < rule.Min || value > rule.Max) continue;
                string argument = rule.Format == null ? value.ToString(CultureInfo.InvariantCulture) : rule.Format(value);
                lines.Add(rule.Key + " " + argument);
                needsPhysicsSettings |= rule.Key == "sv_enablebunnyhopping" || rule.Key == "inferno_damage";
                if (rule.Key == "mp_roundtime")
                {
                    lines.Add("mp_roundtime_defuse " + argument);
                    lines.Add("mp_roundtime_hostage " + argument);
                }
                else if (rule.Key == "inferno_damage") lines.Add("inferno_damage_ct " + argument);
            }
            if (needsPhysicsSettings) lines.Insert(0, "sv_cheats 1");
            if (lines.Count == 0) File.Delete(path);
            else StudioSettings.SaveFile(path, string.Join("\n", lines) + "\n");
        }
    }
}
