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
        private readonly Button save = StudioTheme.Button("保存设置", true);
        private readonly Label notice = StudioTheme.Help("修改后点击保存，下次启动游戏生效。");
        private bool savedWarmup;
        private readonly List<PaintGroup> knives, gloves, weapons;
        private readonly List<int> music;
        private readonly ComboBox profiles = Combo(), knife = Combo(), knifePaint = Combo(), glove = Combo(), glovePaint = Combo();
        private readonly ComboBox weapon = Combo(), weaponPaint = Combo(), musicKit = Combo(), key = Combo();
        private readonly ComboBox charm = Combo();
        private readonly TextBox stickers = new TextBox();
        private readonly CheckBox noStickers = new CheckBox { Text = "无贴纸" };
        private readonly HashSet<int> stickerIds;
        private readonly TextBox name = new TextBox(), crosshair = new TextBox();
        private readonly ComboBox agentT = Combo(), agentCT = Combo();
        private readonly CheckBox gift = new CheckBox { Text = "按键向队友要刀" }, warmup = new CheckBox { Text = "开局准备时做小动作" },
            inspect = new CheckBox { Text = "偶尔按 F 检视刀具" }, peeks = new CheckBox { Text = "允许横拉、蹲拉和小身位试探" },
            spin = new CheckBox { Text = "持刀迎面遇敌时旋转跳" }, run = new CheckBox { Text = "安全时切刀跑得更快" };
        private const string PlayerLabel = "玩家（本机房主）";
        private readonly CheckBox playerSkins = new CheckBox { Text = "启用我的饰品（本机房）" };
        private readonly CheckBox defaultWeapons = new CheckBox { Text = "未设置的枪用默认外观" };
        private const string NoneLabel = "无（游戏默认）";
        private readonly ListBox weaponList = new ListBox();
        private Loadout editing;
        private bool loading;

        private static ComboBox Combo() { return new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList }; }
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
                return name.ToString() + "  #" + id;
            return fallback;
        }
        private static void FillAgents(ComboBox combo, Dictionary<string, object> labels, string team)
        {
            combo.Items.Add(new Option(0, "随机"));
            combo.Items.Add(new Option(Loadout.None, NoneLabel));
            object section;
            if (labels.TryGetValue(team, out section))
                foreach (var pair in Row(section)) combo.Items.Add(new Option(int.Parse(pair.Key), pair.Value + "  #" + pair.Key));
        }

        public ProfilesWindow(string gameDirectory, Func<bool> isRunning, bool player = false)
        {
            game = gameDirectory; running = isRunning; playerMode = player;
            value = StudioSettings.Load(Path.Combine(game, StudioSettings.PathInGame));
            var json = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
            var cat = json.Deserialize<Dictionary<string, object>>(File.ReadAllText(Path.Combine(game,
                "addons/counterstrikesharp/plugins/BotRandomizer/cosmetic_catalog.json")));
            var labelsPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "catalog-labels.json");
            var labels = File.Exists(labelsPath) ? json.Deserialize<Dictionary<string, object>>(File.ReadAllText(labelsPath)) :
                new Dictionary<string, object>();
            var knifeNames = new Dictionary<int, string> {
                {500,"刺刀"},{503,"经典刀"},{505,"折叠刀"},{506,"穿肠刀"},{507,"爪子刀"},{508,"M9 刺刀"},
                {509,"猎杀者匕首"},{512,"弯刀"},{514,"鲍伊猎刀"},{515,"蝴蝶刀"},{516,"暗影双匕"},
                {517,"系绳匕首"},{518,"求生匕首"},{519,"熊刀"},{520,"折刀"},{521,"流浪者匕首"},{522,"短剑"},
                {523,"锯齿爪刀"},{525,"骷髅匕首"},{526,"廓尔喀刀"}
            };
            var gloveNames = new Dictionary<int, string> {
                {4725,"裹手"},{5027,"血猎手套"},{5030,"运动手套"},{5031,"驾驶手套"},
                {5032,"手部缠带"},{5033,"摩托手套"},{5034,"专业手套"},{5035,"九头蛇手套"}
            };
            knives = Rows(cat["knives"]).Select(row => new PaintGroup {
                Item = new Option(Num(row,"defIndex"), knifeNames[Num(row,"defIndex")]),
                Paints = Rows(row["paints"]).Select(p => new Option(Num(p,"paintKit"), p["finish"] + "  #" + p["paintKit"])).ToList()
            }).ToList();
            gloves = Rows(cat["gloves"]).GroupBy(r => Num(r,"defIndex")).Select(g => new PaintGroup {
                Item = new Option(g.Key, gloveNames.ContainsKey(g.Key) ? gloveNames[g.Key] : "手套 " + g.Key),
                Paints = g.Select(p => new Option(Num(p,"paintKit"), LabelFor(labels,"Paints",Num(p,"paintKit"),"涂装 #" + p["paintKit"]))).ToList()
            }).ToList();
            weapons = Rows(cat["weapons"]).Select(row => new PaintGroup {
                Item = new Option(Num(row,"defIndex"), row["designerName"].ToString().Replace("weapon_","").ToUpperInvariant()),
                Paints = Rows(row["paints"]).Select(p => new Option(Num(p,"paintKit"), LabelFor(labels,"Paints",Num(p,"paintKit"),"涂装 #" + p["paintKit"]) + "  ·  " + p["rarity"])).ToList()
            }).OrderBy(g=>g.Item.Label).ToList();
            music = ((IEnumerable)cat["musicKits"]).Cast<object>().Select(Convert.ToInt32).ToList();
            stickerIds = new HashSet<int>(Rows(cat["stickerKits"]).Select(row => Num(row,"defIndex")));

            Font = StudioTheme.Type(10);
            BackColor = StudioTheme.Canvas; ForeColor = StudioTheme.Text;
            BuildLayout();
            playerSkins.Checked = value.LocalPlayerSkins || playerMode;
            playerSkins.CheckedChanged += delegate { UpdateSaveLabel(); };
            FillGroups(knife,knives); FillGroups(glove,gloves); foreach(var group in weapons) weapon.Items.Add(group.Item);
            weapon.SelectedIndex = 0;
            FillPaint(weaponPaint,weapons,Id(weapon));
            musicKit.Items.Add(new Option(0,"随机")); musicKit.Items.Add(new Option(Loadout.None, NoneLabel)); foreach(int id in music) musicKit.Items.Add(new Option(id,LabelFor(labels,"Music",id,"音乐盒 #"+id)));
            FillAgents(agentT,labels,"AgentT"); FillAgents(agentCT,labels,"AgentCT");
            charm.Items.Add(new Option(-1,"随机")); charm.Items.Add(new Option(0,"无（默认无挂件）"));
            foreach(int id in ((IEnumerable)cat["keychainDefinitions"]).Cast<object>().Select(Convert.ToInt32))
                charm.Items.Add(new Option(id,"挂件 #"+id));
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
            var footer = new StudioCard { Dock = DockStyle.Bottom, Height = 61 };
            StudioTheme.Put(footer, notice, 16, 13, 300, 40);
            StudioTheme.Put(footer, save, 0, 10, 158, 40);
            StudioTheme.Stretch(footer, w => { save.Left = w - 174; notice.Width = Math.Max(1, w - 206); });
            Controls.Add(stack);
            Controls.Add(footer);
            if (playerMode)
            {
                var playerCard = stack.AddSection("启用玩家饰品", "打开后，你进入本机人机房时会使用下方选好的饰品。", 120);
                StudioTheme.Put(playerCard, playerSkins, 18, 78, 340, 29);
            }
            else
            {
                var profileCard = stack.AddSection("选择机器人档案", "全局设置适用于所有未单独指定的人机。输入游戏内的机器人名字，可以创建他的专属档案。", 182);
                FieldPair(profileCard, 84, "正在编辑的档案", profiles, "新档案的机器人名字", name);
                name.AccessibleName = "新档案的机器人名字";
                var add = StudioTheme.Button("新建档案");
                var delete = StudioTheme.Button("删除档案");
                StudioTheme.Put(profileCard, add, 0, 140, 110, 30);
                StudioTheme.Put(profileCard, delete, 0, 140, 110, 30);
                add.Click += delegate { CreateProfile(); };
                delete.Click += delegate { DeleteProfile(); };
                StudioTheme.Stretch(profileCard, w => { delete.Left = w - 128; add.Left = w - 246; });
            }

            var appearance = stack.AddSection("角色与刀具", "随机：每次分配时任选外观。无（游戏默认）：使用 CS2 自带的外观。", playerMode ? 328 : 386);
            FieldPair(appearance, 82, "刀具类型", knife, "刀具涂装（皮肤）", knifePaint);
            FieldPair(appearance, 143, "手套类型", glove, "手套涂装（皮肤）", glovePaint);
            FieldPair(appearance, 204, "匪方探员", agentT, "警方探员", agentCT);
            FieldPair(appearance, 265, "音乐盒", musicKit, playerMode ? null : "人机准星分享码", playerMode ? null : crosshair);
            if (!playerMode)
            {
                var help = StudioTheme.Help("在 CS2 的准星设置中复制 CSGO 开头的分享码，留空则由游戏决定准星。");
                StudioTheme.Put(appearance, help, 18, 330, 340, 44);
                StudioTheme.Stretch(appearance, w => help.Width = w - 36);
            }

            var inventory = stack.AddSection("枪械皮肤、贴纸与挂件", "选一把武器，设置好皮肤，再点击「应用武器设置」。列表会显示已单独设置的枪。", 455);
            FieldPair(inventory, 82, "选择枪械", weapon, "枪械皮肤", weaponPaint);
            FieldPair(inventory, 143, "贴纸编号（最多五个）", stickers, "挂件", charm);
            StudioTheme.Put(inventory, noStickers, 18, 203, 120, 28);
            var applyWeapon = StudioTheme.Button("应用武器设置", true);
            StudioTheme.Put(inventory, applyWeapon, 0, 201, 150, 34);
            applyWeapon.Click += delegate { SetWeapon(); };
            var stickerHelp = StudioTheme.Help("贴纸编号用英文逗号隔开；留空随机，勾选无贴纸则不贴。");
            StudioTheme.Put(inventory, stickerHelp, 18, 241, 300, 32);
            StudioTheme.Put(inventory, weaponList, 18, 276, 280, 94);
            var remove = StudioTheme.Button("移除选中设置");
            StudioTheme.Put(inventory, remove, 0, 379, 142, 32);
            remove.Click += delegate { RemoveWeapon(); };
            StudioTheme.Put(inventory, defaultWeapons, 18, 380, 270, 32);
            var random = StudioTheme.Button("全档案随机");
            var defaults = StudioTheme.Button("全档案默认");
            StudioTheme.Put(inventory, random, 0, 416, 110, 30);
            StudioTheme.Put(inventory, defaults, 0, 416, 110, 30);
            random.Click += delegate { ResetAppearance(false); };
            defaults.Click += delegate { ResetAppearance(true); };
            StudioTheme.Stretch(inventory, w => {
                applyWeapon.Left = w - 168; remove.Left = w - 160;
                stickerHelp.Width = weaponList.Width = w - 36;
                defaults.Left = w - 128; random.Left = w - 246;
            });

            if (!playerMode)
            {
                var actions = stack.AddSection("人机动作与队友发刀", "这些开关控制人机平时的小动作。详细触发条件可在人机行为规则中查看。", 412);
                SwitchRow(actions, warmup, 84, "倒计时内少量人机会晃视角、看队友或切换枪刀。");
                SwitchRow(actions, inspect, 132, "允许人机拿刀时偶尔检视。");
                SwitchRow(actions, run, 180, "安全路段拿刀赶路，接近危险位置再切枪。");
                SwitchRow(actions, peeks, 228, "在适合的角度尝试横拉探身和收回。");
                SwitchRow(actions, spin, 276, "只有持刀遇到近敌且能切枪时才可能触发。");
                StudioTheme.Put(actions, gift, 18, 324, 220, 28);
                StudioTheme.Put(actions, key, 18, 359, 140, 30);
                var randomKey = StudioTheme.Button("随机按键");
                StudioTheme.Put(actions, randomKey, 166, 357, 108, 34);
                randomKey.Click += delegate { key.SelectedIndex = new Random().Next(key.Items.Count); };
                var how = StudioTheme.Help("准星对准附近的人机队友后按此键，获取他的同款刀。");
                StudioTheme.Put(actions, how, 290, 352, 260, 52);
                StudioTheme.Stretch(actions, w => how.Width = Math.Max(1, w - 308));
            }
        }

        private static void FieldPair(Control card, int y, string leftTitle, Control left, string rightTitle, Control right)
        {
            var l = StudioTheme.Label(leftTitle, 9, true);
            StudioTheme.Put(card, l, 18, y, 220, 23);
            StudioTheme.Put(card, left, 18, y + 25, 240, 30);
            left.AccessibleName = leftTitle;
            Label r = null;
            if (right != null)
            {
                r = StudioTheme.Label(rightTitle, 9, true);
                StudioTheme.Put(card, r, 280, y, 240, 23);
                StudioTheme.Put(card, right, 280, y + 25, 240, 30);
                right.AccessibleName = rightTitle;
            }
            StudioTheme.Stretch(card, w => {
                int width = Math.Max(80, (w - 52) / 2);
                l.Width = left.Width = width;
                if (right != null) { r.Left = right.Left = 34 + width; r.Width = right.Width = width; }
            });
        }

        private static void SwitchRow(Control card, CheckBox check, int y, string description)
        {
            StudioTheme.Put(card, check, 18, y, 370, 25);
            var help = StudioTheme.Help(description);
            StudioTheme.Put(card, help, 39, y + 24, 300, 23);
            StudioTheme.Stretch(card, w => help.Width = w - 57);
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
            if(n.Length==0||n.Length>64||value.Profiles.ContainsKey(n)||n==PlayerLabel||n=="全局（所有未指定人机）") {MessageBox.Show(this,"输入一个新的游戏内机器人名字。");return;}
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
                    { MessageBox.Show(this,"请输入最多 5 个有效贴纸 ID，以英文逗号分隔。"); return; }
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
                weaponList.Items.Add(new Option(id,description));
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
                }
                StudioSettings.SaveFile(path,StudioSettings.Serialize(current));
                WriteBind(game,current);
                savedWarmup = current.Warmup;
                warmup.Checked = savedWarmup;
                notice.Text = "已保存。下次启动游戏生效。";
            }
            catch(Exception ex) {MessageBox.Show(this,ex.Message,"设置保存失败");}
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
            StudioSettings.SaveFile(Path.Combine(game,"cfg","botstudio.cfg"),contents);
        }
    }
}
