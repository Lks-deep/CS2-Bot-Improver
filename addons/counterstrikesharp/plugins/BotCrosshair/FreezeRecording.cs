using System.Text.Json;
using System.Text.Json.Serialization;

namespace BotCrosshair;

internal static class FreezeRecording
{
    internal readonly record struct Frame(float Time, float Pitch, float Yaw, int Weapon, bool Duck, bool Inspect)
    {
        [JsonIgnore] public Aim View => new(Pitch,Yaw);
    }

    internal sealed record Clip(int Version, byte Team, float Delay, float X, float Y, float Z, Frame[] Frames)
    {
        [JsonIgnore] public float Duration => Frames[^1].Time;
    }

    public static Clip? Trim(byte team, float x, float y, float z, IReadOnlyList<Frame> frames)
    {
        int first=-1, last=-1;
        for (int i=1;i<frames.Count;i++)
        {
            var before=frames[i-1];
            var after=frames[i];
            if (before.View.OffsetTo(after.View).Length()<0.12f &&
                before.Weapon==after.Weapon && before.Duck==after.Duck && before.Inspect==after.Inspect) continue;
            if (first<0) first=i-1;
            last=i;
        }
        if (first<0) return null;
        float begin=frames[first].Time-0.18f, finish=frames[last].Time+0.24f;
        while (first>0 && frames[first-1].Time>=begin) first--;
        while (last+1<frames.Count && frames[last+1].Time<=finish) last++;
        float delay=frames[first].Time;
        if (frames[last].Time-delay<0.16f) return null;
        var cut=new Frame[last-first+1];
        for (int i=0;i<cut.Length;i++) cut[i]=frames[first+i] with {Time=frames[first+i].Time-delay};
        return new(1,team,delay,x,y,z,cut);
    }

    private static bool TryLoad(string file, string map, byte team, float available, out Clip clip)
    {
        clip = null!;
        try
        {
            if (new FileInfo(file).Length>1024*1024) return false;
            var candidate=JsonSerializer.Deserialize<Clip>(File.ReadAllText(file));
            if (candidate is not {Version:1, Frames.Length:>=2} || candidate.Team!=team ||
                !float.IsFinite(candidate.Delay) || candidate.Delay<0 || candidate.Duration>available ||
                !float.IsFinite(candidate.X) || !float.IsFinite(candidate.Y) || !float.IsFinite(candidate.Z)) return false;
            float previous=-1f;
            foreach (var frame in candidate.Frames)
            {
                if (!float.IsFinite(frame.Time) || frame.Time<=previous || !float.IsFinite(frame.Yaw) ||
                    !float.IsFinite(frame.Pitch) || frame.Pitch is < -89 or > 89 || frame.Weapon is < 0 or > 3)
                    return false;
                previous=frame.Time;
            }
            if (candidate.Frames[0].Time!=0 || candidate.Duration<0.16f) return false;
            clip=candidate;
            return true;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return false; }
    }

    public static Clip? Latest(string folder, string map, byte team, float available) =>
        Recent(folder,map,team,available,1).FirstOrDefault();

    // Returns distinct recent recordings so several bots can copy the player
    // without all performing the exact same gesture at the same instant.
    public static IReadOnlyList<Clip> Recent(string folder, string map, byte team, float available, int limit)
    {
        if (limit<=0 || !Directory.Exists(folder)) return [];
        string[] files;
        try { files=Directory.EnumerateFiles(folder,$"{map}_{team}_*.json").OrderDescending().Take(64).ToArray(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
        var clips=new List<Clip>(Math.Min(limit,8));
        foreach (string file in files)
        {
            if (!TryLoad(file,map,team,available,out var clip)) continue;
            clips.Add(clip);
            if (clips.Count>=Math.Min(limit,8)) break;
        }
        return clips;
    }
}