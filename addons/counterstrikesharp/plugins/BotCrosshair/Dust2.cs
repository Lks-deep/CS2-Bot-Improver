using System.Numerics;

namespace BotCrosshair;

internal static class Dust2
{
    public static float SoundRange(bool shot, bool silenced, bool blocked) =>
        shot ? (silenced ? 1000f : 2300f) * (blocked ? 0.57f : 1f) : blocked ? 320f : 740f;

    public static Vector3 SoundDirection(Vector3 ear, Vector3 source)
    {
        float yaw = MathF.Atan2(source.Y - ear.Y, source.X - ear.X);
        float step = MathF.PI / 12;
        yaw = MathF.Round(yaw / step) * step;
        return new(MathF.Cos(yaw), MathF.Sin(yaw), 0);
    }

    public static bool? LastEnemySiteLoss(Vector3 at, int enemies) => enemies != 1 ? null :
        Callout(at) switch { "A 包点" => true, "B 包点" => false, _ => null };

    public static bool AtRetakeEntry(Vector3 at, Vector3 target) =>
        MathF.Abs(at.Z - target.Z) < 70f && Vector3.DistanceSquared(at, target) < 300f * 300f;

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

    private static readonly Vector3[] LongAngles = [new(1245,1744,66), new(1070,2179,70)];
    private static readonly Vector3[] ShortAngles = [new(350,2000,161), new(440,2170,162)];

    public static bool NearSite(Vector3 position, bool siteA) =>
        siteA ? Callout(position) is "A 包点" or "A 小" or "A 大" : Callout(position) is "B 包点" or "B 洞";

    public static string CountPeople(int count) => count switch
    {
        1 => "一个", 2 => "两个", 3 => "三个", 4 => "四个", 5 => "五个", _ => $"{count} 个"
    };
}
