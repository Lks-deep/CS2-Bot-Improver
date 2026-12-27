using System;
using System.Numerics;
using BotCrosshair;

internal static class RouteChecks
{
    private static void Expect(bool condition, string name)
    {
        if (!condition) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    public static void Main()
    {
        Vector3 east = new(220, 0, 0);
        Vector3 north = new(0, 220, 0);
        Vector3 longGoal = new(1300, 1150, 4);
        var opening = Routes.Decide(true, 2, new(0, -650, 106), east, longGoal, null, 0);
        Expect(!opening.Draw && opening.Focus == null, "T spawn travel");
        var preview = Routes.Decide(true, 2, new(450, 185, 2), north, longGoal, null, 0);
        Expect(!preview.Draw && preview.Focus.HasValue, "Knife pre-aim on the way to Long");
        var doors = Routes.Decide(true, 2, new(630, 460, 4), north, longGoal, null, 0);
        Expect(doors.Draw && doors.Focus.HasValue, "Draw before reaching Long doors");
        var ct = Routes.Decide(true, 3, new(1060, 2160, 0), east, longGoal, null, 0);
        Expect(ct.Draw && ct.Focus.HasValue, "CT ready on the A cross");
        var intel = new Reports();
        intel.Observe(3, 1, new(1250, 1030, 0), 10);
        intel.Observe(3, 1, new(1300, 1100, 0), 11);
        Expect(intel.LongCount(3, 11) == 1, "Repeated reports do not multiply enemies");
        intel.Observe(3, 2, new(1100, 910, 0), 11);
        Expect(intel.LongCount(2, 11) == 0, "No reports shared across teams");
        var rotate = Routes.Decide(true, 3, new(-950, 2220, 5), east, longGoal, null, intel.LongCount(3, 11));
        Expect(rotate.Hurry && !rotate.Draw && rotate.Focus == null, "B to A rotation bypasses irrelevant corners");
        Expect(intel.Nearby(3, new(-950, 2220, 5), 11) == null, "Remote sightings do not force local draw");
        var hold = Routes.Decide(true, 3, new(-950, 2220, 5), -east, new(-1650, 2300, 0), null, 2);
        Expect(hold.Draw && !hold.Hurry, "B defender is not reassigned to A");
        intel.Observe(3, 3, new(-600, 2100, -85), 12);
        Expect(intel.Nearby(3, new(-950, 2220, 5), 12).HasValue, "Nearby contact during rotation");
        intel.Forget(3);
        Expect(intel.Nearby(3, new(-950, 2220, 5), 12) == null, "Dead enemy removed");
        Expect(intel.LongCount(3, 18) == 0, "Old reports expire");
        Expect(Routes.SmokeBlocks(new(0, 0, 62), new(500, 0, 62), new(220, 0, 0)), "Smoke in sightline");
        Expect(!Routes.SmokeBlocks(new(0, 0, 62), new(500, 0, 62), new(220, 260, 0)), "Unrelated smoke");
        Expect(!Routes.Ahead(Vector3.Zero, east, new(-200, 0, 0), 500), "Ignore doors behind the bot");
        Expect(!Routes.Ahead(Vector3.Zero, east, new(200, 0, 220), 500), "Ignore unrelated floors");
        Expect(!Routes.Decide(false, 2, new(10, 20, 0), east, new(1500, 20, 0), null, 0).Draw,
            "Other maps: sustained travel toward a distant native goal");
        Expect(Routes.Decide(false, 2, new(10, 20, 0), east, new(250, 20, 0), null, 0).Draw,
            "Other maps: draw as the destination approaches");
        var edge = Corners.Find(new(0, 0, 62), 0, p => p.Y / p.X < 0.2f ? 160f / p.X : 1f);
        Expect(edge.HasValue && Math.Abs(edge.Value.Y - 32) < 2, "Refine the expected wall edge");
        var unrelated = Corners.Find(new(0, 0, 62), 0, p => p.Y / p.X < 0.85f ? 160f / p.X : 1f);
        Expect(!unrelated.HasValue, "Ignore unrelated side opening");
    }
}
