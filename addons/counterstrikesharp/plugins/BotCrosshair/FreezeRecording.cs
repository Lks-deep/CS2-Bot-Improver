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

    public static Clip? Latest(string folder, string map, byte team, float available)
    {
        if (!Directory.Exists(folder)) return null;
        string[] files;
        try { files=Directory.EnumerateFiles(folder,$"{map}_{team}_*.json").OrderDescending().Take(24).ToArray(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        foreach (string file in files)
        {
            try
            {
                if (new FileInfo(file).Length>1024*1024) continue;
                var clip=JsonSerializer.Deserialize<Clip>(File.ReadAllText(file));
                if (clip is not {Version:1, Frames.Length:>=2} || clip.Team!=team ||
                    !float.IsFinite(clip.Delay) || clip.Delay<0 || clip.Duration>available ||
                    !float.IsFinite(clip.X) || !float.IsFinite(clip.Y) || !float.IsFinite(clip.Z)) continue;
                float previous=-1f;
                bool valid=true;
                foreach (var frame in clip.Frames)
                {
                    if (!float.IsFinite(frame.Time) || frame.Time<=previous || !float.IsFinite(frame.Yaw) ||
                        !float.IsFinite(frame.Pitch) || frame.Pitch is < -89 or > 89 || frame.Weapon is < 0 or > 3)
                    { valid=false; break; }
                    previous=frame.Time;
                }
                if (valid && clip.Frames[0].Time==0 && clip.Duration>=0.16f) return clip;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { }
        }
        return null;
    }
}
