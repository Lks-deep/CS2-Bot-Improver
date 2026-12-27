using System.Numerics;

namespace BotCrosshair;

internal readonly record struct OpeningSpawn(int Slot, Vector3 Position);

internal readonly record struct OpeningRoute(string Name, Vector3 Target, Vector3? Via = null)
{
    public static bool Reached(Vector3 position, Vector3 point) =>
        MathF.Abs(position.Z - point.Z) < 74f &&
        Vector2.DistanceSquared(new(position.X, position.Y), new(point.X, point.Y)) < 105f * 105f;
}

internal static class DustOpenings
{
    public const float Duration = 8f;
    public const float InitialRun = 2.5f;

    private static readonly Vector3 LongDoors = new(651, 753, 4);
    private static readonly Vector3 LongCross = new(1070, 2179, 8);
    private static readonly Vector3 TunnelMouth = new(-1711, 1152, 35);
    private static readonly Vector3 BDoors = new(-1390, 2290, 6);

    private static readonly OpeningRoute TLong = new("抢 A 大", new(905, 1033, 4), LongDoors);
    private static readonly OpeningRoute TLongSupport = new("跟 A 大", new(811, 977, 3), LongDoors);
    private static readonly OpeningRoute TShort = new("A 小", new(317, 1787, 88), new(239, 1473, 3));
    private static readonly OpeningRoute TShortSupport = new("跟 A 小", new(239, 1473, 3));
    private static readonly OpeningRoute TMid = new("控中路", new(-468, 1296, -118));
    private static readonly OpeningRoute TB = new("摸 B 洞", new(-1964, 1651, 36), TunnelMouth);

    private static readonly OpeningRoute CtLong = new("抢 A 大", new(1469, 1736, -2), LongCross);
    private static readonly OpeningRoute CtLongSupport = new("补 A 大", new(1341, 1956, 0), LongCross);
    private static readonly OpeningRoute CtShort = new("守 A 小", new(425, 2222, 99));
    private static readonly OpeningRoute CtMid = new("看中门", new(-533, 2106, -119));
    private static readonly OpeningRoute CtB = new("守 B", new(-1936, 2208, 3), BDoors);

    public static string Name(byte team, bool longSupport) => (team, longSupport) switch
    {
        (2, true) => "先抢 A 大，中路和 B 洞留人",
        (2, false) => "开局默认，分路控图",
        (3, true) => "多一人补 A 大",
        _ => "开局各守交汇口"
    };

    public static Dictionary<int, OpeningRoute> Assign(byte team, bool longSupport, IEnumerable<OpeningSpawn> spawns)
    {
        var assignments = new Dictionary<int, OpeningRoute>();
        if (team is not (2 or 3)) return assignments;

        bool ct = team == 3;
        var pool = spawns.OrderBy(s => Vector3.DistanceSquared(s.Position, ct ? LongCross : LongDoors))
            .ThenBy(s => s.Slot).ToList();
        if (pool.Count == 0) return assignments;
        if (pool.Count == 1)
        {
            var only = pool[0];
            bool bSpawn = only.Position.X < (ct ? -260f : -380f);
            assignments.Add(only.Slot, bSpawn ? (ct ? CtB : TB) : (ct ? CtLong : TLong));
            return assignments;
        }

        var bestLong = pool[0];
        pool.RemoveAt(0);
        var bestB = pool.MinBy(s => Vector3.DistanceSquared(s.Position, ct ? BDoors : TunnelMouth));
        pool.Remove(bestB);
        assignments.Add(bestLong.Slot, ct ? CtLong : TLong);
        assignments.Add(bestB.Slot, ct ? CtB : TB);

        OpeningRoute[] remaining = ct
            ? (longSupport ? [CtLongSupport, CtMid, CtShort] : [CtMid, CtShort, CtShort])
            : (longSupport ? [TLongSupport, TMid, TShort] : [TMid, TShort, TShortSupport]);
        for (int i = 0; i < pool.Count && i < remaining.Length; i++)
            assignments.Add(pool[i].Slot, remaining[i]);
        return assignments;
    }
}
