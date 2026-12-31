using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using BotStudio;

namespace BotUpdater
{
    internal sealed class RulesWindow : Panel
    {
        private sealed class Rule
        {
            public readonly string Key, Group, Name, Detail;
            public Rule(string key, string group, string name, string detail)
            {
                Key = key; Group = group; Name = name; Detail = detail;
            }
        }

        private static readonly Rule[] Rules = {
            new Rule("Sway","准备期","左右晃视角","开局倒计时时，少量人机左右转头活动一下。每次转动的幅度和方向都可能不同。"),
            new Rule("Look","准备期","转头看队友","转头看附近的队友，优先看真人玩家，稍停后转回来。"),
            new Rule("Nod","准备期","上下点头","倒计时时，随机选中少量人机做一次轻微的上下点头。"),
            new Rule("Crouch","准备期","蹲下再站起","准备期单独做一次短蹲，松键起身。"),
            new Rule("Switch","准备期","快速切枪切刀","尝试枪和刀往返切换两次，受当前武器限制。"),
            new Rule("FreezeInspect","准备期","开局转一下刀看看","开局倒计时里，有些拿刀的人机会用检视键转动手里的刀。"),
            new Rule("FreezeKnife","准备期","空闲时拿刀","被选中做准备动作的人机，动作结束后切刀。切枪和检视也有自己的开关。"),
            new Rule("FreezeFace","准备期","最后三秒面向去处","倒计时只剩三秒时停止小动作，平滑转向本回合分配的首段路线，准备出发。"),
            new Rule("FreezeRecording","准备期","复刻你的准备动作","在操作学习页开启准备动作录制后，匹配到录制时由一名同队人机复刻你的视角、切换枪刀和蹲起。"),
            new Rule("OpeningRun","移动","开局跑动抢身位","沙二开局按分工跑向自己的位置。关闭沙二开局分路后，这条规则也不会触发。"),
            new Rule("Run","移动","安全路段跑动","远离危险点且没有交火信息时，主动取消静步赶路。"),
            new Rule("Knife","移动","安全路段切刀","赶路时尝试拿刀，接近交火位置或遇险时切回枪。"),
            new Rule("Inspect","移动","赶路检视","安全赶路切刀后，偶尔检视一次。"),
            new Rule("Steps","移动","跟上队友脚步","在安全路段跟随已暴露脚步的队友跑动，远距离回防也加速。"),
            new Rule("Walk","移动","放慢脚步进点","残局、隐蔽靠近或回防接近目标时，主动压低脚步。"),
            new Rule("Clutch","移动","只剩一人时慢慢走","只剩自己且时间够时，慢走以减少脚步声，并逐个看可能出人的入口。"),
            new Rule("Spin","移动","持刀遇敌旋转跳","持刀跑动时第一次迎面遇到近敌，有枪可切才可能旋转跳并拔枪。概率在战术页调整。"),
            new Rule("Sound","视角","转向敌方声音","听到附近敌人开枪或走动时转向声源，有遮挡先看拐角。"),
            new Rule("Watch","视角","守点时轮流看不同入口","在沙二守炸弹安放区时，把准星轮流对向能看到的入口。"),
            new Rule("Short","视角","A 小分段预瞄","在沙二 A 小移动时顺路检查近角、楼梯与出口。"),
            new Rule("Corner","视角","沿墙角预瞄","走路时沿前进方向看实际能看到的墙角开口，尽量把准星放在敌人头部高度。"),
            new Rule("Engage","视角","遇敌瞄准与开火","火力页选了 Studio 自定义交火时，才用这里的瞄准、反应和扫射规则。"),
            new Rule("Recoil","视角","连续开枪时稳住准心","选自定义交火后，连射时会调整准心，减轻枪口跳动带来的偏移。"),
            new Rule("Peek","身法","从拐角露一点身子","在安全的拐角往侧面迈一点，看看有没有敌人再退回来。大步探出、蹲着探出和重复探身都用到这条。"),
            new Rule("Wide","身法","探身时横着多走一点","从拐角探出观察时，可以往侧面多走一点，看到更远的位置。"),
            new Rule("DuckPeek","身法","探身时蹲一下","从拐角探出观察的过程中短暂蹲一下，改变自己的高度。"),
            new Rule("Repeat","身法","二次探身","收回小身位后有概率再拉出一次。"),
            new Rule("Shoulder","身法","左右晃动架枪","守点时有空间就短距离横移，准心保持在入口。"),
            new Rule("Jump","身法","跳看侦察","沙二中路或暗道，只有站着看不到、跳起来能看到新角度时才尝试跳看，落地后根据情况报点。"),
            new Rule("Plans","战术","沙二开局分路","战术页选了 Studio 分路后才生效。按阵营、出生位和经济分工。"),
            new Rule("LongUtility","战术","按原版记好的点位丢道具","按原作者记录的位置和力度投掷手雷、烟雾等，必须先有存货。关闭后，原版脚本不再安排投掷。"),
            new Rule("Support","战术","守点道具支援","沙二防守方发现进攻迹象后，安排附近队友给道具。"),
            new Rule("Trade","战术","帮遇袭的队友还击","沙二的队友被攻击或阵亡时，安排附近有条件的队友支援。"),
            new Rule("Hunt","战术","人数优势主动搜人","沙二未下包时，对方只剩一至三人且己方人数占优，安排一至三名队员分散搜索全图。有人露位置就追到大致位置，没看到人就轮换 A 大、A 小、中路、B 洞和 B 包点。"),
            new Rule("Rotate","战术","包点回防","沙二根据包点失守、进攻信息和下包位置调动防守队员。"),
            new Rule("Attack","战术","进点与守包","沙二匪方根据队友位置协同进点，下包后分配守包任务。"),
            new Rule("RecoverBomb","战术","丢掉炸弹后主动捡包","沙二没有队友拿着未安放的炸弹时，离掉包点最近的匪方人机会返身去捡，并在队聊里说明。"),
            new Rule("GuardBomb","战术","击倒包匪后守住掉包","包匪倒下、炸弹还没安放时，附近的一两名警察会靠近守包并叫队友，尽量不让匪方捡回去。"),
            new Rule("Split","战术","双人分守","沙二只剩两名警察且未下包时，队友守一边，另一人尝试补另一边。"),
            new Rule("Eco","经济","商量这回合先省钱","全队钱少时，提醒队友这回合少买装备，留钱给后面的回合。"),
            new Rule("Rifle","经济","给队友买枪","购买阶段有余钱的队友为缺枪的队友提供武器。"),
            new Rule("ShareKnife","经济","开局自动发刀","每回合尝试将人机的同款刀放到存活队友脚边。"),
            new Rule("RequestKnife","经济","按键向队友要刀","用准心对住附近的人机队友，再按指定键向他要一把同款刀。"),
            new Rule("PlanChat","交流","开局报分工","队内说明开局分路和正在执行的开局任务。"),
            new Rule("Report","交流","报人数与声音","根据目击和声音向队友报告位置、人数或声音方向。"),
            new Rule("UtilityCalls","交流","报敌方道具","听到敌方道具时提示区域，连续道具触发进攻提醒。"),
            new Rule("Intent","交流","汇报去向","有新动向时说明下一步的移动或守点意图。"),
            new Rule("Encourage","交流","输掉回合后鼓励","落败方选一名人机在队内鼓励队友。"),
            new Rule("Taunt","嘲讽","击杀最后一人后嘲讽","赢下回合且由人机击杀最后一名敌人后，按设置里的概率选中这名击杀者。他可能拿枪靠近尸体扫射，也可能靠近后对着尸体做几次蹲起。"),
            new Rule("Spawn","模仿","出生位模仿","战术页选了模仿玩家路线后，同地图、同阵营、同出生位的人机会尝试复刻走位。"),
            new Rule("Route","模仿","模仿录制中的一段走位","选择模仿玩家路线后，人机走到相近位置、朝向相近又拿着相同武器时，会尝试复刻你的移动、视角和按键。"),
            new Rule("Sight","模仿","沿途准心摆放","武器、位置和行进方向匹配时，只参考仍然看得到同一个出口的录制准星。"),
            new Rule("GunHabit","模仿","学你见人时怎么横移和下蹲","原版交火时，找到位置和武器都匹配的录制，会尝试短暂跟着录制左右移动和蹲起。自定义交火时还可参考转头、急停习惯。")
        };

        private readonly string path;
        private StudioSettings settings;
        private readonly ListView rows = new ListView();
        private readonly ComboBox category = new StudioComboBox();
        private readonly CheckBox removed = new StudioCheckBox { Text = "查看已删除" };
        private readonly CheckBox freeze = new StudioCheckBox { Text = "准备期动作总开关" };
        private readonly Button action = StudioTheme.Button("删除规则");
        private readonly Label detail = StudioTheme.Label("");
        private readonly Label detailTitle = StudioTheme.Label("规则说明",11,true);
        private readonly Label notice = StudioTheme.Help("");
        private readonly Label count = StudioTheme.Label("",9);

        internal RulesWindow(string game)
        {
            path = Path.Combine(game, StudioSettings.PathInGame);
            settings = StudioSettings.Load(path);
            Font = StudioTheme.Type(10);
            BackColor = StudioTheme.Canvas;
            ForeColor = StudioTheme.Text;
            var filters = new StudioCard { Dock = DockStyle.Top, Height = 53 };
            var table = new StudioCard { Dock = DockStyle.Fill, Padding = new Padding(8, 12, 8, 12) };
            var explanation = new StudioCard { Dock = DockStyle.Bottom, Height = 119 };
            Controls.Add(table);
            Controls.Add(explanation);
            Controls.Add(filters);
            freeze.Checked = settings.Warmup;
            freeze.Text = "开局准备期小动作";
            StudioTheme.Put(filters,freeze,18,10,212,31);
            category.DropDownStyle = ComboBoxStyle.DropDownList;
            category.Items.Add("全部规则");
            foreach (var group in Rules.Select(r=>r.Group).Distinct()) category.Items.Add(group);
            category.SelectedIndex = 0;
            StudioTheme.Put(filters, category,242,12,149,30);
            StudioTheme.Put(filters,removed,404,10,122,32);
            count.ForeColor = StudioTheme.Muted;
            count.TextAlign = ContentAlignment.MiddleRight;
            StudioTheme.Put(filters,count,0,10,110,32);
            StudioTheme.Stretch(filters, w => count.Left = w - 123);
            rows.View = View.Details;
            rows.FullRowSelect = true;
            rows.MultiSelect = false;
            rows.HideSelection = false;
            rows.BackColor = StudioTheme.Input;
            rows.ForeColor = StudioTheme.Text;
            rows.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            rows.Font = StudioTheme.Type(10);
            StudioTheme.StyleInput(rows);
            rows.Columns.Add(StudioLocale.Display("使用场景"),110);
            rows.Columns.Add(StudioLocale.Display("行为规则"),320);
            rows.Columns.Add(StudioLocale.Display("当前状态"),210);
            rows.Dock = DockStyle.Fill;
            rows.OwnerDraw = true;
            rows.DrawColumnHeader += delegate(object sender, DrawListViewColumnHeaderEventArgs e) {
                using(var brush = new SolidBrush(StudioTheme.CardTop)) e.Graphics.FillRectangle(brush,e.Bounds);
                TextRenderer.DrawText(e.Graphics,e.Header.Text,rows.Font,
                    new Rectangle(e.Bounds.X+10,e.Bounds.Y,e.Bounds.Width-16,e.Bounds.Height),
                    StudioTheme.Muted,TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
            rows.DrawItem += delegate { };
            rows.DrawSubItem += delegate(object sender, DrawListViewSubItemEventArgs e) {
                Color back = e.Item.Selected ? StudioTheme.ControlHover : StudioTheme.Input;
                using(var brush = new SolidBrush(back)) e.Graphics.FillRectangle(brush,e.Bounds);
                Color ink = e.ColumnIndex == 2 ? (e.SubItem.Text == "可用" ? StudioTheme.Success : StudioTheme.Muted) : StudioTheme.Text;
                TextRenderer.DrawText(e.Graphics,StudioLocale.Display(e.SubItem.Text),rows.Font,
                    new Rectangle(e.Bounds.X+10,e.Bounds.Y,e.Bounds.Width-16,e.Bounds.Height),
                    ink,TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
                using(var line = new Pen(StudioTheme.BorderSoft)) e.Graphics.DrawLine(line,e.Bounds.Left+10,e.Bounds.Bottom-1,e.Bounds.Right-10,e.Bounds.Bottom-1);
            };
            table.Controls.Add(rows);
            StudioTheme.Stretch(rows,w => {
                rows.Columns[0].Width = 111;
                rows.Columns[2].Width = Math.Min(220,Math.Max(140,w/3));
                rows.Columns[1].Width = Math.Max(130,w-rows.Columns[0].Width-rows.Columns[2].Width-24);
            });
            StudioTheme.Put(explanation,detailTitle,18,7,350,26);
            detail.TextAlign = ContentAlignment.TopLeft;
            detail.AutoEllipsis = false;
            StudioTheme.Put(explanation,detail,18,37,350,43);
            StudioTheme.Put(explanation,notice,18,84,335,25);
            action.ForeColor = StudioTheme.Alert;
            category.SelectedIndexChanged += delegate { Reload(0); };
            removed.CheckedChanged += delegate { Reload(0); };
            rows.SelectedIndexChanged += delegate { Describe(); };
            action.Click += delegate { Change(false); };
            freeze.CheckedChanged += MasterChanged;
            StudioTheme.Put(explanation,action,0,77,132,34);
            StudioTheme.Stretch(explanation,w => {
                detailTitle.Width = detail.Width = w-36;
                action.Left = w-150; notice.Width = Math.Max(1,w-181);
            });
            Reload(0);
        }

        private string StateOf(Rule rule)
        {
            if (removed.Checked) return "已删除";
            if (rule.Group == "准备期" && !settings.Warmup) return "准备期总开关已关";
            if (rule.Key=="FreezeRecording" && !settings.FreezeHabits) return "需开启准备动作录制";
            if ((rule.Key=="Engage" || rule.Key=="Recoil") && settings.Value("CombatSource")!=1) return "需选择自定义交火";
            if (rule.Key=="Recoil" && !settings.Allows("Engage")) return "需恢复遇敌瞄准";
            if (rule.Group == "模仿" && !settings.ApplyHabits) return "需开启人机学习";
            if ((rule.Key=="Spawn" || rule.Key=="Route") && settings.Value("OpeningSource")!=2) return "需选择模仿玩家路线";
            if ((rule.Key=="Plans" || rule.Key=="OpeningRun") && settings.Value("OpeningSource")!=1) return "需选择 Studio 自定义分路";
            if ((rule.Key=="Support" || rule.Key=="LongUtility") && settings.Value("UtilityMode")==0) return "投掷物预设已关闭";
            if ((rule.Key=="ShareKnife" && settings.Value("AutoKnife")==0) ||
                (rule.Key=="Spin" && settings.Value("SpinChance")==0) ||
                (rule.Key=="Shoulder" && settings.Value("ShoulderChance")==0) ||
                (rule.Key=="Clutch" && settings.Value("QuietClutch")==0) ||
                (rule.Key=="UtilityCalls" && settings.Value("UtilityCalls")==0))
                return "战术参数已关";
            if (rule.Key=="RequestKnife" && !settings.KnifeDrop) return "按键要刀设置已关";
            if (rule.Key=="Taunt" && settings.Value("TauntChance")==0) return "嘲讽概率已设为 0";
            if (rule.Key=="Spin" && !settings.SpinJump || rule.Key=="Knife" && !settings.RunWithKnife ||
                rule.Key=="FreezeInspect" && !settings.Inspect ||
                rule.Key=="Inspect" && !settings.Inspect ||
                (rule.Group=="身法" && rule.Key!="Jump" && !settings.Peeks))
                return "动作设置已关";
            if (rule.Key=="OpeningRun" && !settings.Allows("Plans")) return "需恢复开局分路";
            if (rule.Key=="Support" && !settings.Allows("LongUtility")) return "需恢复原版道具投掷";
            if ((rule.Key=="Wide" || rule.Key=="DuckPeek" || rule.Key=="Repeat") && !settings.Allows("Peek")) return "需恢复小身位试探";
            if (rule.Key=="Clutch" && !settings.Allows("Walk")) return "需恢复放慢脚步";
            return "可用";
        }

        private void Reload(int index)
        {
            rows.BeginUpdate();
            rows.Items.Clear();
            foreach (Rule r in Rules)
            {
                if (settings.Allows(r.Key)==removed.Checked || category.SelectedIndex>0 && r.Group!=(string)category.SelectedItem) continue;
                rows.Items.Add(new ListViewItem(new[]{r.Group,r.Name,StateOf(r)}) { Tag=r });
            }
            rows.EndUpdate();
            count.Text = rows.Items.Count + " 条规则";
            action.Text = removed.Checked ? "恢复规则" : "删除规则";
            action.ForeColor = removed.Checked ? StudioTheme.Success : StudioTheme.Alert;
            if (rows.Items.Count != 0)
            {
                var item=rows.Items[Math.Min(index,rows.Items.Count-1)];
                item.Selected=true;
                item.EnsureVisible();
            }
            Describe();
        }

        private void Describe()
        {
            action.Enabled=rows.SelectedItems.Count==1;
            detailTitle.Text = action.Enabled ? ((Rule)rows.SelectedItems[0].Tag).Name : "规则说明";
            detail.Text=action.Enabled ? ((Rule)rows.SelectedItems[0].Tag).Detail :
                (removed.Checked ? "这里没有已删除的规则。" : "本分类的规则已全部删除。");
            if (notice.Text.Length==0) notice.Text="删除或恢复后会自动保存，下一回合生效。";
        }

        internal void RefreshFromDisk()
        {
            int index = rows.SelectedIndices.Count == 0 ? 0 : rows.SelectedIndices[0];
            settings = StudioSettings.Load(path);
            freeze.CheckedChanged -= MasterChanged;
            freeze.Checked = settings.Warmup;
            freeze.CheckedChanged += MasterChanged;
            Reload(index);
        }

        private void MasterChanged(object sender, EventArgs args) { Change(true); }

        private void Change(bool master)
        {
            try
            {
                var current=StudioSettings.Load(path);
                string msg;
                if (master)
                {
                    current.Warmup=freeze.Checked;
                    msg=freeze.Checked ? "已打开准备期动作" : "已关闭准备期动作";
                }
                else
                {
                    if (rows.SelectedItems.Count==0) return;
                    var rule=(Rule)rows.SelectedItems[0].Tag;
                    string removePrompt = StudioLocale.Display(rule.Detail) + "\n\n" +
                        StudioLocale.Display("删除「") + StudioLocale.Display(rule.Name) + StudioLocale.Display("」？可在已删除中恢复。");
                    if (!removed.Checked && StudioLocale.Message(this,removePrompt,"人机行为规则",
                        MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
                    if (removed.Checked) current.RemovedRules.RemoveAll(k=>k==rule.Key);
                    else if (current.Allows(rule.Key)) current.RemovedRules.Add(rule.Key);
                    msg=(removed.Checked ? "已恢复" : "已删除")+"「"+rule.Name+"」";
                }
                StudioSettings.SaveFile(path,StudioSettings.Serialize(current));
                settings=current;
                notice.Text=msg+"，下一回合生效。";
                Reload(rows.SelectedIndices.Count==0 ? 0 : rows.SelectedIndices[0]);
            }
            catch (Exception ex)
            {
                if (freeze.Checked!=settings.Warmup)
                {
                    freeze.CheckedChanged -= MasterChanged;
                    freeze.Checked=settings.Warmup;
                    freeze.CheckedChanged += MasterChanged;
                }
                StudioLocale.Message(this,ex.Message,"保存行为规则失败");
            }
        }
    }
}
