using System.Numerics;

namespace BotCrosshair;

internal sealed partial class RecordedRoutes
{
    private sealed record Opening(int Team, Vector3 Spawn, PathRun Run, bool Flash);
    private readonly List<Opening> starts = new();
    public int OpeningCount => starts.Count;

    private void AddOpening(string file, HabitRecording.ClipInfo? info, List<Frame> frames)
    {
        if (frames.Count < 32 || frames[0].Time != 0) return;
        if (info?.Spawn is not {} point || info.Team is not (2 or 3)) return;
        Vector3 spawn = new(point.X,point.Y,point.Z);
        // Continuations share the same spawn metadata even after the player has crossed the map.
        if (!(Vector3.DistanceSquared(spawn,frames[0].Pos) <= 24*24)) return;
        var prefix = WithoutAirSpins(frames).FirstOrDefault();
        if (prefix == null || prefix.Count < 32 || prefix[0].Time != 0 || !prefix.Any(f => Vector3.DistanceSquared(f.Pos,spawn)>128*128)) return;
        bool flash = info.Events?.Any(e => e.Action == "grenade_thrown" && e.Weapon == "flashbang" &&
            (e.Tick-info.StartTick)*info.TickInterval is >= 0 and <= 10) == true;
        starts.Add(new(info.Team,spawn,new(Path.GetFileNameWithoutExtension(file),prefix.ToArray()),flash));
    }

    public Entry? FromSpawn(int team, Vector3 pos, OpeningRoute role)
    {
        Entry? best = null;
        float nearest = 40*40;
        foreach (var opening in starts)
        {
            float distance = Vector3.DistanceSquared(pos,opening.Spawn);
            if (team != opening.Team || distance > nearest || Math.Abs(pos.Z-opening.Spawn.Z)>12) continue;
            if (opening.Flash != (role.Grenade == 43) || role.Grenade is not (0 or 43)) continue;
            var frames = opening.Run.Frames;
            // Require a matching lane. A shared first waypoint alone cannot distinguish mid from short.
            var goal = role.Via ?? role.Target;
            int last = Array.FindIndex(frames,f => Vector3.DistanceSquared(f.Pos,goal) < 180*180);
            if (last < 0) continue;
            int end = role.Grenade == 43 ? last : Array.FindLastIndex(frames,
                f => f.Time <= frames[last].Time + 1.2f);
            if (end < 31 || distance >= nearest && best.HasValue) continue;
            best = new(new(opening.Run.Name,frames[..(end+1)]),0);
            nearest = distance;
        }
        return best;
    }

    private static float SpawnTravel(Opening opening)
    {
        float farthest = 0;
        foreach (var frame in opening.Run.Frames)
            farthest = MathF.Max(farthest, Vector3.Distance(frame.Pos,opening.Spawn));
        return farthest;
    }

    // A bot can use an opening recorded at its own spawn. During normal play,
    // prefer substantial routes recorded from that position and rotate among
    // compatible full runs instead of choosing a short interrupted fragment.
    public Entry? AtSpawn(int team, Vector3 pos, Random? variation = null)
    {
        if (variation == null)
        {
            Opening? legacy = null;
            float nearestLegacy = 44*44;
            foreach (var opening in starts)
            {
                float distance = Vector3.DistanceSquared(pos,opening.Run.Frames[0].Pos);
                if (team != opening.Team || distance > nearestLegacy || Math.Abs(pos.Z-opening.Spawn.Z)>12) continue;
                if (legacy != null && distance == nearestLegacy && opening.Run.Frames.Length <= legacy.Run.Frames.Length) continue;
                legacy = opening;
                nearestLegacy = distance;
            }
            return legacy == null ? null : new Entry(legacy.Run,0);
        }
        var compatible = new List<(Opening Run,float Distance,float Travel,float Duration)>();
        float nearest = 44*44;
        foreach (var opening in starts)
        {
            float distance = Vector3.DistanceSquared(pos,opening.Run.Frames[0].Pos);
            if (team != opening.Team || distance > 44*44 || Math.Abs(pos.Z-opening.Spawn.Z)>12) continue;
            if (distance < nearest) nearest = distance;
            float duration = opening.Run.Frames[^1].Time - opening.Run.Frames[0].Time;
            compatible.Add((opening,distance,SpawnTravel(opening),duration));
        }
        var matching = compatible.Where(option => option.Distance <= nearest + 5*5 && option.Duration >= 1.2f).ToArray();
        float bestTravel = matching.Length == 0 ? 0 : matching.Max(option => option.Travel);
        if (bestTravel >= 420f)
        {
            var full = matching.Where(option => option.Travel >= bestTravel * 0.72f)
                .OrderByDescending(option => option.Travel).Take(8).ToArray();
            if (full.Length > 0) return new Entry(full[variation.Next(full.Length)].Run.Run,0);
        }
        if (matching.Length == 0) return null;
        var fallback = matching.OrderByDescending(option => option.Travel).ThenByDescending(option => option.Run.Run.Name).Take(4).ToArray();
        return new Entry(fallback[variation.Next(fallback.Length)].Run.Run,0);
    }
}
