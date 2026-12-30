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
    private static readonly OpeningRoute TLongThird = new("A 大第三身位", new(1370, 1190, 3),
        Call: "我跟紧前两个人，留下补枪距离。", Timeout: 20f);
    private static readonly OpeningRoute TLongBackup = new("A 大后点补枪", new(1115, 1110, 3),
        Call: "我手里没闪，就跟在后面补枪。", Timeout: 20f);
    private static readonly OpeningRoute TBFollow = new("B 洞跟进", new(-1810, 2025, 5), Via: TunnelMouth, Entry: UpperTunnelEntry,
        Call: "我跟进 B 洞，和前面的人错开位置。", Timeout: 22f);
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
    private static readonly OpeningRoute CtLongThird = new("A 大后点补位", new(1148, 2055, 8), HoldFocus: new(905, 1033, 66), Call: "我在 A 大后点补位，留出前两个人。");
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
        (2, DustPlan.Long) => "四人打 A 大，留一人中路接应",
        (2, DustPlan.DelayedLong) => "A 大第二时间，B 洞与中路先控图",
        (2, DustPlan.MidToB) => "A 门有人断后，B 洞与中门夹 B",
        (2, DustPlan.Conservative) => "A 大与 B 洞先架住，另一路看信息再走",
        (2, DustPlan.BRush) => "经济局，抱团 Rush B",
        (2, DustPlan.SplitA) => "A 大两人，A 小两人，中路接应",
        (2, _) => "常规进攻：A 大两人、B 洞两人、中路一人",
        (3, DustPlan.Long) => "多一人守 A 大，B 点双人，中路观察",
        (3, DustPlan.DelayedLong) => "A 小先拿信息，B 点与中路稳住",
        (3, DustPlan.MidToB) => "B 门双人，中门观察，A 小补位",
        (3, DustPlan.Conservative) => "A 大、B 点和中路先站住各自交汇口",
        _ => "常规防守：A 大三人、B 点两人、中路一人"
    };

    private static int RoleLane(OpeningRoute route)
    {
        if (route.Name.Contains("中")) return 2;
        if (route.Name.Contains("B")) return 1;
        if (route.Name.Contains("A 小")) return 2;
        return 0;
    }

    private static int SpawnLane(bool ct, Vector3 spawn)
    {
        if (ct) return spawn.X >= 300 ? 0 : spawn.X <= 195 ? 1 : 2;
        return spawn.X >= -730 ? 0 : spawn.X <= -820 ? 1 : 2;
    }

    private static Vector3 Anchor(OpeningRoute route) => route.Entry ?? route.Via ?? route.Target;

    private static List<OpeningRoute> PlannedRoles(bool ct, DustPlan plan, int count, float hold, float delay,
        OpeningRoute ctEntry, OpeningRoute ctTrade)
    {
        var roles = new List<OpeningRoute>();
        if (ct)
        {
            int longCount = plan == DustPlan.Long ? (count >= 5 ? 3 : count >= 2 ? 2 : 1)
                : count >= 6 ? 3 : count >= 4 ? 2 : 1;
            int bCount = plan == DustPlan.Long ? (count >= 6 ? 2 : count >= 4 ? 1 : 0)
                : count >= 5 ? 2 : count >= 2 ? 1 : 0;
            bool conservative = plan == DustPlan.Conservative;
            var lead = conservative ? ctEntry with { Pause = hold } : ctEntry;
            var trade = conservative ? ctTrade with { Pause = hold } : ctTrade;
            var third = conservative ? CtLongThird with { Pause = hold } : CtLongThird;
            var b = plan == DustPlan.MidToB ? CtB : conservative ? CtB with { Pause = hold } : CtB;
            var back = conservative ? CtBDoors with { Pause = hold } : CtBDoors;
            var mid = plan == DustPlan.MidToB ? CtMidPush : conservative ? CtMid with { Pause = hold } : CtMid;
            for (int i = 0; i < longCount; i++) roles.Add(i == 0 ? lead : i == 1 ? trade : third);
            for (int i = 0; i < bCount; i++) roles.Add(i == 0 ? b : back);
            if (roles.Count < count) roles.Add(mid);
            if (roles.Count < count) roles.Add(CtShort);
            if (roles.Count < count) roles.Add(CtMidPush);
        }
        else
        {
            if (plan == DustPlan.BRush && count >= 3)
            {
                for (int i = 0; i < count; i++)
                    roles.Add(RushB with { Name = RushRoles[i % RushRoles.Length], Target = RushPositions[i % RushPositions.Length], Call = i == 0 ? "经济局走 B 洞，我第一个进，跟我补枪。" : null });
                return roles;
            }
            if (plan == DustPlan.SplitA && count >= 4)
            {
                roles.AddRange([TLong, TLongSupport, TShort, TShortSupport]);
                if (count >= 5) roles.Add(TMid with { Call = "我控中路，带闪就支援 A 大。" });
                for (int i = 5; i < count; i++) roles.Add(TShortHold with { Pause = hold });
                return roles;
            }
            if (plan == DustPlan.MidToB && count >= 4)
            {
                roles.Add(TLongHold with { Name = "守 A 门断后", Pause = hold });
                roles.Add(TB);
                roles.Add(TBFollow);
                roles.Add(MidB with { Target = new(-1712, 2303, 3), Call = "我从 B 窗近点跟进，别和我挤同一条线。" });
                roles.Add(MidB with { Name = "中门跟进补枪", Target = new(-1628, 2466, 6), Call = null });
                if (count >= 6) roles.Add(TShortHold with { Pause = hold });
                return roles;
            }
            if (plan == DustPlan.Conservative)
            {
                roles.Add(TLongHold with { Pause = hold });
                if (count >= 2) roles.Add(TLongSupport with { Pause = hold });
                if (count >= 4) roles.Add(TMidHold with { Pause = hold });
                if (count >= 3) roles.Add(TBHold with { Pause = hold });
                if (count >= 5) roles.Add(TShortHold with { Pause = hold });
                while (roles.Count < count) roles.Add(TLongThird);
                return roles;
            }
            if (plan == DustPlan.Long)
            {
                roles.AddRange([TLong, TLongSupport, TLongThird, LongFlash]);
                if (count >= 5) roles.Add(TMid);
                if (count >= 6) roles.Add(TShort);
                while (roles.Count > count) roles.RemoveAt(roles.Count - 1);
                while (roles.Count < count) roles.Add(TShortHold with { Pause = hold });
                return roles;
            }
            if (plan == DustPlan.DelayedLong)
            {
                roles.Add(DelayedLong with { Pause = delay });
                if (count >= 2) roles.Add(TLongSupport with { Via = DelayedLong.Via, Second = LongDoors, Pause = delay });
                if (count >= 4) roles.Add(TLongThird);
                if (count >= 3) roles.Add(TB);
                if (count >= 5) roles.Add(TMid);
                while (roles.Count < count) roles.Add(TShortHold with { Pause = hold });
                return roles;
            }
            // Regular attack: two on Long, two in B tunnels, one controlling Mid.
            int longCount = count >= 4 ? 2 : 1;
            int bCount = count >= 5 ? 2 : count >= 2 ? 1 : 0;
            for (int i = 0; i < longCount; i++) roles.Add(i == 0 ? TLong : TLongSupport);
            for (int i = 0; i < bCount; i++) roles.Add(i == 0 ? TB : TBFollow);
            if (roles.Count < count) roles.Add(count >= 6 ? TShort : TMid);
            if (roles.Count < count) roles.Add(TMid);
            if (roles.Count < count) roles.Add(TShortHold with { Pause = hold });
        }
        while (roles.Count > count) roles.RemoveAt(roles.Count - 1);
        return roles;
    }

    public static Dictionary<int, OpeningRoute> Assign(byte team, DustPlan plan, IEnumerable<OpeningSpawn> spawns,
        float hold = 2.8f, float delay = 3f, Random? variation = null, Vector3? humanSpawn = null)
    {
        var assignments = new Dictionary<int, OpeningRoute>();
        if (team is not (2 or 3)) return assignments;
        bool ct = team == 3;
        var pool = spawns.DistinctBy(s => s.Slot).OrderBy(s => s.Slot).ToList();
        if (pool.Count == 0) return assignments;
        if (pool.Count == 1 && !humanSpawn.HasValue)
        {
            var only = pool[0];
            int lane = SpawnLane(ct, only.Position);
            assignments.Add(only.Slot, lane == 1 ? (ct ? CtB : TB) : lane == 2 ? (ct ? CtMid : TMid) : (ct ? CtLong : TLong));
            return assignments;
        }

        bool playPit = variation?.Next(2) == 1;
        var ctEntry = playPit ? CtLong with { Target = new(1504,576,-75), Second = new(1408,1472,-7), HoldFocus = new(1504,576,66) } : CtLong;
        var ctTrade = playPit ? CtLongSupport with { Target = new(1326,1213,-2) } : CtLongSupport;
        if (variation != null)
        {
            hold *= 0.85f + variation.NextSingle() * 0.30f;
            delay *= 0.85f + variation.NextSingle() * 0.30f;
        }

        int total = pool.Count + (humanSpawn.HasValue ? 1 : 0);
        var roles = PlannedRoles(ct, plan, total, hold, delay, ctEntry, ctTrade);
        if (humanSpawn is { } human)
        {
            int lane = SpawnLane(ct, human);
            int index = roles.FindIndex(role => RoleLane(role) == lane);
            if (index < 0) index = roles.Count - 1;
            if (index >= 0) roles.RemoveAt(index);
        }

        var available = pool.ToList();
        var remainingRoles = new List<OpeningRoute>(roles);
        // Match each lane's own spawns first. That keeps Long-side spawns on
        // Long routes, B-side spawns in or near B, and the middle spawn on Mid.
        // Any extra role then takes the nearest remaining spawn without
        // leaving a bot on native pathing or piling everyone on one lane.
        for (int lane = 0; lane < 3; lane++)
        {
            var laneRoles = remainingRoles.Where(role => RoleLane(role) == lane).ToList();
            var laneSpawns = available.Where(spawn => SpawnLane(ct, spawn.Position) == lane).ToList();
            int pairs = Math.Min(laneRoles.Count, laneSpawns.Count);
            for (int i = 0; i < pairs; i++)
            {
                var role = laneRoles[i];
                var chosen = laneSpawns.OrderBy(spawn => Vector3.DistanceSquared(spawn.Position, Anchor(role)))
                    .ThenBy(spawn => spawn.Slot).First();
                assignments[chosen.Slot] = role;
                laneSpawns.Remove(chosen);
                available.Remove(chosen);
                remainingRoles.Remove(role);
            }
        }
        while (available.Count > 0 && remainingRoles.Count > 0)
        {
            var role = remainingRoles[0];
            var chosen = available.OrderBy(spawn => Vector3.DistanceSquared(spawn.Position, Anchor(role)))
                .ThenBy(spawn => spawn.Slot).First();
            assignments[chosen.Slot] = role;
            remainingRoles.RemoveAt(0);
            available.Remove(chosen);
        }
        // Extra humans in a LAN room can leave bots unassigned. Reserve roles for
        // every remaining bot instead of leaving native pathing unassigned.
        var reserves = ct ? new[] { CtMid, CtLong, CtLongThird, CtB, CtBDoors, CtShort }
            : new[] { TMid, TShort, TBHold, TLongSupport, TLongThird, TBFollow };
        for (int i = 0; i < available.Count; i++)
            assignments[available[i].Slot] = reserves[i % reserves.Length];
        return assignments;
    }
}
