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
            new TuningParameter("CombatSource", Combat, "交火由谁控制", "", 0, 1, 0, 1, "原版交火使用基础模组的难度、反应和开枪。选择 Studio 自定义交火时，才使用 Studio 的火力、跟枪和原版参数覆盖。"),
            new TuningParameter("Firepower", Combat, "开枪有多频繁", "%", 0, 100, 46, 1, "调高：单点和半自动枪开枪间隔更短。调低：每枪之间多等一会儿。"),
            new TuningParameter("AimPrecision", Combat, "枪打得有多准", "%", 0, 100, 68, 1, "调高：见到敌人后准心更贴近目标。调低：会有更明显的瞄偏，容易打空。"),
            new TuningParameter("ReactionTime", Combat, "见人后反应要多久", "ms", 80, 650, 250, 5, "例如 0.25 秒就是四分之一秒。调高会让人机反应慢一点，调低会更快。"),
            new TuningParameter("AttackDelay", Combat, "瞄好后多久开枪", "ms", 0, 400, 90, 5, "准心对准敌人、可以开枪之后还要等几秒。调高会多等一会儿；调低更快扣扳机。"),
            new TuningParameter("SprayChance", Combat, "见人时选择扫射的概率", "%", 0, 100, 65, 1, "自动枪每次接敌时选择一次。0% 总是单点；100% 持续扫射直到打空或失去目标。"),
            new TuningParameter("BurstLength", Combat, "单点后等多久再开枪", "ms", 100, 1300, 330, 10, "打出一发后至少等这么久。调高让单点节奏更慢，调低让连续单点更快。"),
            new TuningParameter("BurstRest", Combat, "单点后额外等待时间", "ms", 0, 900, 230, 10, "在上面的单点等待之外，再加一点时间。火力强度也参与计算；调高会打得更慢。"),
            new TuningParameter("AimSpeed", Combat, "见人后转头有多快", "°/s", 90, 550, 245, 5, "调高：准心更快拉向敌人。调低：转头过程更明显，不容易像瞬间锁人。"),
            new TuningParameter("AimAcceleration", Combat, "拉枪起步有多猛", "°/s²", 250, 4000, 1550, 25, "调高：从原本的角度快速加速转向。调低：起步和收尾更缓，视角变化更柔和。"),
            new TuningParameter("HeadAim", Combat, "见人时优先瞄头的概率", "%", 0, 100, 34, 1, "调高：更常先找敌人的头部。调低：更常瞄上胸。实际瞄点仍取决于哪里能看到。"),
            new TuningParameter("PreAimSpeed", Combat, "排点时准心移动有多快", "°/s", 35, 250, 112, 1, "从一个预瞄位置转到下一个位置的速度。调高转得更快；调低转得更慢、更顺。"),
            new TuningParameter("PreAimCone", Combat, "预瞄找点的角度范围", "°", 18, 75, 44, 1, "调高：可以寻找离当前准心更远的角度。调低：主要看眼前的路口，减少突然转头。"),
            new TuningParameter("AimMode", Combat, "原版人机瞄身体哪里", "", 0, 2, 0, 1, "原版人机可用混合、优先头部或优先躯干。Studio 自定义交火时用上面的瞄头概率。"),
            new TuningParameter("OpeningSource", Tactics, "开局路线由谁决定", "", 0, 2, 0, 1, "默认使用原作者的游戏寻路。选模仿玩家路线时，开启操作学习后，有匹配录制的出生点才会复刻走位，其余 BOT 走原作者路线。Studio 自定义分路用于沙二。"),
            new TuningParameter("FreezeSweepScale", Tactics, "准备期视角晃动幅度", "%", 25, 250, 100, 5, "100% 是上一版的幅度。可调到 150% 或更高，只影响自动扫视和点头。你自己的录制按原幅度复刻。"),
            new TuningParameter("Aggression", Tactics, "打得大胆还是保守", "%", 0, 100, 44, 1, "调高：更倾向快攻和争抢 A 大。调低：更倾向先控图、等信息再进攻；每回合还会考虑其他条件。"),
            new TuningParameter("Teamwork", Tactics, "有多愿意和队友配合", "%", 0, 100, 90, 1, "调高：原版人机更倾向和队友共同行动。调低：更容易按照自己的判断行动。"),
            new TuningParameter("OpeningHold", Tactics, "保守打法先架多久", "ms", 600, 6000, 2800, 50, "保守战术到交汇口后等待多长时间。调高会留更多观察时间，调低会更早继续推进。"),
            new TuningParameter("DelayedAttack", Tactics, "第二时间打 A 大要等多久", "ms", 700, 6500, 3000, 50, "先到 A 门外等一下再出门。调高等待更久；调低更早出门。"),
            new TuningParameter("EcoBRush", Tactics, "没钱时集体冲 B 的倾向", "%", 0, 100, 65, 1, "匪方没钱起枪时，调高会更常选择集体快攻 B。其他战术、人数和上一回合也会影响选择。"),
            new TuningParameter("ShoulderChance", Tactics, "架枪时左右晃动的概率", "%", 0, 100, 50, 1, "在适合的架枪位置，有多大机会按 A、D 横移一下再收回。0% 关闭，调高会更经常做。"),
            new TuningParameter("ShoulderSpeed", Tactics, "左右探身用多大力", "%", 12, 60, 31, 1, "调高：横向移动更明显。调低：小幅探身。仍然会检查两边是否有空间。"),
            new TuningParameter("SpinChance", Tactics, "持刀遇敌时旋转跳的概率", "%", 0, 100, 20, 1, "持刀赶路、迎面遇近敌且有枪可切时才可能触发。0% 关闭，调高时更常尝试。"),
            new TuningParameter("QuietClutch", Tactics, "残局尽量安静走路", "", 0, 1, 1, 1, "开启：孤身摸点且时间充足时尽量静步。时间紧或有队友脚步等情况时会调整。"),
            new TuningParameter("FriendlySteps", Tactics, "跟上队友的大脚步", "", 0, 1, 1, 1, "开启：附近队友已经大脚步跑动时，也尽量跟上，避免独自慢吞吞地静步。"),
            new TuningParameter("UtilityMode", Tactics, "原版人机丢道具的频率", "", 0, 4, 2, 1, "选择关闭、较少、正常、较多或最高。越高越常使用原版道具投掷；关闭停用原版脚本投掷。"),
            new TuningParameter("UtilityCalls", Tactics, "听到敌方道具后报点", "", 0, 1, 1, 1, "开启：附近有敌方道具动静时，队聊里提示位置；连续出现时提醒队友哪边可能要打。"),
            new TuningParameter("AutoKnife", Tactics, "队友每回合主动发刀", "", 0, 1, 1, 1, "开启：符合条件的人机给其他存活队友各发一把自己的同款刀。关闭仍可使用按键请求功能。"),
            new TuningParameter("Skill", Native, "人机整体水平", "%", 0, 100, 72, 1, "调高后，原版人机更擅长应付交火。想让对手好打些，可以先调低。"),
            new TuningParameter("AimFocusInitial", Native, "刚看到人时瞄偏多少", "°×100", 0, 1200, 165, 5, "越大越容易第一枪打偏。数值直接用角度表示，例如 1.65 度。"),
            new TuningParameter("AimFocusDecay", Native, "瞄偏后纠正有多快", "%", 0, 100, 27, 1, "调高后，原版人机跟着敌人移动时，准心更快回到目标附近。"),
            new TuningParameter("AimFocusOffsetScale", Native, "跟枪时准心偏多少", "%", 0, 99, 12, 1, "越高，敌人横拉时准心越容易偏离身体。"),
            new TuningParameter("AimFocusInterval", Native, "多久重新瞄一次", "ms", 0, 1000, 120, 5, "例如 0.12 秒调整一次。数值越小，敌人变向后越快调整准心。"),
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
            if (entry.Key == "CombatSource") return value == 1 ? "Studio 自定义交火" : "原版交火";
            if (entry.Max == 1) return value == 1 ? "开启" : "关闭";
            if (entry.Key == "SprayChance") return value + "% · 单点 " + (100 - value) + "%";
            if (entry.Key == "AimMode") return new[] { "混合", "头部", "躯干" }[entry.Clamp(value)];
            if (entry.Key == "UtilityMode") return new[] { "关闭", "较少", "正常", "较多", "最高" }[entry.Clamp(value)];
            if (entry.Key == "OpeningSource") return new[] { "原作者路线", "Studio 自定义分路", "模仿玩家路线" }[entry.Clamp(value)];
            if (entry.Key == "AimFocusInitial") return (value / 100.0).ToString("0.00", CultureInfo.InvariantCulture) + "°";
            if (entry.Unit == "ms") return (value / 1000.0).ToString("0.###", CultureInfo.InvariantCulture) + " 秒";
            return value.ToString() + (entry.Unit.Length > 0 ? " " + entry.Unit : "");
        }
    }
}
