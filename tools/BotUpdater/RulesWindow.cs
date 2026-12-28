using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using BotStudio;

namespace BotUpdater
{
    internal sealed class RulesWindow : Form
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
            new Rule("Sway","准备期","左右晃视角","冻结时左右扫视一轮，幅度和方向随机。保留两种转头动作时优先轮换。"),
            new Rule("Look","准备期","转头看队友","看附近队友，再找另一位。只有一个合适目标时只看一次。"),
            new Rule("Crouch","准备期","蹲下再站起","准备期单独做一次短蹲，松键起身。"),
            new Rule("Switch","准备期","快速切枪切刀","尝试枪和刀往返切换两次，受当前武器限制。"),
            new Rule("FreezeInspect","准备期","开局检视刀","拿刀后尝试按一次检视，需开启刀具检视。"),
            new Rule("FreezeKnife","准备期","空闲时拿刀","入选的 BOT 动作结束后切刀。切枪和检视独立控制。"),
            new Rule("OpeningRun","移动","开局跑动抢身位","执行沙二开局分路时主动解除静步并跑动。需要沙二开局分路。"),
            new Rule("Run","移动","安全路段跑动","远离危险点且没有交火信息时，主动取消静步赶路。"),
            new Rule("Knife","移动","安全路段切刀","赶路时尝试拿刀，接近交火位置或遇险时切回枪。"),
            new Rule("Inspect","移动","赶路检视","安全赶路切刀后，偶尔检视一次。"),
            new Rule("Steps","移动","跟上队友脚步","在安全路段跟随已暴露脚步的队友跑动，远距离回防也加速。"),
            new Rule("Walk","移动","放慢脚步进点","残局、隐蔽靠近或回防接近目标时，主动压低脚步。"),
            new Rule("Clutch","移动","残局慢摸","最后一人时间充裕时放慢并检查入口，依赖放慢脚步进点。"),
            new Rule("Spin","移动","持刀遇敌旋转跳","持刀跑动时首次近距离遇敌，按设定概率旋转跳并拔枪。"),
            new Rule("Sound","视角","转向敌方声音","听到附近敌人开枪或走动时转向声源，有遮挡先看拐角。"),
            new Rule("Watch","视角","包点轮流架枪","沙二守点时，轮换观察能看到的入口。"),
            new Rule("Short","视角","A 小分段预瞄","在沙二 A 小移动时顺路检查近角、楼梯与出口。"),
            new Rule("Corner","视角","沿墙角预瞄","沿当前行进方向检查可见墙沿，保持头线。"),
            new Rule("Engage","视角","遇敌瞄准与开火","看见敌人后按火力页的反应、瞄点、转速和点射参数控制射击。删除后交回原生 BOT。"),
            new Rule("Recoil","视角","连射压枪","连射时根据游戏返回的后坐力调整准心，扫射概率在火力页。"),
            new Rule("Peek","身法","小身位试探","在安全的拐角短暂横拉再收回。大拉、蹲拉和二次探身依赖这条。"),
            new Rule("Wide","身法","大拉","试探时有概率拉出更远的身位。"),
            new Rule("DuckPeek","身法","蹲拉","探身过程中插入短蹲。"),
            new Rule("Repeat","身法","二次探身","收回小身位后有概率再拉出一次。"),
            new Rule("Shoulder","身法","左右晃动架枪","守点时有空间就短距离横移，准心保持在入口。"),
            new Rule("Jump","身法","跳看侦察","沙二中路或暗道条件合适时跳看，落地后根据所见报点。"),
            new Rule("Plans","战术","沙二开局分路","按阵营、出生位置、经济和近期打法分路。开局模仿和 A 大道具需要分路。"),
            new Rule("LongUtility","战术","A 大道具支援","沙二开局安排支援位买闪、给闪或投掷背包里的闪、雷和火。"),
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
            new Rule("Spawn","模仿","出生位模仿","沙二分路匹配时使用同阵营、相近出生点的玩家开局录制。"),
            new Rule("Route","模仿","录制路段跟随","在方向、位置和武器匹配时模仿移动、视角、蹲跳和静步。"),
            new Rule("Sight","模仿","沿途准心摆放","赶路时参考同位置、同武器、同方向的真人准心。"),
            new Rule("GunHabit","模仿","接敌转向和急停","录制样本够用时按武器参考真人转向速度、急停与移动开火。")
        };

        private readonly string path;
        private StudioSettings settings;
        private readonly ListView rows = new ListView();
        private readonly ComboBox category = new ComboBox();
        private readonly CheckBox removed = new CheckBox { Text = "查看已删除" };
        private readonly CheckBox freeze = new CheckBox { Text = "准备期动作总开关" };
        private readonly Button action = StudioTheme.Button("删除规则");
        private readonly Label detail = StudioTheme.Label("");
        private readonly Label notice = StudioTheme.Label("",9);

        internal RulesWindow(string game)
        {
            path = Path.Combine(game, StudioSettings.PathInGame);
            settings = StudioSettings.Load(path);
            Text = "人机行为规则";
            ClientSize = new Size(800,592);
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            Font = StudioTheme.Type(10);
            BackColor = StudioTheme.Canvas;
            ForeColor = StudioTheme.Text;
            StudioTheme.Put(this, StudioTheme.Label(Text,15,true),22,13,228,42);
            freeze.Checked = settings.Warmup;
            StudioTheme.Put(this,freeze,550,15,220,38);
            category.DropDownStyle = ComboBoxStyle.DropDownList;
            category.Items.Add("全部规则");
            foreach (var group in Rules.Select(r=>r.Group).Distinct()) category.Items.Add(group);
            category.SelectedIndex = 0;
            StudioTheme.Put(this, category,22,67,196,32);
            StudioTheme.Put(this,removed,243,63,158,36);
            StudioTheme.Put(this,StudioTheme.Label("选中一条查看触发条件，修改自动保存。",9),438,64,340,34);
            rows.View = View.Details;
            rows.FullRowSelect = true;
            rows.MultiSelect = false;
            rows.HideSelection = false;
            rows.BackColor = StudioTheme.Card;
            rows.ForeColor = StudioTheme.Text;
            rows.BorderStyle = BorderStyle.None;
            rows.Columns.Add("场景",121);
            rows.Columns.Add("规则",348);
            rows.Columns.Add("关联设置",252);
            StudioTheme.Put(this,rows,22,109,756,304);
            StudioTheme.Put(this,detail,24,423,750,64);
            StudioTheme.Put(this,notice,24,509,415,62);
            action.ForeColor = StudioTheme.Alert;
            category.SelectedIndexChanged += delegate { Reload(0); };
            removed.CheckedChanged += delegate { Reload(0); };
            rows.SelectedIndexChanged += delegate { Describe(); };
            action.Click += delegate { Change(false); };
            freeze.CheckedChanged += MasterChanged;
            var close = StudioTheme.Button("完成",true);
            StudioTheme.Put(this,close,622,525,154,41);
            StudioTheme.Put(this,action,452,525,154,41);
            close.Click += delegate { Close(); };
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
            if ((rule.Key=="LongUtility" || rule.Key=="OpeningRun" || rule.Key=="Spawn") && !settings.Allows("Plans")) return "需恢复开局分路";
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
            detail.Text=action.Enabled ? ((Rule)rows.SelectedItems[0].Tag).Detail :
                (removed.Checked ? "这里没有已删除的规则。" : "本分类的规则已全部删除。");
            if (notice.Text.Length==0) notice.Text="准备期全场错开安排一到两名人机。保存后下一回合生效。";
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
                    if (!removed.Checked && MessageBox.Show(this,rule.Detail+"\n\n删除「"+rule.Name+"」？可在已删除中恢复。",Text,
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
