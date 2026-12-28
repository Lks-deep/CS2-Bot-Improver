using System.Numerics;
using System.Text.Json;

namespace BotCrosshair;

internal sealed partial class RecordedRoutes
{
    private sealed record Opening(int Team, Vector3 Spawn, PathRun Run, bool Flash);
    private readonly List<Opening> starts = new();
    public int OpeningCount => starts.Count;

    private void AddOpening(string file, string map, List<Frame> frames)
    {
        if (frames.Count < 32 || frames[0].Time != 0) return;
        string path = Path.ChangeExtension(file, ".meta.json");
        if (!File.Exists(path)) return;
        HabitRecording.ClipInfo? info;
        try { info = JsonSerializer.Deserialize<HabitRecording.ClipInfo>(File.ReadAllText(path)); }
        catch (JsonException) { return; }
        if (info?.Spawn is not {} point || info.Map != map || info.Team is not (2 or 3)) return;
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

    // A bot can use an opening recorded at its own spawn.
    public Entry? AtSpawn(int team, Vector3 pos)
    {
        Opening? best = null;
        float nearest = 44*44;
        foreach (var opening in starts)
        {
            float distance = Vector3.DistanceSquared(pos,opening.Run.Frames[0].Pos);
            if (team != opening.Team || distance > nearest || Math.Abs(pos.Z-opening.Spawn.Z)>12) continue;
            if (best != null && distance == nearest && opening.Run.Frames.Length <= best.Run.Frames.Length) continue;
            best = opening;
            nearest = distance;
        }
        return best == null ? null : new Entry(best.Run,0);
    }
}
