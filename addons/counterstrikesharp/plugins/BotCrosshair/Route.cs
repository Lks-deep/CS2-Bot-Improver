using System.Numerics;

namespace BotCrosshair;

// A point of possible contact is a map feature or a report, not a live enemy
// position. Contact checks apply to both native travel and Dust II openings.
internal readonly record struct Route(bool Draw, bool Hurry, Vector3? Focus)
{
    public static Route Travel => new(false, false, null);
    public static Route Ready => new(true, false, null);
}

internal static class Routes
{
    private static readonly Vector3 LongDoors = new(730, 830, 2);
    private static readonly Vector3 LongCorner = new(1280, 1150, 4);
    private static readonly Vector3 LongCross = new(1200, 2130, 0);
    private static readonly Vector3 MidDoors = new(-450, 1660, -124);
    private static readonly Vector3 TunnelExit = new(-2003, 1788, 33);
    private static readonly Vector3 BDoors = new(-1340, 2220, 6);
    private static readonly Vector3 ShortStairs = new(360, 1540, 4);
    private static readonly Vector3 ShortExit = new(350, 2110, 98);

    public static bool AtLong(Vector3 point) =>
        point.X > 650 && point.Y >= 680 && point.Y < 2260;

    public static Route Decide(bool dust2, byte team, Vector3 pos, Vector3 velocity, Vector3 goal,
        Vector3? approach, int longReports, bool opening = false)
    {
        // On other maps, use only the engine's own approach point.
        if (!dust2)
        {
            if (approach is { } point && Ahead(pos, velocity, point, 430))
                return new(true, false, point);
            if (approach is { } ahead && Ahead(pos, velocity, ahead, 750))
                return new(false, false, ahead);
            if (goal.LengthSquared() > 1 && velocity.LengthSquared() > 85 * 85 &&
                Vector3.Distance(pos, goal) > 800 && Ahead(pos, velocity, goal, 4000))
                return Route.Travel;
            return opening ? Route.Travel : Route.Ready;
        }
        bool ct = team == 3;
        float x = pos.X, y = pos.Y;
        bool towardA = velocity.X > 55 || (goal.X > 550 && goal.Y > 1800);
        // B -> CT spawn -> A. Multiple sightings at Long make this a rotation.
        // Do not stop at every opening on the way through the covered corridor.
        if (ct && longReports >= 2 && towardA && x < 600 && y >= 2050 && y < 2480)
            return new(false, true, null);

        if (ct && x > 500 && y > 1950 && y < 2400)
        {
            if (towardA && x < 700) return new(false, true, LongCross);
            return new(true, longReports > 0, LongCross);
        }
        if (x > 1050 && y >= 820 && y < 2250)
            return new(true, true, ct ? LongDoors : LongCorner);

        if (!ct && x > 180 && y < 800)
            return Approach(pos, velocity, LongDoors, 555);
        if (x >= 420 && x <= 1050 && y >= 750 && y < 1250)
            return new(true, true, ct ? LongDoors : LongCorner);

        if (x < -1450 && y >= 900 && y <= 1930)
            return Approach(pos, velocity, TunnelExit, 515);
        if (x < -1100 && y > 1930)
            return new(true, false, velocity.X > 55 ? BDoors : TunnelExit);
        if (x < -700 && y > 2010 && y < 2570)
            return Approach(pos, velocity, BDoors, 475);

        if (x >= -680 && x < -210 && y >= 250 && y < 2020)
            return new(true, false, MidDoors);
        if (x >= -220 && x < 500 && y >= 1280 && y < 2030)
            return new(true, false, y < 1570 ? ShortStairs : ShortExit);
        if (x >= 200 && x <= 1150 && y >= 2400)
            return new(true, false, longReports > 0 || velocity.X > 65 ? LongCross : ShortExit);

        // Spawn and covered travel corridors. An approach point inside a contact zone can
        // trigger an early draw, but an arbitrary wall cannot.
        if (approach is { } native && Ahead(pos, velocity, native, 360) && IsCrossing(native))
            return new(true, false, native);
        return Route.Travel;
    }

    private static bool IsCrossing(Vector3 point) =>
        AtLong(point) || Vector3.Distance(point, MidDoors) < 220 ||
        Vector3.Distance(point, TunnelExit) < 230 || Vector3.Distance(point, BDoors) < 220 ||
        Vector3.Distance(point, ShortExit) < 240;

    private static Route Approach(Vector3 pos, Vector3 velocity, Vector3 point, float range)
    {
        if (Vector3.Distance(pos, point) < 230 || Ahead(pos, velocity, point, range))
            return new(true, false, point);
        if (Ahead(pos, velocity, point, range + 260))
            return new(false, false, point);
        return Route.Travel;
    }

    public static bool Ahead(Vector3 pos, Vector3 velocity, Vector3 target, float range)
    {
        var delta = target - pos;
        if (delta.LengthSquared() > range * range || MathF.Abs(delta.Z) > 165) return false;
        delta.Z = velocity.Z = 0;
        return Vector3.Dot(delta, velocity) > 0.45f * delta.Length() * velocity.Length();
    }

    public static bool SmokeBlocks(Vector3 eye, Vector3 target, Vector3 smoke)
    {
        Vector3 ray = target - eye;
        float length = ray.LengthSquared();
        if (length < 1) return false;
        var center = smoke + new Vector3(0, 0, 48);
        float t = Math.Clamp(Vector3.Dot(center - eye, ray) / length, 0, 1);
        return Vector3.DistanceSquared(center, eye + t * ray) < 155 * 155;
    }
}

internal sealed class Reports
{
    private readonly record struct Sight(Vector3 Point, float Time, float First, int Reporter, string? Place, bool Awp);
    internal readonly record struct Call(int Slot, string Text);
    private readonly Dictionary<(byte Team, nint Enemy), Sight> seen = new();
    private readonly Dictionary<(byte Team, string Place), (float Time, int Count, bool Awp)> called = new();
    private readonly Dictionary<byte, float> nextTeamCall = new();

    private readonly Dictionary<(byte Team, bool Death), (Vector3 Point, float Time)> warnings = new();
    private readonly Dictionary<nint, (bool Site, float Time)> ctShots = new();

    public void HeardAttack(nint shooter, Vector3 point, float now)
    {
        if (Dust2.AttackLane(point) is bool site) ctShots[shooter] = (site, now);
    }

    public void Warn(byte team, Vector3 point, float now, bool death)
    {
        if (team is not (2 or 3)) return;
        // Sound is a region. A teammate's death is a known location, without a killer position.
        if (!death) point = new(MathF.Round(point.X / 160) * 160, MathF.Round(point.Y / 160) * 160, point.Z);
        if (!warnings.TryGetValue((team, death), out var previous) || now >= previous.Time)
            warnings[(team, death)] = (point, now);
    }

    public Vector3? Caution(byte team, Vector3 pos, float now)
    {
        Vector3? best = null;
        float newest = -1;
        for (int i = 0; i < 2; i++)
        {
            bool death = i == 1;
            if (warnings.TryGetValue((team, death), out var w) && now - w.Time <= (death ? 4f : 2f) &&
                w.Time > newest && MathF.Abs(pos.Z - w.Point.Z) < 145f &&
                Vector3.DistanceSquared(pos, w.Point) < 870f * 870f)
            {
                newest = w.Time;
                best = w.Point;
            }
        }
        return best;
    }

    public void Clear()
    {
        warnings.Clear();
        ctShots.Clear();
        seen.Clear();
        called.Clear();
        nextTeamCall.Clear();
    }

    public void Observe(byte team, nint enemy, Vector3 point, float now, int reporter = -1, string? place = null, bool awp = false)
    {
        var key = (team, enemy);
        float first = seen.TryGetValue(key, out var prior) && now - prior.Time < 0.6f && prior.Place == place
            ? prior.First : now;
        seen[key] = new(point, now, first, reporter, place, awp);
    }

    public void ObserveRadar(byte team, nint enemy, Vector3 point, float now)
    {
        if (seen.TryGetValue((team, enemy), out var last) && last.Reporter >= 0 && now - last.Time < 0.85f) return;
        Observe(team, enemy, point, now, place: Dust2.Callout(point));
    }

    public Call? NextCall(byte team, float now)
    {
        if (nextTeamCall.GetValueOrDefault(team) > now) return null;
        var areas = seen.Where(entry => entry.Key.Team == team && now - entry.Value.Time <= 0.85f &&
                entry.Value.Place != null && entry.Value.Reporter >= 0)
            .Select(entry => entry.Value).GroupBy(sight => sight.Place!)
            .OrderByDescending(area => area.Count());
        foreach (var area in areas)
        {
            if (area.Min(sight => sight.First) > now - 0.25f) continue;
            var contact = area.MaxBy(sight => sight.Time);
            int count = area.Count();
            bool awp = area.Any(sight => sight.Awp);
            if (called.TryGetValue((team, area.Key), out var last) &&
                (now - last.Time < 1.15f || (now - last.Time < 5f && count <= last.Count && (!awp || last.Awp))))
                continue;
            called[(team, area.Key)] = (now, count, awp);
            nextTeamCall[team] = now + 0.9f;
            string detail = "";
            if (awp)
            {
                var sniper = area.First(sight => sight.Awp);
                detail = area.Key == "暗道"
                    ? $"，{(sniper.Point.X > -410 ? "左边" : "右边")}有狙，过沙地小心"
                    : "，有狙";
            }
            return new(contact.Reporter, $"{area.Key}{Dust2.CountPeople(count)}{detail}。");
        }
        return null;
    }
    public void Forget(nint enemy)
    {
        seen.Remove((2, enemy));
        seen.Remove((3, enemy));
        ctShots.Remove(enemy);
    }

    public int LongCount(byte team, float now)
    {
        int count = 0;
        foreach (var report in seen)
            if (report.Key.Team == team && now - report.Value.Time <= 6 && Routes.AtLong(report.Value.Point))
                count++;
        return count;
    }

    public int SiteSightings(bool a, float now, out bool onSite)
    {
        int count = 0;
        onSite = false;
        foreach (var entry in seen)
        {
            var sight = entry.Value;
            if (entry.Key.Team != 3 || now - sight.Time > 3f || !Dust2.NearSite(sight.Point, a)) continue;
            count++;
            onSite |= Dust2.Callout(sight.Point) == (a ? "A 包点" : "B 包点");
        }
        return count;
    }

    public bool? SitePressure(float now)
    {
        int a = SiteSightings(true, now, out bool inA);
        int b = SiteSightings(false, now, out bool inB);
        foreach (var (enemy, shot) in ctShots)
        {
            if (now - shot.Time > 2.5f) continue;
            if (seen.TryGetValue((3, enemy), out var sight) && now - sight.Time <= 3f &&
                Dust2.AttackLane(sight.Point).HasValue) continue;
            if (shot.Site) a++; else b++;
        }
        return Dust2.PressuredSite(a, inA, b, inB);
    }

    public Vector3[] RecentPositions(byte team, float now, float maxAge = 12f) =>
        seen.Where(entry => entry.Key.Team == team && now - entry.Value.Time >= 0 && now - entry.Value.Time <= maxAge)
            .OrderByDescending(entry => entry.Value.Time).Select(entry => entry.Value.Point).ToArray();

    public int CountNear(byte team, Vector3 point, float now, float range, float age) =>
        seen.Count(contact => contact.Key.Team == team && now - contact.Value.Time <= age &&
            Vector3.DistanceSquared(contact.Value.Point, point) < range * range);

    public Vector3? Nearby(byte team, Vector3 pos, float now, float range = 740f, float maxAge = 5f)
    {
        Vector3? result = null;
        float best = range * range;
        foreach (var report in seen)
        {
            if (report.Key.Team != team || now - report.Value.Time > maxAge) continue;
            var delta = report.Value.Point - pos;
            if (MathF.Abs(delta.Z) > 180 || delta.LengthSquared() >= best) continue;
            best = delta.LengthSquared();
            result = report.Value.Point;
        }
        return result;
    }
}
