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
    internal sealed class ProfilesWindow : Form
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
        private readonly StudioSettings value;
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
        private readonly CheckBox gift = new CheckBox { Text = "允许队友发刀" }, warmup = new CheckBox { Text = "准备期动作总开关（详见人机行为规则）" },
            inspect = new CheckBox { Text = "刀具检视" }, peeks = new CheckBox { Text = "小身位试探 / 大拉 / 蹲拉" },
            spin = new CheckBox { Text = "持刀迎面遇敌时旋转跳" }, run = new CheckBox { Text = "跑刀赶路" };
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
            game = gameDirectory; running = isRunning;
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

            Text = player ? "Studio 2.0  ·  玩家饰品" : "Studio 2.0  ·  外观与职业档案";
            StartPosition = FormStartPosition.CenterParent; Font = StudioTheme.Type(10);
            ClientSize = new Size(720, 608); MinimumSize = new Size(736, 648);
            BackColor = StudioTheme.Canvas; ForeColor = StudioTheme.Text;
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var loadout = new TabPage("玩家 / 机器人物品 / 职业档案") { BackColor = StudioTheme.Card, ForeColor = StudioTheme.Text };
            var habits = new TabPage("动作 / 请求发刀") { BackColor = StudioTheme.Card, ForeColor = StudioTheme.Text };
            tabs.TabPages.Add(loadout); tabs.TabPages.Add(habits);
            var bottom = new Panel { Height = 54, Dock = DockStyle.Bottom };
            var save = StudioTheme.Button("保存设置", true);
            save.SetBounds(546,8,148,36); bottom.Controls.Add(save);
            Controls.Add(tabs); Controls.Add(bottom);
            LabelAt(loadout,"应用档案",20,18,92);
            Put(loadout,profiles,116,16,235,30);
            Put(loadout,name,366,16,152,30);
            ButtonAt(loadout,"新建",525,16,74,30,CreateProfile);
            ButtonAt(loadout,"删除",606,16,76,30,DeleteProfile);
            LabelAt(loadout,"刀具",20,65,92); Put(loadout,knife,116,62,235,30);
            LabelAt(loadout,"涂装",366,65,65); Put(loadout,knifePaint,431,62,251,30);
            LabelAt(loadout,"手套",20,108,92); Put(loadout,glove,116,105,235,30);
            LabelAt(loadout,"涂装",366,108,65); Put(loadout,glovePaint,431,105,251,30);
            LabelAt(loadout,"音乐盒",20,151,90); Put(loadout,musicKit,116,148,235,30);
            LabelAt(loadout,"T / CT 探员",366,151,102);
            Put(loadout,agentT,468,148,103,30); Put(loadout,agentCT,579,148,103,30);
            agentT.DropDownWidth=260; agentCT.DropDownWidth=260;
            LabelAt(loadout,"武器",20,194,92); Put(loadout,weapon,116,191,150,30);
            Put(loadout,weaponPaint,278,191,268,30);
            ButtonAt(loadout,"应用武器设置",558,191,124,30,SetWeapon);
            LabelAt(loadout,"贴纸 ID",20,235,92); Put(loadout,stickers,116,232,150,30);
            Put(loadout,noStickers,269,233,94,28);
            LabelAt(loadout,"挂件",366,235,65); Put(loadout,charm,431,232,251,30);
            Put(loadout,weaponList,116,276,566,122);
            ButtonAt(loadout,"移除武器设置",20,276,90,62,RemoveWeapon);
            LabelAt(loadout,"准星分享码",20,419,96); Put(loadout,crosshair,116,416,566,30);
            Put(loadout,playerSkins,20,450,235,28);
            Put(loadout,defaultWeapons,263,450,218,28);
            ButtonAt(loadout,"全部随机",485,450,94,28,delegate { ResetAppearance(false); });
            ButtonAt(loadout,"全部默认",586,450,96,28,delegate { ResetAppearance(true); });
            playerSkins.Checked = value.LocalPlayerSkins || player;
            playerSkins.CheckedChanged += delegate {
                if (profiles.SelectedIndex==1)
                    save.Text = playerSkins.Checked ? "保存并启用饰品" : "保存并停用饰品";
            };
            Put(loadout,new Label { Text="贴纸留空随机，最多填 5 个 ID，用英文逗号分隔。枪械逐把点「应用武器设置」。", AutoSize=false },20,482,670,36);
            Put(habits,warmup,26,27,350,30); Put(habits,inspect,26,65,350,30);
            Put(habits,run,26,103,350,30); Put(habits,peeks,26,141,350,30);
            Put(habits,spin,26,179,350,30); Put(habits,gift,26,239,350,30);
            LabelAt(habits,"请求队友刀具",26,282,136); Put(habits,key,166,279,160,30);
            ButtonAt(habits,"随机按键",340,279,136,30,delegate { key.SelectedIndex = new Random().Next(key.Items.Count); });
            Put(habits,new Label { Text="靠近人机队友，将准星对准他的身体后按下此键。\n保存后从 Studio 启动机器人模式，或在控制台输入 exec botstudio。", AutoSize=false },26,333,640,66);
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
                save.Text = profiles.SelectedIndex==1 ?
                    (playerSkins.Checked ? "保存并启用饰品" : "保存并停用饰品") : "保存设置";
            };
            save.Click += delegate { Save(); };
            gift.Checked=value.KnifeDrop; warmup.Checked=value.Warmup; inspect.Checked=value.Inspect; peeks.Checked=value.Peeks;
            spin.Checked=value.SpinJump; run.Checked=value.RunWithKnife; key.SelectedItem=value.DropKey;
            RefreshProfiles(player ? PlayerLabel : null);
            if (player) save.Text=playerSkins.Checked ? "保存并启用饰品" : "保存并停用饰品";
        }

        private static void Put(Control parent, Control control, int x, int y, int w, int h)
        {
            if (control is TextBox || control is ListBox || control is ComboBox)
            {
                control.BackColor = StudioTheme.Control;
                control.ForeColor = StudioTheme.Text;
            }
            StudioTheme.Put(parent, control, x, y, w, h);
        }
        private static void LabelAt(Control parent,string text,int x,int y,int w) { Put(parent,new Label {Text=text},x,y,w,26); }
        private static void ButtonAt(Control parent,string text,int x,int y,int w,int h,Action click)
        {
            var button=StudioTheme.Button(text); button.Click+=delegate {click();}; Put(parent,button,x,y,w,h);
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
            profiles.Items.Add(PlayerLabel);
            foreach(string profile in value.Profiles.Keys.OrderBy(x=>x)) profiles.Items.Add(profile);
            profiles.SelectedIndex=selected==null?0:profiles.Items.IndexOf(selected);
            loading=false;
            ReadProfile();
        }
        private void SwitchProfile() { Commit(); ReadProfile(); }
        private void ReadProfile()
        {
            editing=profiles.SelectedIndex<=0?value.Defaults:profiles.SelectedIndex==1?value.LocalPlayer:value.Profiles[profiles.SelectedItem.ToString()];
            crosshair.Enabled = profiles.SelectedIndex != 1;
            playerSkins.Visible = profiles.SelectedIndex == 1;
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
            if (profiles.SelectedIndex == 1) playerSkins.Checked = true;
            ReadProfile();
        }

        private void CreateProfile()
        {
            string n=name.Text.Trim();
            if(n.Length==0||n.Length>64||value.Profiles.ContainsKey(n)||n==PlayerLabel) {MessageBox.Show(this,"输入一个新的游戏内机器人名字。");return;}
            Commit();
            value.Profiles.Add(n,new Loadout());
            RefreshProfiles(n); name.Clear();
        }
        private void DeleteProfile()
        {
            if(profiles.SelectedIndex<=1) return;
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
                value.LocalPlayerSkins=playerSkins.Checked;
                value.KnifeDrop=gift.Checked; value.Warmup=warmup.Checked; value.Inspect=inspect.Checked;
                value.Peeks=peeks.Checked; value.SpinJump=spin.Checked; value.RunWithKnife=run.Checked; value.DropKey=key.SelectedItem.ToString();
                StudioSettings.SaveFile(Path.Combine(game,StudioSettings.PathInGame),StudioSettings.Serialize(value));
                WriteBind(game,value);
                DialogResult=DialogResult.OK; Close();
            }
            catch(Exception ex) {MessageBox.Show(this,ex.Message,"设置保存失败");}
        }
        internal static void WriteBind(string game,StudioSettings v)
        {
            string contents="// CS2 Bot Studio 2.0\ncl_show_observer_crosshair 2\n";
            if(v.KnifeDrop && Array.IndexOf(StudioSettings.Keys,v.DropKey)>=0) contents+="mp_drop_knife_enable 1\nbind "+v.DropKey+" \"css_studioknife\"\n";
            StudioSettings.SaveFile(Path.Combine(game,"cfg","botstudio.cfg"),contents);
        }
    }
}
