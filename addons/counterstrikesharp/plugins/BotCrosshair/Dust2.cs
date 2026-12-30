using System.Numerics;

namespace BotCrosshair;

internal readonly record struct BombResponder(int Slot, Vector3 Position, bool Available, bool Fighting);
internal readonly record struct HuntArea(string Name, Vector3 Position, Vector3 Focus);

internal static class Dust2
{
    private const float CombatPenaltySquared = 300f * 300f;

    private static readonly HuntArea[] HuntAreas = [
        new("匪口", new(-544,-768,114), new(-468,1296,-118)),
        new("暗道", new(-474,-82,110), new(-468,1296,-118)),
        new("A 大", new(588,643,4), new(905,1033,66)),
        new("A 小", new(317,1787,88), new(425,2222,99)),
        new("A 包点", new(425,2222,99), new(350,2000,161)),
        new("中路", new(-468,1296,-118), new(-481,1758,-58)),
        new("B 洞", new(-1802,1195,36), new(-1964,1651,98)),
        new("B 包点", new(-1936,2208,3), new(-2003,1788,95)),
        new("警家", new(597,2367,70), new(350,2340,25))
    ];

    public static byte? AdvantageHuntTeam(int liveT, int liveCt, int timeLeft, bool planted, float elapsed)
    {
        if (planted || timeLeft <= 10 || elapsed < 12f) return null;
        if (liveT >= 2 && liveT > liveCt && liveCt is >= 1 and <= 3) return 2;
        if (liveCt >= 2 && liveCt > liveT && liveT is >= 1 and <= 3) return 3;
        return null;
    }

    public static int HuntCount(int own, int enemy)
    {
        if (own <= 1 || enemy <= 0 || enemy > 3 || own <= enemy) return 0;
        return Math.Min(3, Math.Min(own - 1, enemy + 1));
    }

    public static HuntArea PickHuntArea(Vector3 from, IReadOnlyList<Vector3> known, IReadOnlyList<Vector3> reserved)
    {
        float bestKnown = float.MaxValue;
        HuntArea? contact = null;
        if (known != null)
            foreach (var point in known)
            {
                if (reserved != null && reserved.Any(other => Vector3.DistanceSquared(point, other) < 180f * 180f)) continue;
                float distance = Vector3.DistanceSquared(from, point);
                if (distance >= bestKnown) continue;
                bestKnown = distance;
                contact = new HuntArea(Callout(point) ?? "敌方位置", point, point + new Vector3(0, 0, 62));
            }
        if (contact.HasValue) return contact.Value;

        HuntArea best = HuntAreas[0];
        float bestScore = float.MinValue;
        foreach (var area in HuntAreas)
        {
            if (reserved != null && reserved.Count > 0)
            {
                if (reserved.Any(other => Vector3.DistanceSquared(area.Position, other) < 220f * 220f)) continue;
                float spread = reserved.Min(other => Vector3.DistanceSquared(area.Position, other));
                float score = spread - Vector3.DistanceSquared(from, area.Position) * 0.22f;
                if (score > bestScore) { bestScore = score; best = area; }
            }
            else
            {
                float score = -Vector3.DistanceSquared(from, area.Position);
                if (score > bestScore) { bestScore = score; best = area; }
            }
        }
        return best;
    }

    private static List<BombResponder> OrderedResponders(IEnumerable<BombResponder> candidates, Vector3 bomb) =>
        candidates.Where(candidate => candidate.Available)
            .OrderBy(candidate => Vector3.DistanceSquared(candidate.Position, bomb) + (candidate.Fighting ? CombatPenaltySquared : 0f))
            .ThenBy(candidate => Vector3.DistanceSquared(candidate.Position, bomb))
            .ThenBy(candidate => candidate.Slot).ToList();

    public static int? PickBombRetriever(IEnumerable<BombResponder> candidates, Vector3 bomb) =>
        OrderedResponders(candidates, bomb).Select(candidate => (int?)candidate.Slot).FirstOrDefault();

    public static int[] PickBombGuards(IEnumerable<BombResponder> candidates, Vector3 bomb, int alreadyAssigned = 0)
    {
        var result = new List<int>();
        int remaining = Math.Clamp(2 - alreadyAssigned, 0, 2);
        if (remaining == 0) return Array.Empty<int>();
        var ordered = OrderedResponders(candidates, bomb);
        // The first nearby defender contests the drop and calls another
        // teammate only when that teammate can arrive shortly as well.
        float firstLimit = alreadyAssigned == 0 ? 1200f * 1200f : 850f * 850f;
        var first = ordered.FirstOrDefault(candidate => Vector3.DistanceSquared(candidate.Position, bomb) <= firstLimit);
        if (first == default) return Array.Empty<int>();
        result.Add(first.Slot);
        if (remaining > 1)
        {
            var second = ordered.FirstOrDefault(candidate => candidate.Slot != first.Slot &&
                Vector3.DistanceSquared(candidate.Position, bomb) <= 850f * 850f);
            if (second != default) result.Add(second.Slot);
        }
        return result.ToArray();
    }
    public static float SoundRange(bool shot, bool silenced, bool blocked) =>
        shot ? (silenced ? 1000f : 2300f) * (blocked ? 0.57f : 1f) : blocked ? 320f : 740f;

    public static Vector3 SoundDirection(Vector3 ear, Vector3 source)
    {
        float yaw = MathF.Atan2(source.Y - ear.Y, source.X - ear.X);
        float step = MathF.PI / 12;
        yaw = MathF.Round(yaw / step) * step;
        return new(MathF.Cos(yaw), MathF.Sin(yaw), 0);
    }

    public static bool? AttackLane(Vector3 at) => Callout(at) switch
    {
        "A 包点" or "A 小" or "A 大" or "A 大大坑" or "A 大双门" => true,
        "B 包点" or "B 洞" => false,
        _ => null
    };

    public static bool? Bombsite(Vector3 at) =>
        Callout(at) switch { "A 包点" => true, "B 包点" => false, _ => null };

    public static bool AtRetakeEntry(Vector3 at, Vector3 target) =>
        MathF.Abs(at.Z - target.Z) < 70f && Vector3.DistanceSquared(at, target) < 300f * 300f;

    private static readonly (Vector3 Position, Vector3 Focus, string Lane)[] AGuards = [
        (new(754,2413,136),new(1245,1744,66),"A 大"),
        (new(425,2222,99),new(350,2000,161),"A 小"),
        (new(597,2367,70),new(360,2340,25),"警家")];
    private static readonly (Vector3 Position, Vector3 Focus, string Lane)[] BGuards = [
        (new(-1712,2303,3),new(-1390,2290,68),"B 门"),
        (new(-1936,2208,3),new(-2003,1788,95),"B 洞"),
        (new(-1973,2484,27),new(-1436,2614,172),"B 窗")];
    public static (Vector3 Position, Vector3 Focus, string Lane) Guard(bool a,int index)
    {
        var spots = a ? AGuards : BGuards;
        return spots[index % spots.Length];
    }

    public static (Vector3 At, string Name)? RetakeLane(bool a,Vector3 from,Vector3 bomb,int assigned,int seconds)
    {
        float direct = Vector3.Distance(from,bomb);
        if (assigned == 0 || assigned % 2 == 0 || seconds < 12 || direct < 400) return null;
        // The first player uses the engine's fastest route. Only split the next
        // player when the alternate entrance is nearby and time permits.
        (Vector3 At,string Name) alternate = a ? (new(317,1787,88),"A 小") : (new(-1436,2614,118),"B 窗");
        float path = Vector3.Distance(from,alternate.At) + Vector3.Distance(alternate.At,bomb);
        if (a && (from.Z < -30 || from.X > 780) || path > direct + 340 || path / 210 + 8 > seconds) return null;
        return alternate;
    }

    public static bool? PressuredSite(int a, bool inA, int b, bool inB)
    {
        bool threatA = inA || a >= 2, threatB = inB || b >= 2;
        return threatA == threatB ? null : threatA;
    }

    public static string? Callout(Vector3 point)
    {
        float x = point.X, y = point.Y, z = point.Z;
        if (x > 1170 && y is > 225 and < 870 && z < -25) return "A 大大坑";
        if (x > 1050 && y is >= 800 and < 2220) return "A 大";
        if (x is > 460 and < 1050 && y is > 650 and < 1180) return "A 大双门";
        if (x > 290 && y >= 2200 && z > 49) return "A 包点";
        if (x is > -150 and < 700 && y is >= 1320 and < 2260 && z > -40) return "A 小";
        if (x > 240 && y is >= 2030 and < 2480 && z < 25) return "警家沙地";
        if (x < -1560 && y >= 1890) return "B 包点";
        if (x < -1450 && y is >= 1010 and < 1890) return "B 洞";
        if (x is > -1280 and < -660 && y is >= 1290 and < 1600) return "下洞";
        if (x is > -750 and < -175 && y is >= 1420 and < 2100) return "中门";
        if (x is > -700 and < -210 && y is >= 630 and < 1420) return "中路";
        if (x is > -720 and < -235 && y is >= 185 and < 630) return "匪口";
        if (x is > -550 and < -205 && y is > -570 and < 185) return "暗道";
        return null;
    }

    // Target heights are based on the exposed floor of each angle, including the stairs.
    public static Vector3? ShortCheck(Vector3 position, Vector3 motion, Vector3 goal)
    {
        if (position.X is < 165 or > 510 || position.Y is < 1415 or > 2260 ||
            position.Z < -20 || motion.Y < -35 || (motion.Y < 35 && goal.Y <= position.Y + 95))
            return null;

        return position.Y switch
        {
            < 1520 => new(362, 1580, 69),
            < 1690 => new(352, 1775, 153),
            < 1875 => new(385, 1995, 161),
            < 2030 => new(440, 2170, 162),
            _ => new(597, 2367, 132)
        };
    }

    public static Vector3? SiteWatch(bool lookLong, Func<Vector3, bool> visible)
    {
        // Near and far sightlines for each entrance, with the floor height at the entrance.
        Vector3[] lane = lookLong ? LongAngles : ShortAngles;
        foreach (var head in lane)
            if (visible(head)) return head;
        return null;
    }

    private static readonly Vector3[] LongAngles = [new(1245,1744,66), new(1070,2179,70), new(1267,2042,67)];
    private static readonly Vector3[] ShortAngles = [new(350,2000,161), new(440,2170,162), new(317,1787,150)];

    public static bool NearSite(Vector3 position, bool siteA) => AttackLane(position) == siteA;

    public static bool ClearHeadLine(Vector3 eye,Vector3 target,Func<Vector3,bool> visible)
    {
        Vector3 delta = target-eye;
        float horizontal = new Vector2(delta.X,delta.Y).Length();
        if (horizontal < 96 || horizontal > 1800) return false;
        float pitch = Aim.Toward(delta).Pitch;
        return pitch is >= -28 and <= 28 && visible(target);
    }

    public static bool ClearExit(Vector3 eye,Vector3 target,Func<Vector3,bool> visible)
    {
        if (!ClearHeadLine(eye,target,visible)) return false;
        Vector3 forward = Vector3.Normalize(target-eye);
        Vector3 beyond = target + forward*64f;
        if (!visible(beyond)) return false;
        Vector3 side = Vector3.Normalize(new Vector3(-forward.Y,forward.X,0))*14f;
        return visible(beyond+side) || visible(beyond-side);
    }

    public static Vector3? GuardWatch(bool a, bool alternate, Func<Vector3, bool> visible)
    {
        if (a) return SiteWatch(alternate, visible) ?? SiteWatch(!alternate, visible);
        var first = BGuards[alternate ? 0 : 1].Focus;
        var second = BGuards[alternate ? 1 : 0].Focus;
        if (visible(first)) return first;
        if (visible(second)) return second;
        return visible(BGuards[2].Focus) ? BGuards[2].Focus : null;
    }

    public static string CountPeople(int count) => count switch
    {
        1 => "一个", 2 => "两个", 3 => "三个", 4 => "四个", 5 => "五个", _ => $"{count} 个"
    };
}
