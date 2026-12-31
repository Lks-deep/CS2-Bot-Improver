using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using BotStudio;

namespace BotUpdater
{
    internal sealed class ProfilesWindow : Panel
    {
        internal static readonly IReadOnlyDictionary<int, string> KnifeNames = new Dictionary<int, string> {
            {500,"刺刀"},{503,"经典刀"},{505,"折叠刀"},{506,"穿肠刀"},{507,"爪子刀"},{508,"M9 刺刀"},
            {509,"猎杀者匕首"},{512,"弯刀"},{514,"鲍伊猎刀"},{515,"蝴蝶刀"},{516,"暗影双匕"},
            {517,"系绳匕首"},{518,"求生匕首"},{519,"熊刀"},{520,"折刀"},{521,"流浪者匕首"},{522,"短剑"},
            {523,"锯齿爪刀"},{525,"骷髅匕首"},{526,"廓尔喀刀"}
        };
        private static readonly IReadOnlyDictionary<string, string> WeaponNames = new Dictionary<string, string> {
            {"deagle","沙漠之鹰"},{"elite","双持贝瑞塔"},{"fiveseven","五七手枪"},{"glock","格洛克 18 型"},
            {"ak47","AK-47"},{"aug","AUG"},{"awp","AWP"},{"famas","法玛斯"},{"g3sg1","G3SG1"},
            {"galilar","加利尔 AR"},{"m249","M249"},{"m4a1","M4A4"},{"mac10","MAC-10"},{"p90","P90"},
            {"mp5sd","MP5-SD"},{"ump45","UMP-45"},{"xm1014","XM1014"},{"bizon","PP-野牛"},{"mag7","MAG-7"},
            {"negev","内格夫"},{"sawedoff","截短霰弹枪"},{"tec9","Tec-9"},{"taser","宙斯 X27"},{"hkp2000","P2000"},
            {"mp7","MP7"},{"mp9","MP9"},{"nova","新星"},{"p250","P250"},{"scar20","SCAR-20"},
            {"sg556","SG 553"},{"ssg08","SSG 08"},{"m4a1_silencer","M4A1 消音版"},{"usp_silencer","USP 消音版"},
            {"cz75a","CZ75 自动手枪"},{"revolver","R8 左轮手枪"}
        };
        private static string WeaponLabel(string designerName)
        {
            string id = designerName.Replace("weapon_", "").ToLowerInvariant();
            string name;
            return StudioLocale.Display(WeaponNames.TryGetValue(id, out name) ? name : designerName.Replace("weapon_", "").ToUpperInvariant());
        }
        private static string RarityLabel(string rarity)
        {
            switch (rarity)
            {
                case "consumer": return StudioLocale.Display("消费级");
                case "industrial": return StudioLocale.Display("工业级");
                case "milSpec": return StudioLocale.Display("军规级");
                case "restricted": return StudioLocale.Display("受限");
                case "classified": return StudioLocale.Display("保密");
                case "covert": return StudioLocale.Display("隐秘");
                case "contraband": return StudioLocale.Display("违禁");
                default: return rarity;
            }
        }
        private sealed class Option
        {
            public int Id;
            public string Label;
            public Option(int id, string label) { Id = id; Label = label; }
            public override string ToString() { return Label; }
        }
        private sealed class PaintGroup
        {
            public Option Item;
            public List<Option> Paints;
        }
        private readonly string game;
        private readonly Func<bool> running;
        private readonly bool playerMode;
        private readonly StudioSettings value;
        private readonly ToolTip help = new ToolTip();
        private readonly Button save = StudioTheme.Button("保存设置", true);
        private readonly Label notice = StudioTheme.Help("修改后点击保存，下次启动游戏生效。");
        private bool savedWarmup;
        private readonly List<PaintGroup> knives, gloves, weapons;
        private readonly List<int> music;
        private readonly ComboBox profiles = Combo(), knife = Combo(), knifePaint = Combo(), glove = Combo(), glovePaint = Combo();
        private readonly ComboBox weapon = Combo(), weaponPaint = Combo(), musicKit = Combo(), key = Combo();
        private readonly ComboBox charm = Combo();
        private readonly TextBox stickers = new TextBox();
        private readonly CheckBox noStickers = new StudioCheckBox { Text = "无贴纸" };
        private readonly HashSet<int> stickerIds;
        private readonly TextBox name = new TextBox(), crosshair = new TextBox();
        private readonly ComboBox agentT = Combo(), agentCT = Combo();
        private readonly CheckBox gift = new StudioCheckBox { Text = "按键向队友要刀" }, warmup = new StudioCheckBox { Text = "开局准备时做小动作" },
            inspect = new StudioCheckBox { Text = "偶尔按 F 检视刀具" }, peeks = new StudioCheckBox { Text = "允许横拉、蹲拉和小身位试探" },
            spin = new StudioCheckBox { Text = "持刀迎面遇敌时旋转跳" }, run = new StudioCheckBox { Text = "安全时切刀跑得更快" };
        private const string PlayerLabel = "玩家（本机房主）";
        private readonly CheckBox playerSkins = new StudioCheckBox { Text = "启用我的饰品（本机房）" };
        private readonly CheckBox defaultWeapons = new StudioCheckBox { Text = "未设置的枪用默认外观" };
        private const string NoneLabel = "无（游戏默认）";
        private readonly ListBox weaponList = new StudioChoiceListBox();
        private Loadout editing;
        private bool loading;

        private static ComboBox Combo() { return new StudioComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; }
        private static int Id(ComboBox box) { var option = box.SelectedItem as Option; return option == null ? 0 : option.Id; }
        private static void Choose(ComboBox box, int id)
        {
            for (int i = 0; i < box.Items.Count; i++)
                if (((Option)box.Items[i]).Id == id) { box.SelectedIndex = i; return; }
            if (box.Items.Count > 0) box.SelectedIndex = 0;
        }
        private static int Num(Dictionary<string, object> item, string key) { return Convert.ToInt32(item[key]); }
        private static Dictionary<string, object> Row(object obj) { return (Dictionary<string, object>)obj; }
        private static IEnumerable<Dictionary<string, object>> Rows(object obj) { return ((IEnumerable)obj).Cast<object>().Select(Row); }
        private static string LabelFor(Dictionary<string, object> labels, string group, int id, string fallback)
        {
            object section, name;
            if (labels.TryGetValue(group, out section) && Row(section).TryGetValue(id.ToString(), out name))
                return name.ToString();
            return fallback;
        }
        private static void FillAgents(ComboBox combo, Dictionary<string, object> labels, string team)
        {
            combo.Items.Add(new Option(0, "随机"));
            combo.Items.Add(new Option(Loadout.None, NoneLabel));
            object section;
            if (labels.TryGetValue(team, out section))
                foreach (var pair in Row(section)) combo.Items.Add(new Option(int.Parse(pair.Key), pair.Value.ToString()));
        }

        public ProfilesWindow(string gameDirectory, Func<bool> isRunning, bool player = false)
        {
            game = gameDirectory; running = isRunning; playerMode = player;
            value = StudioSettings.Load(Path.Combine(game, StudioSettings.PathInGame));
            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var cat = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(game,
                "addons/counterstrikesharp/plugins/BotRandomizer/cosmetic_catalog.json")));
            var labelsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                StudioLocale.English ? "catalog-labels-en.json" : "catalog-labels.json");
            if (!File.Exists(labelsPath)) labelsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "catalog-labels.json");
            var labels = File.Exists(labelsPath) ? json.Deserialize<Dictionary<string, object>>(File.ReadAllText(labelsPath)) :
                new Dictionary<string, object>();
            var gloveNames = new Dictionary<int, string> {
                {4725,"裹手"},{5027,"血猎手套"},{5030,"运动手套"},{5031,"驾驶手套"},
                {5032,"手部缠带"},{5033,"摩托手套"},{5034,"专业手套"},{5035,"九头蛇手套"}
            };
            knives = Rows(cat["knives"]).Select(row => new PaintGroup {
                Item = new Option(Num(row,"defIndex"), StudioLocale.Display(KnifeNames[Num(row,"defIndex")])),
                Paints = Rows(row["paints"]).Select(p => new Option(Num(p,"paintKit"),
                    LabelFor(labels,"Paints",Num(p,"paintKit"),p["finish"].ToString()))).ToList()
            }).ToList();
            gloves = Rows(cat["gloves"]).GroupBy(r => Num(r,"defIndex")).Select(g => new PaintGroup {
                Item = new Option(g.Key, StudioLocale.Display(gloveNames.ContainsKey(g.Key) ? gloveNames[g.Key] : "手套 " + g.Key)),
                Paints = g.Select(p => new Option(Num(p,"paintKit"), LabelFor(labels,"Paints",Num(p,"paintKit"),"涂装 #" + p["paintKit"]))).ToList()
            }).ToList();
            weapons = Rows(cat["weapons"]).Select(row => new PaintGroup {
                Item = new Option(Num(row,"defIndex"), WeaponLabel(row["designerName"].ToString())),
                Paints = Rows(row["paints"]).Select(p => new Option(Num(p,"paintKit"),
                    LabelFor(labels,"Paints",Num(p,"paintKit"),StudioLocale.Display("涂装")) + "  ·  " + RarityLabel(p["rarity"].ToString()))).ToList()
            }).OrderBy(g=>g.Item.Label).ToList();
            music = ((IEnumerable)cat["musicKits"]).Cast<object>().Select(Convert.ToInt32).ToList();
            stickerIds = new HashSet<int>(Rows(cat["stickerKits"]).Select(row => Num(row,"defIndex")));

            Font = StudioTheme.Type(10);
            BackColor = StudioTheme.Canvas; ForeColor = StudioTheme.Text;
            BuildLayout();
            playerSkins.Checked = value.LocalPlayerSkins;
            playerSkins.CheckedChanged += delegate { UpdateSaveLabel(); };
            FillGroups(knife,knives); FillGroups(glove,gloves); foreach(var group in weapons) weapon.Items.Add(group.Item);
            weapon.SelectedIndex = 0;
            FillPaint(weaponPaint,weapons,Id(weapon));
            musicKit.Items.Add(new Option(0,"随机")); musicKit.Items.Add(new Option(Loadout.None, NoneLabel)); foreach(int id in music) musicKit.Items.Add(new Option(id,LabelFor(labels,"Music",id,"音乐盒 #"+id)));
            FillAgents(agentT,labels,"AgentT"); FillAgents(agentCT,labels,"AgentCT");
            charm.Items.Add(new Option(-1,"随机")); charm.Items.Add(new Option(0,"无（默认无挂件）"));
            foreach(int id in ((IEnumerable)cat["keychainDefinitions"]).Cast<object>().Select(Convert.ToInt32))
                charm.Items.Add(new Option(id,LabelFor(labels,"Keychains",id,StudioLocale.Display("挂件"))));
            key.Items.AddRange(StudioSettings.Keys);
            defaultWeapons.CheckedChanged += delegate { if (editing != null) SelectWeaponPaint(); };
            weaponPaint.SelectedIndexChanged += delegate {
                charm.Enabled = noStickers.Enabled = Id(weaponPaint) != Loadout.None;
                stickers.Enabled = noStickers.Enabled && !noStickers.Checked;
            };
            noStickers.CheckedChanged += delegate { stickers.Enabled = noStickers.Enabled && !noStickers.Checked; };
            weaponList.SelectedIndexChanged += delegate {
                var item = weaponList.SelectedItem as Option;
                if (item != null) Choose(weapon,item.Id);
            };
            knife.SelectedIndexChanged += delegate {
                FillPaint(knifePaint,knives,Id(knife));
                knifePaint.Enabled = Id(knife) != Loadout.None;
            };
            glove.SelectedIndexChanged += delegate {
                FillPaint(glovePaint,gloves,Id(glove));
                glovePaint.Enabled = Id(glove) != Loadout.None;
            };
            weapon.SelectedIndexChanged += delegate { FillPaint(weaponPaint,weapons,Id(weapon)); if (editing != null) SelectWeaponPaint(); };
            profiles.SelectedIndexChanged += delegate {
                if (!loading) SwitchProfile();
            };
            save.Click += delegate { Save(); };
            gift.Checked=value.KnifeDrop; warmup.Checked=value.Warmup; inspect.Checked=value.Inspect; peeks.Checked=value.Peeks;
            spin.Checked=value.SpinJump; run.Checked=value.RunWithKnife; key.SelectedItem=value.DropKey;
            savedWarmup = value.Warmup;
            if (playerMode) ReadProfile(); else RefreshProfiles(null);
            UpdateSaveLabel();
        }

        private void BuildLayout()
        {
            var stack = new StudioStack();
            var footer = new StudioCard { Dock = DockStyle.Bottom, Height = 49 };
            StudioTheme.Put(footer, notice, 16, 13, 300, 30);
            StudioTheme.Put(footer, save, 0, 7, 158, 35);
            StudioTheme.Stretch(footer, w => { save.Left = w - 174; notice.Width = Math.Max(1, w - 206); });
            Controls.Add(stack);
            Controls.Add(footer);
            if (playerMode)
            {
                var playerCard = stack.AddSection("我的外观", "开启后，你进入 Studio 人机房会使用下方挑好的外观。", 138);
                StudioTheme.Put(playerCard, playerSkins, 18, 96, 340, 27);
            }
            else
            {
                var profileCard = stack.AddSection("为谁设置外观", "没有单独档案的人机使用全局外观。要给某个人机单独设置，请用他在游戏里的名字新建档案。", 204);
                FieldPair(profileCard, 96, "正在编辑的档案", profiles, "新档案使用的人机名字", name,
                    "选择所有人机共用的外观，或选择一个名字单独编辑。",
                    "输入游戏里显示的人机名，比如 donk，再点新建档案。");
                var add = StudioTheme.Button("新建档案");
                var delete = StudioTheme.Button("删除档案");
                StudioTheme.Put(profileCard, add, 0, 158, 110, 32);
                StudioTheme.Put(profileCard, delete, 0, 158, 110, 32);
                add.Click += delegate { CreateProfile(); };
                delete.Click += delegate { DeleteProfile(); };
                StudioTheme.Stretch(profileCard, w => { delete.Left = w - 128; add.Left = w - 246; });
            }

            var appearance = stack.AddSection("刀、手套与角色外观",
                "随机会从可用外观里抽选。无（游戏默认）使用 CS2 原有的样式。", playerMode ? 340 : 376);
            FieldPair(appearance, 96, "刀的样式", knife, "刀的颜色和花纹", knifePaint,
                "决定拿在手上的刀长什么样。", "先选刀的样式，再从该款刀可用的花纹里挑选。");
            FieldPair(appearance, 154, "手套款式", glove, "手套的颜色和花纹", glovePaint,
                "决定手上戴哪款手套。", "先选手套款式，再从这款手套可用的花纹里挑选。");
            FieldPair(appearance, 212, "进攻方角色（匪方探员）", agentT, "防守方角色（警方探员）", agentCT,
                "决定加入进攻方时，人物的衣服和外观。", "决定加入防守方时，人物的衣服和外观。");
            FieldPair(appearance, 270, "音乐盒", musicKit, playerMode ? null : "人机准星分享码", playerMode ? null : crosshair,
                "更换游戏里使用的音乐，例如回合最佳玩家的音乐。", "准星是屏幕中央帮助瞄准的小记号。");
            if (!playerMode)
            {
                var share = StudioTheme.Help("在 CS2 的准星设置里复制 CSGO 开头的分享码。留空就用游戏准星。");
                StudioTheme.Put(appearance, share, 18, 328, 340, 28);
                StudioTheme.Stretch(appearance, w => share.Width = w - 36);
            }

            var inventory = stack.AddSection("每把枪的外观", "先选一把枪，再选皮肤、贴纸和挂件。点「应用武器设置」把这把枪加到下面的清单。", 446);
            FieldPair(inventory, 96, "要修改哪把枪", weapon, "枪的颜色和花纹", weaponPaint,
                "清单里的设置只会改这一把枪。", "选无（游戏默认）会使用原有外观，也不会给这把枪加贴纸和挂件。");
            FieldPair(inventory, 154, "贴纸编号（最多五个）", stickers, "挂在枪上的小饰物", charm,
                "填贴纸的数字编号，用英文逗号分开。", "可以指定一件挂饰、随机选，或选择不挂。");
            StudioTheme.Put(inventory, noStickers, 18, 210, 120, 28);
            var applyWeapon = StudioTheme.Button("应用武器设置", true);
            StudioTheme.Put(inventory, applyWeapon, 0, 208, 150, 32);
            applyWeapon.Click += delegate { SetWeapon(); };
            var stickerHelp = StudioTheme.Help("贴纸编号用英文逗号分隔。留空会随机挑，勾选无贴纸就一张也不贴。");
            StudioTheme.Put(inventory, stickerHelp, 18, 242, 300, 22);
            StudioTheme.Put(inventory, weaponList, 18, 268, 280, 84);
            var remove = StudioTheme.Button("移除选中设置");
            StudioTheme.Put(inventory, remove, 0, 360, 142, 32);
            remove.Click += delegate { RemoveWeapon(); };
            StudioTheme.Put(inventory, defaultWeapons, 18, 362, 270, 28);
            help.SetToolTip(defaultWeapons, StudioLocale.Display("给没单独设置过的枪使用默认外观。取消勾选时，这些枪会随机选外观。"));
            var random = StudioTheme.Button("全档案随机");
            var defaults = StudioTheme.Button("全档案默认");
            StudioTheme.Put(inventory, random, 0, 402, 110, 30);
            StudioTheme.Put(inventory, defaults, 0, 402, 110, 30);
            help.SetToolTip(random, StudioLocale.Display("清空当前档案里为各把枪单独设置的外观，把刀、枪、手套、角色和音乐盒改成随机。"));
            help.SetToolTip(defaults, StudioLocale.Display("清空当前档案里为各把枪单独设置的外观，把刀、枪、手套、角色和音乐盒改回游戏默认。"));
            random.Click += delegate { ResetAppearance(false); };
            defaults.Click += delegate { ResetAppearance(true); };
            StudioTheme.Stretch(inventory, w => {
                applyWeapon.Left = w - 168; remove.Left = w - 160;
                stickerHelp.Width = weaponList.Width = w - 36;
                defaults.Left = w - 128; random.Left = w - 246;
            });

            if (!playerMode)
            {
                var actions = stack.AddSection("所有人机的动作开关", "这些开关同时适用于所有人机。每种动作的触发条件可以在「人机行为规则」中查看。", 306);
                SwitchRow(actions, run, 96, "安全时拿刀赶路，接近危险位置后切回枪。");
                SwitchRow(actions, peeks, 136, "在适合的位置侧身看一眼，再退回来，也可以下蹲试探。");
                SwitchRow(actions, warmup, 176, "开局倒计时里，少量人机会转头、看队友、切换枪刀或蹲一下。");
                SwitchRow(actions, spin, 216, "拿刀赶路时突然撞见近处敌人，有枪可切才可能转身跳。");
                SwitchRow(actions, inspect, 256, "拿着刀时偶尔按检视键，转一下手里的刀看看。");

                var request = stack.AddSection("按键向队友要刀",
                    "用准星对准附近的人机队友再按键，会掉落一把他的同款刀。", 174);
                StudioTheme.Put(request, gift, 18, 96, 220, 28);
                StudioTheme.Put(request, key, 18, 128, 140, 30);
                key.AccessibleName = "向队友要刀的按键";
                var randomKey = StudioTheme.Button("随机按键");
                StudioTheme.Put(request, randomKey, 166, 126, 108, 32);
                randomKey.Click += delegate { key.SelectedIndex = new Random().Next(key.Items.Count); };
            }
        }

        private void FieldPair(Control card, int y, string leftTitle, Control left, string rightTitle, Control right,
            string leftHelp, string rightHelp)
        {
            var l = StudioTheme.Label(leftTitle, 9, true);
            StudioTheme.Put(card, l, 18, y, 220, 20);
            StudioTheme.Put(card, left, 18, y + 22, 240, 30);
            left.AccessibleName = StudioLocale.Display(leftTitle);
            left.AccessibleDescription = StudioLocale.Display(leftHelp);
            help.SetToolTip(left, left.AccessibleDescription);
            Label r = null;
            if (right != null)
            {
                r = StudioTheme.Label(rightTitle, 9, true);
                StudioTheme.Put(card, r, 280, y, 240, 20);
                StudioTheme.Put(card, right, 280, y + 22, 240, 30);
                right.AccessibleName = StudioLocale.Display(rightTitle);
                right.AccessibleDescription = StudioLocale.Display(rightHelp);
                help.SetToolTip(right, right.AccessibleDescription);
            }
            StudioTheme.Stretch(card, w => {
                int width = Math.Max(80, (w - 52) / 2);
                l.Width = left.Width = width;
                if (right != null) { r.Left = right.Left = 34 + width; r.Width = right.Width = width; }
            });
        }

        private static void SwitchRow(Control card, CheckBox check, int y, string description)
        {
            StudioTheme.Put(card, check, 18, y, 252, 27);
            var help = StudioTheme.Help(description);
            StudioTheme.Put(card, help, 278, y + 6, 300, 25);
            StudioTheme.Stretch(card, w => help.Width = Math.Max(1, w - 296));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) help.Dispose();
            base.Dispose(disposing);
        }
        private static void FillGroups(ComboBox combo,List<PaintGroup> groups)
        {
            combo.Items.Add(new Option(0,"随机")); combo.Items.Add(new Option(Loadout.None, NoneLabel)); foreach(var group in groups) combo.Items.Add(group.Item);
        }
        private static void FillPaint(ComboBox combo,List<PaintGroup> groups,int id)
        {
            combo.Items.Clear();
            combo.Items.Add(new Option(0,"随机涂装"));
            combo.Items.Add(new Option(Loadout.None, NoneLabel));
            var group=groups.FirstOrDefault(g=>g.Item.Id==id);
            if(group!=null) foreach(var paint in group.Paints) combo.Items.Add(paint);
            combo.SelectedIndex=0;
        }
        private void Commit()
        {
            if(editing==null) return;
            editing.DefaultWeapons = defaultWeapons.Checked;
            editing.Knife=Id(knife); editing.KnifePaint=Id(knifePaint);
            editing.Glove=Id(glove); editing.GlovePaint=Id(glovePaint);
            editing.Music=Id(musicKit); editing.AgentT=Id(agentT); editing.AgentCT=Id(agentCT);
            editing.Crosshair=crosshair.Text.Trim();
        }
        private void RefreshProfiles(string selected)
        {
            loading=true;
            profiles.Items.Clear(); profiles.Items.Add("全局（所有未指定人机）");
            foreach(string profile in value.Profiles.Keys.OrderBy(x=>x)) profiles.Items.Add(profile);
            profiles.SelectedIndex=selected==null?0:profiles.Items.IndexOf(selected);
            loading=false;
            ReadProfile();
        }
        private void SwitchProfile() { Commit(); ReadProfile(); }
        private void ReadProfile()
        {
            editing=playerMode?value.LocalPlayer:profiles.SelectedIndex<=0?value.Defaults:value.Profiles[profiles.SelectedItem.ToString()];
            defaultWeapons.Checked = editing.DefaultWeapons;
            Choose(knife,editing.Knife); FillPaint(knifePaint,knives,Id(knife)); Choose(knifePaint,editing.KnifePaint);
            Choose(glove,editing.Glove); FillPaint(glovePaint,gloves,Id(glove)); Choose(glovePaint,editing.GlovePaint);
            Choose(musicKit,editing.Music); Choose(agentT,editing.AgentT); Choose(agentCT,editing.AgentCT);
            crosshair.Text=editing.Crosshair??"";
            SelectWeaponPaint(); FillWeaponList();
        }
        private void ResetAppearance(bool defaults)
        {
            int choice = defaults ? Loadout.None : 0;
            editing.Knife = editing.Glove = editing.Music = editing.AgentT = editing.AgentCT = choice;
            editing.KnifePaint = editing.GlovePaint = choice;
            editing.DefaultWeapons = defaults;
            editing.Weapons.Clear();
            editing.Stickers.Clear();
            editing.Charms.Clear();
            editing.Crosshair = crosshair.Text.Trim();
            if (playerMode) playerSkins.Checked = true;
            ReadProfile();
        }

        private void CreateProfile()
        {
            string n=name.Text.Trim();
            if(n.Length==0||n.Length>64||value.Profiles.ContainsKey(n)||n==PlayerLabel||n=="全局（所有未指定人机）") {StudioLocale.Message(this,"输入一个新的游戏内机器人名字。");return;}
            Commit();
            value.Profiles.Add(n,new Loadout());
            RefreshProfiles(n); name.Clear();
        }
        private void DeleteProfile()
        {
            if(profiles.SelectedIndex<=0) return;
            value.Profiles.Remove(profiles.SelectedItem.ToString()); editing=null; RefreshProfiles(null);
        }
        private void SelectWeaponPaint()
        {
            string key=Id(weapon).ToString();
            int p; if(!editing.Weapons.TryGetValue(key,out p)) p=defaultWeapons.Checked ? Loadout.None : 0;
            Choose(weaponPaint,p);
            List<int> list;
            bool hasStickers = editing.Stickers.TryGetValue(key,out list);
            noStickers.Checked = hasStickers && list.Count == 0;
            stickers.Text = hasStickers ? string.Join(",",list) : "";
            charm.Enabled = noStickers.Enabled = p != Loadout.None;
            stickers.Enabled = noStickers.Enabled && !noStickers.Checked;
            int c; Choose(charm,editing.Charms.TryGetValue(key,out c)?c:-1);
        }
        private void SetWeapon()
        {
            int w=Id(weapon),p=Id(weaponPaint); if(w<=0) return;
            var list=new List<int>();
            if(p != Loadout.None && !noStickers.Checked && stickers.Text.Trim()!=""&&stickers.Text.Trim()!="0")
            {
                foreach(var s in stickers.Text.Split(','))
                {
                    int id;
                    if(!int.TryParse(s.Trim(),out id)||!stickerIds.Contains(id)||list.Count==5)
                    { StudioLocale.Message(this,"请输入最多 5 个有效贴纸编号，以英文逗号分隔。"); return; }
                    list.Add(id);
                }
            }
            string key=w.ToString();
            if (p == Loadout.None)
            {
                editing.Weapons[key] = Loadout.None;
                editing.Stickers.Remove(key);
                editing.Charms.Remove(key);
                SelectWeaponPaint();
                FillWeaponList();
                return;
            }
            if(p>0 || defaultWeapons.Checked) editing.Weapons[key]=p; else editing.Weapons.Remove(key);
            if(noStickers.Checked || stickers.Text.Trim()!="") editing.Stickers[key]=list; else editing.Stickers.Remove(key);
            if(Id(charm)>=0) editing.Charms[key]=Id(charm); else editing.Charms.Remove(key);
            FillWeaponList();
        }
        private void FillWeaponList()
        {
            weaponList.Items.Clear();
            foreach(string key in editing.Weapons.Keys.Concat(editing.Stickers.Keys).Concat(editing.Charms.Keys).Distinct())
            {
                int id; if(!int.TryParse(key,out id)) continue;
                var group=weapons.FirstOrDefault(g=>g.Item.Id==id);
                int p; editing.Weapons.TryGetValue(key,out p);
                var paint=group==null?null:group.Paints.FirstOrDefault(item=>item.Id==p);
                var description=(group==null?key:group.Item.Label)+"  ·  "+(p==Loadout.None ? NoneLabel : paint==null?"随机涂装":paint.Label);
                if(editing.Stickers.ContainsKey(key)) description+="  ·  贴纸 "+editing.Stickers[key].Count;
                if(editing.Charms.ContainsKey(key)) description+=editing.Charms[key]==0 ? "  ·  无挂件" : "  ·  挂件 #"+editing.Charms[key];
                weaponList.Items.Add(new Option(id,StudioLocale.Display(description)));
            }
        }
        private void RemoveWeapon()
        {
            var selected=weaponList.SelectedItem as Option; if(selected==null)return;
            string key=selected.Id.ToString();
            editing.Weapons.Remove(key); editing.Stickers.Remove(key); editing.Charms.Remove(key); FillWeaponList(); SelectWeaponPaint();
        }
        private void Save()
        {
            try
            {
                if(running()) throw new IOException("请先退出 CS2。");
                Commit();
                if(!StudioSettings.ValidCrosshair(value.Defaults.Crosshair)||value.Profiles.Values.Any(p=>!StudioSettings.ValidCrosshair(p.Crosshair)))
                    throw new InvalidDataException("准星分享码格式不正确。");
                string path = Path.Combine(game, StudioSettings.PathInGame);
                var current = StudioSettings.Load(path);
                if (playerMode)
                {
                    current.LocalPlayer = value.LocalPlayer;
                    current.LocalPlayerSkins = playerSkins.Checked;
                }
                else
                {
                    current.Defaults = value.Defaults;
                    current.Profiles = value.Profiles;
                    current.KnifeDrop = gift.Checked;
                    if (warmup.Checked != savedWarmup) current.Warmup = warmup.Checked;
                    current.Inspect = inspect.Checked;
                    current.Peeks = peeks.Checked;
                    current.SpinJump = spin.Checked;
                    current.RunWithKnife = run.Checked;
                    current.DropKey = key.SelectedItem.ToString();
                    if (current.KnifeDrop && StudioPresetsView.ItemDropUsesKey(current, current.DropKey))
                        throw new IOException("这个键已用于按键发刀，请为向队友要刀选择另一个按键。");
                }
                StudioSettings.SaveFile(path,StudioSettings.Serialize(current));
                WriteBind(game,current);
                savedWarmup = current.Warmup;
                warmup.Checked = savedWarmup;
                notice.Text = "已保存。下次启动游戏生效。";
            }
            catch(Exception ex) {StudioLocale.Message(this,ex.Message,"设置保存失败");}
        }
        private void UpdateSaveLabel()
        {
            save.Text = playerMode ? (playerSkins.Checked ? "保存并启用饰品" : "保存并停用饰品") : "保存设置";
        }

        internal void SetAvailability(bool available) { save.Enabled = available; }

        internal void RefreshFromDisk()
        {
            if (playerMode || warmup.Checked != savedWarmup) return;
            savedWarmup = StudioSettings.Load(Path.Combine(game, StudioSettings.PathInGame)).Warmup;
            warmup.Checked = savedWarmup;
        }
        internal static void WriteBind(string game,StudioSettings v)
        {
            string contents="// CS2 Bot Studio 2.0\ncl_show_observer_crosshair 2\n";
            if(v.KnifeDrop && Array.IndexOf(StudioSettings.Keys,v.DropKey)>=0) contents+="mp_drop_knife_enable 1\nbind "+v.DropKey+" \"css_studioknife\"\n";
            contents += StudioPresetsView.ItemDropBindings(v);
            StudioSettings.SaveFile(Path.Combine(game,"cfg","botstudio.cfg"),contents);
        }
    }
}
