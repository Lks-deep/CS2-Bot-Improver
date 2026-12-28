using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BotStudio
{
    public sealed class TuningParameter
    {
        public readonly string Key, Group, Label, Unit, Detail;
        public readonly int Min, Max, Default, Step;

        public TuningParameter(string key, string group, string label, string unit, int min, int max,
            int value, int step, string detail)
        {
            Key = key; Group = group; Label = label; Unit = unit;
            Min = min; Max = max; Default = value; Step = step; Detail = detail;
        }

        public int Clamp(int value) { return Math.Max(Min, Math.Min(Max, value)); }
    }

    public static class TuningCatalog
    {
        public const string Combat = "火力与瞄准", Tactics = "战术与身法", Native = "原版参数";
        public static readonly IReadOnlyList<TuningParameter> Parameters = Array.AsReadOnly(new[]
        {
            new TuningParameter("Firepower", Combat, "火力强度", "%", 0, 100, 46, 1, "调高后，单点和半自动武器的开火间隔更短。"),
            new TuningParameter("AimPrecision", Combat, "瞄准精度", "%", 0, 100, 68, 1, "降低时增加接敌后的轻微偏差。偏差在同一个目标身上保持连续。"),
            new TuningParameter("ReactionTime", Combat, "接敌反应", "ms", 80, 650, 250, 5, "初次看见或切换敌人后的反应时间，也写入原版 ReactionTime。"),
            new TuningParameter("AttackDelay", Combat, "开火准备", "ms", 0, 400, 90, 5, "准心进入可开火范围后，再等多久扣扳机。"),
            new TuningParameter("SprayChance", Combat, "压枪扫射概率", "%", 0, 100, 65, 1, "自动枪见人时选一次。0% 每次点一发，100% 持续压枪到打空或失去目标。"),
            new TuningParameter("BurstLength", Combat, "点射后停顿", "ms", 100, 1300, 330, 10, "单点时，打出一发后至少等多久才准备下一枪。"),
            new TuningParameter("BurstRest", Combat, "额外回枪时间", "ms", 0, 900, 230, 10, "单点后额外等待的时间。调高后点射更慢。"),
            new TuningParameter("AimSpeed", Combat, "接敌转向速度", "°/s", 90, 550, 245, 5, "限制接敌时的最快转向速度。"),
            new TuningParameter("AimAcceleration", Combat, "接敌转向加速度", "°/s²", 250, 4000, 1550, 25, "越低，转向的起步和收尾越缓。"),
            new TuningParameter("HeadAim", Combat, "优先瞄头概率", "%", 0, 100, 34, 1, "首次接敌时，按概率选择头部或上胸作为可见瞄点。"),
            new TuningParameter("PreAimSpeed", Combat, "预瞄转向速度", "°/s", 35, 250, 112, 1, "相邻头线预瞄点之间的最大转速。"),
            new TuningParameter("PreAimCone", Combat, "预瞄扇区", "°", 18, 75, 44, 1, "只接管当前视角附近的合理角度，范围越小越少突然转向。"),
            new TuningParameter("AimMode", Combat, "原版瞄点模式", "", 0, 2, 0, 1, "影响原版瞄点选择。Studio 接敌时使用上面的优先瞄头概率。"),
            new TuningParameter("Aggression", Tactics, "进攻倾向", "%", 0, 100, 44, 1, "影响原版激进度，同时改变保守、快攻和争 A 大的权重。"),
            new TuningParameter("Teamwork", Tactics, "团队协作", "%", 0, 100, 90, 1, "原版团队协作倾向，数值越高越偏向团队行动。"),
            new TuningParameter("OpeningHold", Tactics, "保守架点时间", "ms", 600, 6000, 2800, 50, "保守回合到达交汇口后，在附近短暂支架的时间。"),
            new TuningParameter("DelayedAttack", Tactics, "第二时间等待", "ms", 700, 6500, 3000, 50, "第二时间打 A 大时，从抵达门外到再次出发的暂停。"),
            new TuningParameter("EcoBRush", Tactics, "经济局 Rush B 权重", "%", 0, 100, 65, 1, "低经济 T 队伍选 Rush B 的相对权重。仍考虑人数和上一轮战术。"),
            new TuningParameter("ShoulderChance", Tactics, "AD 支架概率", "%", 0, 100, 50, 1, "站定在验证过的角度时，做一次横移探身和收回的概率。"),
            new TuningParameter("ShoulderSpeed", Tactics, "AD 横移幅度", "%", 12, 60, 31, 1, "控制横移指令幅度。横移前仍须检查两边空间。"),
            new TuningParameter("SpinChance", Tactics, "旋转跳概率", "%", 0, 100, 20, 1, "持刀跑动时首次迎面看到近敌，且有枪可切时的旋转跳概率。"),
            new TuningParameter("QuietClutch", Tactics, "残局静步", "", 0, 1, 1, 1, "孤身摸点时倾向静步，有紧急目标或听到同伴大脚步时让出。"),
            new TuningParameter("FriendlySteps", Tactics, "跟随队友脚步", "", 0, 1, 1, 1, "听到附近同队快跑的实际脚步事件后，短暂切回跑步。"),
            new TuningParameter("UtilityMode", Tactics, "原版道具频率", "", 0, 4, 2, 1, "调整原版 NadeSystem 的投掷频率。"),
            new TuningParameter("UtilityCalls", Tactics, "敌方道具报点", "", 0, 1, 1, 1, "附近听到敌方道具时发队伍消息，有持续迹象时提示哪边在打。"),
            new TuningParameter("AutoKnife", Tactics, "队友主动发刀", "", 0, 1, 1, 1, "每名人机队友各发自己的刀，每个其他存活队友每回合领一把。"),
            new TuningParameter("Skill", Native, "人机整体水平", "%", 0, 100, 72, 1, "调高后，原版人机更擅长应付交火。想让对手好打些，可以先调低。"),
            new TuningParameter("AimFocusInitial", Native, "刚看到人时瞄偏多少", "°×100", 0, 1200, 165, 5, "越大越容易第一枪打偏。右边显示实际角度，输入 165 就是 1.65 度。"),
            new TuningParameter("AimFocusDecay", Native, "瞄偏后多久能纠正", "%", 0, 100, 27, 1, "调高后，原版人机跟着敌人移动时，准心更快回到目标附近。"),
            new TuningParameter("AimFocusOffsetScale", Native, "跟枪时准心偏多少", "%", 0, 99, 12, 1, "越高，敌人横拉时准心越容易偏离身体。"),
            new TuningParameter("AimFocusInterval", Native, "多久重新瞄一次", "ms", 0, 1000, 120, 5, "1000 毫秒就是 1 秒。数值越小，敌人变向后越快调整准心。"),
            new TuningParameter("LookAccelNormal", Native, "赶路时转头起步有多快", "°/s²", 200, 8000, 1550, 25, "调高后，跑动中转头更快加速。想让镜头慢慢转，就调低一点。"),
            new TuningParameter("LookStiffNormal", Native, "赶路时转头有多坚决", "", 20, 800, 230, 5, "调高后，准心偏离想看的路口，会更用力转回去。"),
            new TuningParameter("LookDampNormal", Native, "赶路时转头怎么刹车", "", 5, 180, 56, 1, "调高后，快转到路口时更容易停稳，转头也会慢一些。"),
            new TuningParameter("LookAccelAtk", Native, "交火时转头起步有多快", "°/s²", 200, 10000, 2650, 25, "调高后，敌人突然从侧面出来，人机转头加速更快。"),
            new TuningParameter("LookStiffAtk", Native, "交火时跟枪有多紧", "", 25, 1200, 330, 5, "调高后，敌人左右晃动时，人机更用力把准心拉回敌人身上。"),
            new TuningParameter("LookDampAtk", Native, "交火时转头怎么刹车", "", 5, 180, 48, 1, "调高后，跟枪时更容易停住，减少准心甩过头的情况。"),
            new TuningParameter("VoicePitch", Native, "无线电声音高低", "", 50, 180, 100, 1, "100 是原声。调高声音更尖，调低声音更沉。")
        });

        private static readonly Dictionary<string, TuningParameter> ByKey = Parameters.ToDictionary(value => value.Key);

        public static int Read(Dictionary<string, int> values, string key)
        {
            var entry = ByKey[key];
            int value;
            return values != null && values.TryGetValue(key, out value) ? entry.Clamp(value) : entry.Default;
        }

        public static string Display(TuningParameter entry, int value)
        {
            if (entry.Max == 1) return value == 1 ? "开启" : "关闭";
            if (entry.Key == "SprayChance") return value + "% · 单点 " + (100 - value) + "%";
            if (entry.Key == "AimMode") return new[] { "混合", "头部", "躯干" }[entry.Clamp(value)];
            if (entry.Key == "UtilityMode") return new[] { "关闭", "较少", "正常", "较多", "最高" }[entry.Clamp(value)];
            if (entry.Key == "AimFocusInitial") return (value / 100.0).ToString("0.00", CultureInfo.InvariantCulture) + "°";
            return value.ToString() + (entry.Unit.Length > 0 ? " " + entry.Unit : "");
        }
    }
}
