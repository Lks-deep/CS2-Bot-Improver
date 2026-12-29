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
            new Rule("FreezeInspect","准备期","开局检视刀","拿刀后尝试按一次检视，需开启刀具检视。"),
            new Rule("FreezeKnife","准备期","空闲时拿刀","被选中做准备动作的人机，动作结束后切刀。切枪和检视也有自己的开关。"),
            new Rule("FreezeFace","准备期","最后三秒面向去处","倒计时只剩三秒时停止小动作，平滑转向本回合分配的首段路线，准备出发。"),
            new Rule("FreezeRecording","准备期","复刻你的准备动作","在操作学习页开启准备动作录制后，由一名同队人机复刻你的视角、切刀切枪和蹲起。"),
            new Rule("OpeningRun","移动","开局跑动抢身位","沙二开局按分工跑向自己的位置。关闭沙二开局分路后，这条规则也不会触发。"),
            new Rule("Run","移动","安全路段跑动","远离危险点且没有交火信息时，主动取消静步赶路。"),
            new Rule("Knife","移动","安全路段切刀","赶路时尝试拿刀，接近交火位置或遇险时切回枪。"),
            new Rule("Inspect","移动","赶路检视","安全赶路切刀后，偶尔检视一次。"),
            new Rule("Steps","移动","跟上队友脚步","在安全路段跟随已暴露脚步的队友跑动，远距离回防也加速。"),
            new Rule("Walk","移动","放慢脚步进点","残局、隐蔽靠近或回防接近目标时，主动压低脚步。"),
            new Rule("Clutch","移动","残局慢摸","最后一人时间充裕时放慢并检查入口，依赖放慢脚步进点。"),
            new Rule("Spin","移动","持刀遇敌旋转跳","持刀跑动时第一次迎面遇到近敌，有枪可切才可能旋转跳并拔枪。概率在战术页调整。"),
            new Rule("Sound","视角","转向敌方声音","听到附近敌人开枪或走动时转向声源，有遮挡先看拐角。"),
            new Rule("Watch","视角","包点轮流架枪","沙二守点时，轮换观察能看到的入口。"),
            new Rule("Short","视角","A 小分段预瞄","在沙二 A 小移动时顺路检查近角、楼梯与出口。"),
            new Rule("Corner","视角","沿墙角预瞄","走路时沿前进方向看实际能看到的墙角开口，尽量把准星放在敌人头部高度。"),
            new Rule("Engage","视角","遇敌瞄准与开火","看见敌人后按火力页设定的反应、瞄准速度和扫射方式开枪。删除后由原版人机自己决定。"),
            new Rule("Recoil","视角","连射压枪","连射时根据游戏返回的后坐力调整准心，扫射概率在火力页。"),
            new Rule("Peek","身法","小身位试探","在安全的拐角短暂横拉再收回。大拉、蹲拉和二次探身依赖这条。"),
            new Rule("Wide","身法","大拉","试探时有概率拉出更远的身位。"),
            new Rule("DuckPeek","身法","蹲拉","探身过程中插入短蹲。"),
            new Rule("Repeat","身法","二次探身","收回小身位后有概率再拉出一次。"),
            new Rule("Shoulder","身法","左右晃动架枪","守点时有空间就短距离横移，准心保持在入口。"),
            new Rule("Jump","身法","跳看侦察","沙二中路或暗道，只有站着看不到、跳起来能看到新角度时才尝试跳看，落地后根据情况报点。"),
            new Rule("Plans","战术","沙二开局分路","战术页选了 Studio 分路后才生效。按阵营、出生位和经济分工。"),
            new Rule("LongUtility","战术","原版道具投掷","使用原版作者记录好的道具投掷位置和力度。删除后关闭原版脚本安排的投掷。"),
            new Rule("Support","战术","守点道具支援","沙二防守方发现进攻迹象后，安排附近队友给道具。"),
            new Rule("Trade","战术","支援与补枪","沙二队友遇袭或阵亡时调附近有条件的队友支援。"),
            new Rule("Rotate","战术","包点回防","沙二根据包点失守、进攻信息和下包位置调动防守队员。"),
            new Rule("Attack","战术","进点与守包","沙二匪方根据队友位置协同进点，下包后分配守包任务。"),
            new Rule("Split","战术","双人分守","沙二只剩两名警察且未下包时，队友守一边，另一人尝试补另一边。"),
            new Rule("Eco","经济","商量省钱","经济不足时尝试统一省钱，并在队内提醒。"),
            new Rule("Rifle","经济","给队友买枪","购买阶段有余钱的队友为缺枪的队友提供武器。"),
            new Rule("ShareKnife","经济","开局自动发刀","每回合尝试将人机的同款刀放到存活队友脚边。"),
            new Rule("RequestKnife","经济","按键请求发刀","准心指向人机队友后，通过绑定键请求一把刀。"),
            new Rule("PlanChat","交流","开局报分工","队内说明开局分路和正在执行的开局任务。"),
            new Rule("Report","交流","报人数与声音","根据目击和声音向队友报告位置、人数或声音方向。"),
            new Rule("UtilityCalls","交流","报敌方道具","听到敌方道具时提示区域，连续道具触发进攻提醒。"),
            new Rule("Intent","交流","汇报去向","有新动向时说明下一步的移动或守点意图。"),
            new Rule("Encourage","交流","输掉回合后鼓励","落败方选一名人机在队内鼓励队友。"),
            new Rule("Spawn","模仿","出生位模仿","战术页选了 Studio 分路＋录制路线后，沙二同阵营、同出生位的人机会尝试复刻走位。"),
            new Rule("Route","模仿","录制路段跟随","人机走到和录制相近的位置、方向，并持有相同武器时，尝试模仿你的走位、视角、蹲跳和静步。"),
            new Rule("Sight","模仿","沿途准心摆放","经过你录制过的位置时，如果武器和行进方向相同，参考你当时的准星摆放。"),
            new Rule("GunHabit","模仿","接敌转向和急停","同类武器的录制够多时，参考你如何拉枪、急停或边走边开枪。")
        };

        private readonly string path;
        private StudioSettings settings;
        private readonly ListView rows = new ListView();
        private readonly ComboBox category = new ComboBox();
        private readonly CheckBox removed = new CheckBox { Text = "查看已删除" };
        private readonly CheckBox freeze = new CheckBox { Text = "准备期动作总开关" };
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
            var filters = new StudioCard { Dock = DockStyle.Top, Height = 92 };
            var table = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 10, 0, 10), BackColor = StudioTheme.Canvas };
            var explanation = new StudioCard { Dock = DockStyle.Bottom, Height = 167 };
            Controls.Add(table);
            Controls.Add(explanation);
            Controls.Add(filters);
            freeze.Checked = settings.Warmup;
            freeze.Text = "开局准备期小动作";
            StudioTheme.Put(filters,freeze,18,9,242,31);
            category.DropDownStyle = ComboBoxStyle.DropDownList;
            category.Items.Add("全部规则");
            foreach (var group in Rules.Select(r=>r.Group).Distinct()) category.Items.Add(group);
            category.SelectedIndex = 0;
            StudioTheme.Put(filters, category,18,49,194,30);
            StudioTheme.Put(filters,removed,225,46,158,32);
            count.ForeColor = StudioTheme.Muted;
            count.TextAlign = ContentAlignment.MiddleRight;
            StudioTheme.Put(filters,count,0,46,170,32);
            StudioTheme.Stretch(filters, w => count.Left = w - 188);
            rows.View = View.Details;
            rows.FullRowSelect = true;
            rows.MultiSelect = false;
            rows.HideSelection = false;
            rows.BackColor = StudioTheme.Card;
            rows.ForeColor = StudioTheme.Text;
            rows.BorderStyle = BorderStyle.FixedSingle;
            rows.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            rows.Font = StudioTheme.Type(10);
            StudioTheme.UseDarkChrome(rows);
            rows.Columns.Add("使用场景",110);
            rows.Columns.Add("行为规则",320);
            rows.Columns.Add("当前状态",210);
            rows.Dock = DockStyle.Fill;
            rows.OwnerDraw = true;
            rows.DrawColumnHeader += delegate(object sender, DrawListViewColumnHeaderEventArgs e) {
                using(var brush = new SolidBrush(StudioTheme.Control)) e.Graphics.FillRectangle(brush,e.Bounds);
                TextRenderer.DrawText(e.Graphics,e.Header.Text,rows.Font,
                    new Rectangle(e.Bounds.X+10,e.Bounds.Y,e.Bounds.Width-16,e.Bounds.Height),
                    StudioTheme.Muted,TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
            rows.DrawItem += delegate { };
            rows.DrawSubItem += delegate(object sender, DrawListViewSubItemEventArgs e) {
                Color back = e.Item.Selected ? StudioTheme.Control : StudioTheme.Card;
                using(var brush = new SolidBrush(back)) e.Graphics.FillRectangle(brush,e.Bounds);
                Color ink = e.ColumnIndex == 2 ? (e.SubItem.Text == "已保留" ? StudioTheme.Accent : StudioTheme.Muted) : StudioTheme.Text;
                TextRenderer.DrawText(e.Graphics,e.SubItem.Text,rows.Font,
                    new Rectangle(e.Bounds.X+10,e.Bounds.Y,e.Bounds.Width-16,e.Bounds.Height),
                    ink,TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            };
            table.Controls.Add(rows);
            StudioTheme.Stretch(rows,w => {
                rows.Columns[0].Width = 111;
                rows.Columns[2].Width = Math.Min(220,Math.Max(140,w/3));
                rows.Columns[1].Width = Math.Max(130,w-rows.Columns[0].Width-rows.Columns[2].Width-24);
            });
            StudioTheme.Put(explanation,detailTitle,18,12,350,27);
            detail.TextAlign = ContentAlignment.TopLeft;
            detail.AutoEllipsis = false;
            StudioTheme.Put(explanation,detail,18,46,350,57);
            StudioTheme.Put(explanation,notice,18,112,335,44);
            action.ForeColor = StudioTheme.Alert;
            category.SelectedIndexChanged += delegate { Reload(0); };
            removed.CheckedChanged += delegate { Reload(0); };
            rows.SelectedIndexChanged += delegate { Describe(); };
            action.Click += delegate { Change(false); };
            freeze.CheckedChanged += MasterChanged;
            StudioTheme.Put(explanation,action,0,111,154,40);
            StudioTheme.Stretch(explanation,w => {
                detailTitle.Width = detail.Width = w-36;
                action.Left = w-172; notice.Width = Math.Max(1,w-206);
            });
            Reload(0);
        }

        private string StateOf(Rule rule)
        {
            if (removed.Checked) return "已删除";
            if (rule.Group == "准备期" && !settings.Warmup) return "准备期总开关已关";
            if ((rule.Key=="Recoil" || rule.Key=="GunHabit") && !settings.Allows("Engage")) return "需恢复遇敌瞄准";
            if (rule.Group == "模仿" && !settings.ApplyHabits) return "需开启人机学习";
            if ((rule.Key=="ShareKnife" && settings.Value("AutoKnife")==0) ||
                (rule.Key=="Spin" && settings.Value("SpinChance")==0) ||
                (rule.Key=="Shoulder" && settings.Value("ShoulderChance")==0) ||
                (rule.Key=="Clutch" && settings.Value("QuietClutch")==0) ||
                (rule.Key=="UtilityCalls" && settings.Value("UtilityCalls")==0) ||
                ((rule.Key=="Support" || rule.Key=="LongUtility") && settings.Value("UtilityMode")==0))
                return "战术参数已关";
            if (rule.Key=="Spin" && !settings.SpinJump || rule.Key=="Knife" && !settings.RunWithKnife ||
                rule.Key=="RequestKnife" && !settings.KnifeDrop || rule.Key=="FreezeInspect" && !settings.Inspect ||
                rule.Key=="Inspect" && !settings.Inspect ||
                (rule.Group=="身法" && rule.Key!="Jump" && !settings.Peeks))
                return "动作设置已关";
            if ((rule.Key=="OpeningRun" || rule.Key=="Spawn") && !settings.Allows("Plans")) return "需恢复开局分路";
            if ((rule.Key=="Wide" || rule.Key=="DuckPeek" || rule.Key=="Repeat") && !settings.Allows("Peek")) return "需恢复小身位试探";
            if (rule.Key=="Clutch" && !settings.Allows("Walk")) return "需恢复放慢脚步";
            return "已保留";
        }

        private void Reload(int index)
        {
            rows.BeginUpdate();
            rows.Items.Clear();
            foreach (Rule r in Rules)
            {
                if (settings.Allows(r.Key)==removed.Checked || category.SelectedIndex>0 && r.Group!=category.Text) continue;
                rows.Items.Add(new ListViewItem(new[]{r.Group,r.Name,StateOf(r)}) { Tag=r });
            }
            rows.EndUpdate();
            count.Text = rows.Items.Count + " 条规则";
            action.Text = removed.Checked ? "恢复规则" : "删除规则";
            action.ForeColor = removed.Checked ? StudioTheme.Accent : StudioTheme.Alert;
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
            if (notice.Text.Length==0) notice.Text="准备期每队错开安排两到三名人机。保存后下一回合生效。";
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
                    if (!removed.Checked && MessageBox.Show(this,rule.Detail+"\n\n删除「"+rule.Name+"」？可在已删除中恢复。","人机行为规则",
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
                MessageBox.Show(this,ex.Message,"保存行为规则失败");
            }
        }
    }
}
