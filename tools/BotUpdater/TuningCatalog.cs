using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace BotStudio
{
    public sealed class TuningParameter
    {
        public readonly string Key, Group, Section, Label, Unit, Detail;
        public readonly int Min, Max, Default, Step;

        public TuningParameter(string key, string group, string section, string label, string unit, int min, int max,
            int value, int step, string detail)
        {
            Key = key; Group = group; Section = section; Label = label; Unit = unit;
            Min = min; Max = max; Default = value; Step = step; Detail = detail;
        }

        public int Clamp(int value) { return Math.Max(Min, Math.Min(Max, value)); }
    }

    public static class TuningCatalog
    {
        public const string Combat = "火力与瞄准", Tactics = "战术与身法", Native = "原版参数";
        private const string CombatMode = "交火模式", Shooting = "开枪节奏", Tracking = "看见敌人后的瞄准",
            PreAim = "看见敌人前的瞄准", Opening = "开局路线", Plans = "沙二战术偏好", Movement = "走路与探身",
            Countdown = "开局准备动作", EndRound = "回合结束动作", Team = "报点与发刀", Presets = "对局预设",
            Ability = "难度与准度", AttackView = "交火时的镜头", TravelView = "赶路时的镜头", Audio = "人机声音";
        public static readonly IReadOnlyList<TuningParameter> Parameters = Array.AsReadOnly(new[]
        {
            new TuningParameter("CombatSource", Combat, CombatMode, "交火时用哪套规则", "", 0, 1, 0, 1, "原版交火按游戏选的难度来开枪。选 Studio 自定义交火后，可以细调见人的反应、准度和射击习惯。"),
            new TuningParameter("ReactionTime", Combat, Shooting, "看到敌人后多久开始瞄", "ms", 80, 650, 250, 5, "0.25 秒就是四分之一秒。调高会慢半拍才把准心转向敌人，调低会更快反应。"),
            new TuningParameter("AttackDelay", Combat, Shooting, "瞄好以后多久扣扳机", "ms", 0, 400, 90, 5, "调高会在瞄准后再多等一会儿。调到 0 秒就取消这段额外等待。"),
            new TuningParameter("SprayChance", Combat, Shooting, "一发一发点，还是按住一直打", "%", 0, 100, 65, 1, "适用于能按住连发的枪。0% 每次只打一发；100% 总是尝试按住连发；65% 约十次交火有六七次连发。"),
            new TuningParameter("Firepower", Combat, Shooting, "一发接一发打得有多快", "%", 0, 100, 46, 1, "调高会缩短一枪到下一枪的间隔，主要影响只能一发一发打的枪，也会影响连发枪单点时的额外等待。"),
            new TuningParameter("BurstLength", Combat, Shooting, "连发枪单点后的最短等待", "ms", 100, 1300, 330, 10, "连发枪选择只打一发时，至少等这么久才打下一发。数值越小，连续单点越快。"),
            new TuningParameter("BurstRest", Combat, Shooting, "连发枪单点后再多等一点", "ms", 0, 900, 230, 10, "在最短等待之外再加一段停顿。射击速度也会影响这段停顿，调到 0 秒取消额外等待。"),
            new TuningParameter("AimPrecision", Combat, Tracking, "瞄敌人时准心有多准", "%", 0, 100, 68, 1, "数值越低，准心越容易偏离目标。100% 去掉人为加入的瞄准偏差，实际命中仍看距离、后坐力和遮挡。"),
            new TuningParameter("HeadAim", Combat, Tracking, "有多常优先瞄敌人的头", "%", 0, 100, 34, 1, "调高更常先瞄头，调低更常先瞄上胸。头被挡住时，人机可以改瞄能看到的位置。"),
            new TuningParameter("AimSpeed", Combat, Tracking, "见人后转头有多快", "°/s", 90, 550, 245, 5, "数值越高，准心越快拉向敌人。用上足够的玩家录制时，人机可以采用录制中的转头速度。"),
            new TuningParameter("AimAcceleration", Combat, PreAim, "准心转动时起步有多快", "°/s²", 250, 4000, 1550, 25, "调高会更快从慢速转向加到全速。调低让准心起步更缓。自定义交火时，见敌后的转头也受它影响。"),
            new TuningParameter("PreAimSpeed", Combat, PreAim, "提前瞄路口时转头有多快", "°/s", 35, 250, 112, 1, "还没看见敌人时，准心在可能出人的路口之间转动。数值越高，换看的速度越快。"),
            new TuningParameter("PreAimCone", Combat, PreAim, "提前找瞄点时能看多宽", "°", 18, 75, 44, 1, "调高可以把更偏向侧面的路口选作瞄点。调低时更常在当前视线附近找位置。"),
            new TuningParameter("OpeningSource", Tactics, Opening, "开局按哪套路线走", "", 0, 2, 0, 1, "原作者路线由游戏寻路。Studio 自定义分路按出生位分工。打开学习后会自动切到模仿玩家路线：有匹配录制的人机复刻你的整段操作，其余人机按站位分路继续走。"),
            new TuningParameter("Aggression", Tactics, Plans, "开局更爱抢点还是先观察", "%", 0, 100, 44, 1, "调高更喜欢快攻和抢 A 大，调低更喜欢先看路口、等消息再推进。人数和之前的打法也会影响这局怎么走。"),
            new TuningParameter("EcoBRush", Tactics, Plans, "没钱买好枪时有多爱冲 B", "%", 0, 100, 65, 1, "进攻方钱少时，调高会更常全队快速打 B。具体这一局仍会参考人数和前几局的战术。"),
            new TuningParameter("OpeningHold", Tactics, Plans, "先守住路口多久再走", "ms", 600, 6000, 2800, 50, "选到保守打法时，人机先瞄着路口看一会儿。调高会多等一会儿，调低会更早往前走。"),
            new TuningParameter("DelayedAttack", Tactics, Plans, "晚一点打 A 大时先等多久", "ms", 700, 6500, 3000, 50, "选择晚点出 A 门时，队伍会先在门外等。调低让队伍早一点出门，调高会多等一会儿。"),
            new TuningParameter("Teamwork", Tactics, Plans, "更愿意一起行动还是各走各的", "%", 0, 100, 90, 1, "调高会让游戏内置的人机更愿意跟队友行动。同时选中 Studio 自定义分路和自定义交火时生效。"),
            new TuningParameter("QuietClutch", Tactics, Movement, "只剩自己时尽量轻声走", "", 0, 1, 1, 1, "只剩自己且来得及的时候，开启后会尝试慢走以减少脚步声。要赶时间或附近有危险时会调整。"),
            new TuningParameter("FriendlySteps", Tactics, Movement, "附近队友跑起来时也跟着跑", "", 0, 1, 1, 1, "开启后，附近队友已经发出跑步声时，人机在合适的情况下会跟着跑。"),
            new TuningParameter("ShoulderChance", Tactics, Movement, "瞄路口时有多常左右探一下", "%", 0, 100, 50, 1, "双侧有空间时，人机会横移一下看看路口再缩回来。0% 关掉这种小动作，调高更常做。"),
            new TuningParameter("ShoulderSpeed", Tactics, Movement, "左右探一下时动得有多快", "%", 12, 60, 31, 1, "调低是轻轻横移，调高更快地往侧边走。没有移动空间时人机会停下。"),
            new TuningParameter("SpinChance", Tactics, Movement, "拿刀撞见敌人时有多常跳着转身", "%", 0, 100, 20, 1, "人机拿刀赶路，近处突然见敌又有枪可切时才可能做。0% 关掉这种跳法，调高更常尝试。"),
            new TuningParameter("FreezeSweepScale", Tactics, Countdown, "倒计时转头和点头的幅度", "%", 25, 250, 100, 5, "100% 是默认幅度，150% 是默认的一倍半。适用于部分自动准备动作。玩家录制会按录制时的幅度播放。"),
            new TuningParameter("UtilityCalls", Tactics, Team, "听到敌人丢道具时在队聊提醒", "", 0, 1, 1, 1, "开启后会在队伍聊天里说出道具的大致位置。那边连续出现道具时，也会提醒队友敌人可能要打过来。"),
            new TuningParameter("AutoKnife", Tactics, Team, "人机主动给队友发同款刀", "", 0, 1, 1, 1, "开启后，每回合符合条件的人机会给存活的队友发同款刀。外观页里的按键要刀可以单独开关。"),
            new TuningParameter("Skill", Native, Ability, "人机的整体交火水平", "%", 0, 100, 72, 1, "调高会给游戏内置的人机配置更高的交火水平。难度变化也会随着武器和对局情况而不同。"),
            new TuningParameter("AimFocusInitial", Native, Ability, "刚看到敌人时准心偏多少", "°×100", 0, 1200, 165, 5, "调高后，刚开始瞄时准心离敌人更远，第一枪更容易打偏。0 度表示没有这项额外偏差。"),
            new TuningParameter("AimFocusDecay", Native, Ability, "瞄歪之后收回准心的速度", "%", 0, 100, 27, 1, "调高后，人机会更快把已偏开的准心拉回目标附近。"),
            new TuningParameter("AimFocusOffsetScale", Native, Ability, "跟着移动的敌人瞄时偏多少", "%", 0, 99, 12, 1, "调高以后，敌人横向跑动时，人机的准心更容易偏离敌人。"),
            new TuningParameter("AimFocusInterval", Native, Ability, "隔多久重新调整一次准心", "ms", 0, 1000, 120, 5, "例如 0.12 秒调整一次。隔得越短，目标改变方向后就越快重新瞄。"),
            new TuningParameter("LookAccelAtk", Native, AttackView, "交火时转头起步有多快", "°/s²", 200, 10000, 2650, 25, "调高以后，敌人突然从侧面出现时，人机的视角能更快加速转过去。"),
            new TuningParameter("LookStiffAtk", Native, AttackView, "交火时准心追着人有多紧", "", 25, 1200, 330, 5, "调高以后，敌人左右移动时，人机转动准心跟上去的力度更大。"),
            new TuningParameter("LookDampAtk", Native, AttackView, "交火时快瞄到人了怎么减速", "", 5, 180, 48, 1, "调高以后，快瞄到目标时减速更明显，可以少一点转过头再往回拉。"),
            new TuningParameter("LookAccelNormal", Native, TravelView, "赶路时转头起步有多快", "°/s²", 200, 8000, 1550, 25, "调高以后，人机由直视前方转向另一个方向时会更快加速。"),
            new TuningParameter("LookStiffNormal", Native, TravelView, "赶路时要看某处的转向力度", "", 20, 800, 230, 5, "数值越高，当前视线和要看的位置差得越远时，人机越快用力转过去。"),
            new TuningParameter("LookDampNormal", Native, TravelView, "赶路时快转到位置了怎么减速", "", 5, 180, 56, 1, "调高以后，视角快转到指定方向时减速更明显，能更稳地停下来。"),
            new TuningParameter("VoicePitch", Native, Audio, "人机电台说话的音调", "", 50, 180, 100, 1, "100 是原声。调高声音更尖，调低声音更低沉。"),
            new TuningParameter("AimMode", Combat, Presets, "原版人机更常瞄哪里", "", 0, 2, 0, 1, "可以偏向瞄头、偏向瞄胸口，或由原版人机混合选择。Studio 自定义交火可另调瞄头概率。"),
            new TuningParameter("UtilityMode", Tactics, Presets, "人机有多常买和丢投掷物", "", 0, 4, 2, 1, "调高后，人机更常花自己的钱买闪光、烟雾和手雷，也更常找机会使用。每次投掷都会用掉背包里的一件。"),
            new TuningParameter("TauntChance", Tactics, EndRound, "最后击杀嘲讽概率", "%", 0, 100, 20, 1, "赢下回合且由人机击杀最后一名敌人后，按这个概率挑选一次嘲讽动作。动作可能是靠近尸体开枪扫射，或靠近后对着尸体反复蹲起。设为 0 就完全关闭。")
        });

        private static readonly Dictionary<string, TuningParameter> ByKey = Parameters.ToDictionary(value => value.Key);

        public static int Read(Dictionary<string, int> values, string key)
        {
            var entry = ByKey[key];
            int value;
            return values != null && values.TryGetValue(key, out value) ? entry.Clamp(value) : entry.Default;
        }

        internal static IEnumerable<TuningParameter> ForPage(string group)
        {
            return Parameters.Where(item => item.Group == group && item.Section != Presets);
        }

        internal static string Scope(string section)
        {
            if (section == Shooting || section == Tracking || section == Ability || section == AttackView ||
                section == TravelView || section == Audio) return "选 Studio 自定义交火后生效";
            if (section == Plans) return "选 Studio 自定义分路后生效";
            return "";
        }

        public static string Display(TuningParameter entry, int value)
        {
            if (entry.Key == "CombatSource") return value == 1 ? "Studio 自定义交火" : "原版交火";
            if (entry.Max == 1) return value == 1 ? "开启" : "关闭";
            if (entry.Key == "SprayChance") return value + "% · 单点 " + (100 - value) + "%";
            if (entry.Key == "TauntChance") return value + "%";
            if (entry.Key == "AimMode") return new[] { "混合", "头部", "躯干" }[entry.Clamp(value)];
            if (entry.Key == "UtilityMode") return new[] { "关闭", "较少", "正常", "较多", "最高" }[entry.Clamp(value)];
            if (entry.Key == "OpeningSource") return new[] { "原作者路线", "Studio 自定义分路", "模仿玩家路线" }[entry.Clamp(value)];
            if (entry.Key == "AimFocusInitial") return (value / 100.0).ToString("0.00", CultureInfo.InvariantCulture) + "°";
            if (entry.Unit == "ms") return (value / 1000.0).ToString("0.###", CultureInfo.InvariantCulture) + " 秒";
            return value.ToString() + (entry.Unit.Length > 0 ? " " + entry.Unit : "");
        }
    }
}
