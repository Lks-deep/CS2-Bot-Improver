using System.Numerics;

namespace BotCrosshair;

internal readonly record struct OpeningSpawn(int Slot, Vector3 Position);

internal enum DustPlan { Default, Long, DelayedLong, MidToB, Conservative, BRush, SplitA }

internal readonly record struct OpeningRoute(string Name, Vector3 Target, Vector3? Via = null,
    Vector3? Second = null, float Pause = 0, string? Call = null, float Timeout = DustOpenings.Duration,
    Vector3? HoldFocus = null, Vector3? Entry = null, int Grenade = 0)
{
    public static bool Reached(Vector3 position, Vector3 point) =>
        MathF.Abs(position.Z - point.Z) < 74f &&
        Vector2.DistanceSquared(new(position.X, position.Y), new(point.X, point.Y)) < 105f * 105f;
}

internal static class DustOpenings
{
    public const float Duration = 15f;
    public const float InitialRun = 3.2f;

    public static bool QuietApproach(float elapsed, bool finalLeg, float distanceSquared) =>
        elapsed >= InitialRun && finalLeg && distanceSquared < 210f * 210f;

    private static readonly Vector3 LongDoors = new(651, 753, 4);
    private static readonly Vector3 LongCross = new(1070, 2179, 8);
    private static readonly Vector3 TunnelMouth = new(-1711, 1152, 35);
    internal static readonly Vector3 UpperTunnelEntry = new(-1518, 419, 11);
    internal static readonly Vector3 OutsideMid = new(173, -186, 12);
    internal static readonly Vector3 CtRamp = new(-904, 2184, -75);
    private static readonly Vector3 BDoors = new(-1390, 2290, 6);

    internal static Vector3 SpawnExit(byte team, Vector3 spawn) => team == 3
        ? spawn.X < 265f ? CtRamp : LongCross
        : spawn.X < -920f ? new(-1850,-655,132) : new(-544,-768,114);

    private static readonly OpeningRoute TLong = new("抢 A 大", new(1504, 576, -75), LongDoors,
        new(905, 1033, 4), Call: "我先出 A 大，去争大坑。", Timeout: 20f);
    private static readonly OpeningRoute TLongSupport = new("跟 A 大", new(1271, 949, 2), LongDoors,
        new(811, 977, 3), Call: "我跟第二身位，帮你补枪。", Timeout: 20f);
    private static readonly OpeningRoute TShort = new("A 小", new(317, 1787, 88), new(239, 1473, 3), Entry: OutsideMid);
    private static readonly OpeningRoute TShortSupport = new("跟 A 小", new(239, 1473, 3), Entry: OutsideMid);
    private static readonly OpeningRoute TMid = new("控中路", new(-468, 1296, -118), Entry: OutsideMid);
    private static readonly OpeningRoute TB = new("摸 B 洞", new(-1964, 1651, 36), TunnelMouth, Entry: UpperTunnelEntry);
    private static readonly OpeningRoute DelayedLong = TLong with
    {
        Name = "第二时间打 A 大", Via = new(588, 643, 4), Second = LongDoors, Pause = 2.6f,
        Call = "我在 A 大门外先等一下，第二时间再拉。"
    };
    private static readonly OpeningRoute MidB = new("中路夹 B", new(-1936, 2208, 3),
        new(-481, 1758, -120), BDoors, Call: "我从中门转 B，B 洞可以跟进。", Timeout: 22f, Entry: OutsideMid);
    private static readonly OpeningRoute UpperB = new("B 洞夹 B", new(-1936, 2208, 3),
        new(-1964, 1651, 36), Pause: 1.6f, Timeout: 22f, Entry: UpperTunnelEntry);
    public static readonly OpeningRoute LongFlash = new("A 大闪光支援", new(568, 389, 4), Grenade: 43, Pause: 3.2f,
        Call: "我跟到 A 大门外支援，你们注意闪。");
    public static readonly OpeningRoute CtLongFlash = new("A 大反清闪", new(1267, 2042, 5), Grenade: 43, Pause: 3.2f,
        Call: "我跟过来给你们丢反清闪。");
    public static readonly OpeningRoute SuicideAwp = new("暗道架狙", new(-474, -82, 110), Pause: 2.4f,
        Call: "我带狙去暗道架沙地过点。");

    public static bool AwpSpawn(Vector3 position) =>
        position.X is > -550 and < -205 && position.Y is > -720 and < -430 &&
        Vector2.DistanceSquared(new(position.X, position.Y), new(-474, -82)) < 490f * 490f;

    public static bool IsLongFlash(OpeningRoute route) => route.Grenade == 43;

    // Front two keep their routes. B's anchor remains in place when the rear player changes role.
    public static void AssignLongUtility(Dictionary<int, OpeningRoute> roles, byte team, Func<int, int, bool> has, Func<int,bool>? learnedFlash = null)
    {
        var rear = roles.Where(p => p.Value.Name is "控中路" or "看中门" or "A 小" or "守 A 小" or "跟 A 小")
            .OrderByDescending(p => p.Value.Name is "控中路" or "看中门").Select(p => p.Key).ToList();
        int flash = rear.FindIndex(slot => has(slot, 43) && learnedFlash?.Invoke(slot) == true);
        if (flash < 0) flash = rear.FindIndex(slot => has(slot, 43));
        if (flash >= 0)
        {
            roles[rear[flash]] = team == 2 ? LongFlash : CtLongFlash;
            rear.RemoveAt(flash);
        }
        foreach (int slot in rear)
        {
            int fire = team == 2 ? 46 : 48;
            int grenade = has(slot, 44) ? 44 : has(slot, fire) ? fire : 0;
            if (grenade == 0) continue;
            Vector3 release = team == 3 ? new(1273, 1186, 3) :
                grenade == 44 ? new(639, 227, 2) : new(724, 404, 4);
            roles[slot] = new("A 门道具支援", release, Pause: 3.2f, Grenade: grenade,
                Call: "我帮你们清 A 门，留意队友位置。");
            break;
        }
    }

    private static readonly OpeningRoute CtLong = new("抢 A 大", new(1326, 1213, -2), LongCross,
        Call: "我抢 A 大，后面有闪可以给我反清。", HoldFocus: new(905, 1033, 66));
    private static readonly OpeningRoute CtLongSupport = new("补 A 大", new(1408, 1472, -7), LongCross, HoldFocus: new(905, 1033, 66));
    private static readonly OpeningRoute CtShort = new("守 A 小", new(425, 2222, 99), HoldFocus: new(350, 2000, 161));
    private static readonly OpeningRoute CtMid = new("看中门", new(-533, 2106, -119), HoldFocus: new(-481, 1758, -58));
    private static readonly OpeningRoute CtB = new("守 B", new(-1936, 2208, 3), BDoors, HoldFocus: new(-2003, 1788, 95), Entry: CtRamp);
    private static readonly OpeningRoute CtBDoors = new("守 B 门补防", new(-1628, 2466, 6), HoldFocus: new(-1390, 2290, 68), Entry: CtRamp);
    private static readonly OpeningRoute CtShortPush = new("A 小前压", new(317, 1787, 88), CtShort.Target,
        Call: "我走 A 小前压一波。");
    private static readonly OpeningRoute CtMidPush = new("中路前压", new(-481, 1758, -120), CtMid.Target,
        Call: "我从中门前压。");
    private static readonly OpeningRoute TLongHold = new("A 大门外架枪", new(588, 643, 4),
        HoldFocus: new(651, 753, 66), Call: "我先架 A 大门口，等他们露头。");
    private static readonly OpeningRoute TShortHold = new("A 小慢排", new(239, 1473, 3),
        HoldFocus: new(362, 1580, 69), Entry: OutsideMid);
    private static readonly OpeningRoute TMidHold = new("中路架枪", new(-468, 1296, -118),
        HoldFocus: new(-481, 1758, -58), Entry: OutsideMid);
    private static readonly OpeningRoute TBHold = new("停在 B 洞口", new(-1802, 1195, 36),
        HoldFocus: new(-1964, 1651, 98), Entry: UpperTunnelEntry);
    private static readonly OpeningRoute CtLongHold = new("架 A 大过点", LongCross,
        HoldFocus: new(1341, 1956, 64));
    private static readonly Vector3[] RushPositions = [new(-2010, 1964, 5), new(-1776, 1991, 1),
        new(-2105, 2247, 4), new(-1712, 2303, 3), new(-1973, 2484, 27)];
    private static readonly string[] RushRoles = ["冲 B 洞·首进", "冲 B 洞·补枪", "冲 B 洞·清近角", "冲 B 洞·看门", "冲 B 洞·断后"];
    private static readonly OpeningRoute RushB = UpperB with { Name = "冲 B 洞", Pause = 0f };

    public static DustPlan Pick(byte team, int bots, bool lowEconomy, int aggression, int rushWeight,
        DustPlan? previous, DustPlan? recent, Random random)
    {
        if (bots < 2) return DustPlan.Default;
        int pace = Math.Clamp(aggression, 0, 100);
        var choices = new List<(DustPlan Plan, int Weight)>
        {
            (DustPlan.Default, 48),
            (DustPlan.Conservative, 14 + (100 - pace) / 2),
            (DustPlan.Long, 10 + pace / 2)
        };
        if (bots >= 4)
        {
            choices.Add((DustPlan.DelayedLong, 18 + (100 - pace) / 4));
            choices.Add((DustPlan.MidToB, team == 2 ? (lowEconomy ? 5 : 12) : 20));
            if (team == 2 && bots >= 5 && !lowEconomy) choices.Add((DustPlan.SplitA, 24));
        }
        if (team == 2 && bots >= 3 && lowEconomy && rushWeight > 0)
            choices.Add((DustPlan.BRush, rushWeight + pace / 3));
        bool previousB = previous is DustPlan.BRush or DustPlan.MidToB;
        choices.RemoveAll(option => option.Plan == previous ||
            (team == 2 && previousB && option.Plan is DustPlan.BRush or DustPlan.MidToB));
        int total = choices.Sum(option => option.Plan == recent ? Math.Max(1, option.Weight / 3) : option.Weight);
        int draw = random.Next(total);
        foreach (var option in choices)
        {
            draw -= option.Plan == recent ? Math.Max(1, option.Weight / 3) : option.Weight;
            if (draw < 0) return option.Plan;
        }
        return DustPlan.Default;
    }

    public static string Name(byte team, DustPlan plan) => (team, plan) switch
    {
        (2, DustPlan.Long) => "先抢 A 大，中路和 B 洞留人",
        (2, DustPlan.DelayedLong) => "A 大第二时间，中路先控图",
        (2, DustPlan.MidToB) => "中路夹 B，B 洞配合",
        (2, DustPlan.Conservative) => "先慢排架枪，等对面露信息",
        (2, DustPlan.BRush) => "经济局，抱团 Rush B",
        (2, DustPlan.SplitA) => "A 大两人先控门，A 小两人分路夹 A",
        (2, _) => "开局默认，分路控图",
        (3, DustPlan.Long) => "多一人补 A 大",
        (3, DustPlan.DelayedLong) => "A 小拿信息",
        (3, DustPlan.MidToB) => "中门拿信息",
        (3, DustPlan.Conservative) => "稳住第一道交汇口",
        _ => "开局各守交汇口"
    };

    public static Dictionary<int, OpeningRoute> Assign(byte team, DustPlan plan, IEnumerable<OpeningSpawn> spawns,
        float hold = 2.8f, float delay = 3f, Random? variation = null)
    {
        var assignments = new Dictionary<int, OpeningRoute>();
        // Choose a covered Long setup and a matching trade position for this round.
        bool playPit = variation?.Next(2) == 1;
        var ctEntry = playPit ? CtLong with { Target = new(1504,576,-75), Second = new(1408,1472,-7) } : CtLong;
        var ctTrade = playPit ? CtLongSupport with { Target = new(1326,1213,-2) } : CtLongSupport;
        if (variation != null)
        {
            hold *= 0.85f + variation.NextSingle() * 0.30f;
            delay *= 0.85f + variation.NextSingle() * 0.30f;
        }
        if (team is not (2 or 3)) return assignments;

        bool ct = team == 3;
        var pool = spawns.OrderBy(s => Vector3.DistanceSquared(s.Position, ct ? LongCross : LongDoors))
            .ThenBy(s => s.Slot).ToList();
        if (pool.Count < 4 && plan is DustPlan.DelayedLong or DustPlan.MidToB) plan = DustPlan.Default;
        if (pool.Count == 0) return assignments;
        if (!ct && plan == DustPlan.SplitA && pool.Count >= 5)
        {
            OpeningRoute[] lanes = [TLong, TLongSupport, TMid with { Call = "我控中路，带闪就支援 A 大。" },
                TShort with { Call = "我们两个人走 A 小。" }, TShortSupport];
            for (int i = 0; i < pool.Count; i++)
                assignments.Add(pool[i].Slot, i < lanes.Length ? lanes[i] : TBHold);
            return assignments;
        }
        if (!ct && plan == DustPlan.BRush && pool.Count >= 3)
        {
            var line = pool.OrderBy(spawn => Vector3.DistanceSquared(spawn.Position, TunnelMouth)).ToArray();
            for (int i = 0; i < line.Length; i++)
            {
                var route = i == 0 ? RushB with { Call = "经济局走 B 洞，我第一个进，跟我补枪。" } : RushB;
                assignments.Add(line[i].Slot, route with { Name = RushRoles[i % RushRoles.Length], Target = RushPositions[i % RushPositions.Length] });
            }
            return assignments;
        }
        if (pool.Count == 1)
        {
            var only = pool[0];
            bool bSpawn = only.Position.X < (ct ? -260f : -380f);
            assignments.Add(only.Slot, bSpawn ? (ct ? CtB : TB) : (ct ? CtLong : TLong));
            return assignments;
        }

        var bestLong = pool[0];
        pool.RemoveAt(0);
        if (plan == DustPlan.Long && pool.Count <= 2)
        {
            assignments.Add(bestLong.Slot, ct ? ctEntry : TLong);
            assignments.Add(pool[0].Slot, ct ? ctTrade : TLongSupport);
            if (pool.Count == 2) assignments.Add(pool[1].Slot, ct ? CtMid : TMid);
            return assignments;
        }
        bool pairedDefault = !ct && plan == DustPlan.Default && pool.Count >= 2;
        var bCandidates = plan == DustPlan.Long || pairedDefault ? pool.Skip(1) : pool;
        var bestB = bCandidates.MinBy(s => Vector3.DistanceSquared(s.Position, ct ? BDoors : TunnelMouth));
        pool.Remove(bestB);
        assignments.Add(bestLong.Slot, (ct, plan) switch
        {
            (true, DustPlan.Conservative) => CtLongHold with { Pause = hold },
            (true, DustPlan.Long) => ctEntry,
            (true, _) => CtLongHold,
            (false, DustPlan.DelayedLong) => DelayedLong with { Pause = delay },
            (false, DustPlan.MidToB) => TLongHold with { Name = "守 A 门断后", Pause = hold },
            (false, DustPlan.Conservative) => TLongHold with { Pause = hold },
            (false, DustPlan.Default) when !pairedDefault => TLongHold,
            _ => TLong
        });
        assignments.Add(bestB.Slot, (ct, plan) switch
        {
            (true, DustPlan.Conservative) => CtB with { Pause = hold, HoldFocus = new(-2003, 1788, 95) },
            (true, _) => CtB,
            (false, DustPlan.MidToB) => UpperB,
            (false, DustPlan.Conservative) => TBHold with { Pause = hold },
            _ => TB
        });

        OpeningRoute[] remaining = (ct, plan) switch
        {
            (true, DustPlan.Long) => [ctTrade, CtMid, CtShort],
            (true, DustPlan.DelayedLong) => [CtMid, CtShortPush, CtShort],
            (true, DustPlan.MidToB) => [CtShort, CtMidPush, CtBDoors],
            (true, DustPlan.Conservative) => [CtMid with { Pause = hold, HoldFocus = new(-481, 1758, -58) },
                CtShort with { Pause = hold, HoldFocus = new(385, 1995, 161) }, CtBDoors],
            (true, _) => [CtMid, CtShort, CtBDoors],
            (false, DustPlan.Long) => [TLongSupport, TMid, TShort],
            (false, DustPlan.Default) when pairedDefault => [TLongSupport, TMid, TShort],
            (false, DustPlan.DelayedLong) => [TLongSupport with
                { Via = DelayedLong.Via, Second = LongDoors, Pause = delay }, TMid, TShort],
            (false, DustPlan.MidToB) => [MidB with { Target = new(-1712, 2303, 3) }, MidB with { Name = "中门跟进补枪", Target = new(-1628, 2466, 6), Call = null }, UpperB with { Name = "B 洞跟进断后", Target = new(-2010, 1964, 5) }],
            (false, DustPlan.Conservative) => [TMidHold with { Pause = hold }, TShortHold with { Pause = hold },
                TShortSupport with { Target = new(327, 1386, 4) }],
            _ => [TMid, TShort, TShortSupport]
        };
        if (!pairedDefault && plan == DustPlan.Default && variation?.Next(2) == 1 && pool.Count >= 2)
            (remaining[0], remaining[1]) = (remaining[1], remaining[0]);
        OpeningRoute[] reserves = ct ? [CtBDoors, CtShort, CtLongSupport, CtMid]
            : plan == DustPlan.MidToB ? [UpperB, MidB] : [TShortSupport, TBHold, TLongSupport, TMidHold];
        for (int i = 0; i < pool.Count; i++)
        {
            var route = i < remaining.Length ? remaining[i] : reserves[(i - remaining.Length) % reserves.Length];
            if (variation != null && route == TLongSupport && variation.Next(2) == 1)
                route = route with { Target = new(1075, 1051, 3) };
            assignments.Add(pool[i].Slot, route);
        }
        return assignments;
    }
}
