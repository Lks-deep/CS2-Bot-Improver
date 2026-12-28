using System.Globalization;
using System.Numerics;

namespace BotCrosshair;

internal sealed partial class RecordedRoutes
{
    internal readonly record struct Frame(float Time, Vector3 Pos, Aim View, ulong Buttons, int Gun, float Forward, float Left);
    internal sealed record PathRun(string Name, Frame[] Frames);
    internal readonly record struct Entry(PathRun Run, int Index);
    private readonly Dictionary<(int X,int Y), List<Entry>> cells = new();
    public int Count { get; private set; }

    private static (int,int) Cell(Vector3 p) => ((int)MathF.Floor(p.X/64),(int)MathF.Floor(p.Y/64));
    internal static int Weapon(int def) => def is 42 or 59 or 9001 or >= 500 and < 526 ? 9001 : def;
    private static bool WalkWeapon(int def) => def == 9001 || def is > 0 and <= 40 or 60 or 61 or 63 or 64;

    internal static RecordedRoutes Load(string folder,string map)
    {
        var paths = new RecordedRoutes();
        if (!Directory.Exists(folder)) return paths;
        foreach (string file in Directory.EnumerateFiles(folder,map + "_*.csv").OrderDescending())
        {
            if (!Path.GetFileName(file).StartsWith(map+"_",StringComparison.Ordinal)) continue;
            try { paths.AddFile(file,map); }
            catch (IOException) { /* A recording can be moved while scanning. */ }
        }
        return paths;
    }

    private void AddFile(string file,string map)
    {
        var frames = new List<Frame>();
        var opening = new List<Frame>();
        bool collecting = true;
        float stationarySince = -1;
        void Finish()
        {
            foreach (var safe in WithoutAirSpins(frames)) IndexRun(safe);
            frames.Clear();
            stationarySince = -1;
        }
        void IndexRun(List<Frame> frames)
        {
            if (frames.Count >= 12)
            {
                var run = new PathRun(Path.GetFileNameWithoutExtension(file),frames.ToArray());
                for (int i=0;i+10<frames.Count;i+=4)
                {
                    var start = frames[i];
                    int end = Math.Min(frames.Count-1,i+18);
                    if (Vector3.DistanceSquared(frames[end].Pos,start.Pos)<14*14) continue;
                    var key = Cell(start.Pos);
                    if (!cells.TryGetValue(key,out var entries)) cells[key] = entries = new();
                    entries.Add(new(run,i));
                }
                Count++;
            }
        }
        foreach (var line in File.ReadLines(file).Skip(1))
        {
            var r = line.Split(',');
            if (r.Length != 14 || !ulong.TryParse(r[7],out var buttons) || !int.TryParse(r[11],out var def))
            { collecting=false; Finish(); continue; }
            bool Number(int i,out float n) => float.TryParse(r[i],NumberStyles.Float,CultureInfo.InvariantCulture,out n) && float.IsFinite(n);
            if (!Number(0,out var time) || !Number(1,out var x) || !Number(2,out var y) || !Number(3,out var z) ||
                !Number(4,out var pitch) || !Number(5,out var yaw) || !Number(6,out var speed) ||
                !Number(12,out var forward) || !Number(13,out var left))
            { collecting=false; Finish(); continue; }
            var f = new Frame(time,new(x,y,z),new(pitch,yaw),buttons,Weapon(def),forward,left);
            if (collecting)
            {
                bool utility = f.Gun is 43 or 44 or 45 or 46 or 47 or 48;
                if (((buttons & 1) != 0 && !utility) || (!WalkWeapon(f.Gun) && !utility) ||
                    (opening.Count > 0 && (time <= opening[^1].Time || time-opening[^1].Time > 0.085f ||
                    Vector3.DistanceSquared(opening[^1].Pos,f.Pos)>32*32))) collecting=false;
                else opening.Add(f);
            }
            if (!WalkWeapon(f.Gun) || (buttons & 1)!=0) { Finish(); continue; }
            if (frames.Count>0 && (time<=frames[^1].Time || time-frames[^1].Time>0.085f ||
                frames[^1].Gun!=f.Gun || Vector3.DistanceSquared(frames[^1].Pos,f.Pos)>32*32)) Finish();
            if (speed < 6 && forward == 0 && left == 0)
            {
                if (frames.Count==0) continue;
                if (stationarySince<0) stationarySince=time;
                if (time-stationarySince>0.25f) { Finish(); continue; }
            }
            else stationarySince=-1;
            frames.Add(f);
        }
        Finish();
        AddOpening(file,map,opening);
    }

    // A recorded box jump can be learned. Leave spinning jumps to the encounter controller.
    private static IEnumerable<List<Frame>> WithoutAirSpins(List<Frame> frames)
    {
        int start = 0;
        for (int i = 0; i < frames.Count; i++)
        {
            if ((frames[i].Buttons & 2UL) == 0 || (i > 0 && (frames[i-1].Buttons & 2UL) != 0)) continue;
            int end = i;
            float turn = 0, peakTurn = 0;
            while (end + 1 < frames.Count && frames[end+1].Time - frames[i].Time <= 0.70f)
            {
                turn += Aim.Wrap(frames[end+1].View.Yaw - frames[end].View.Yaw);
                peakTurn = Math.Max(peakTurn, Math.Abs(turn));
                end++;
            }
            if (peakTurn < 165) continue;
            if (i > start) yield return frames.GetRange(start, i-start);
            start = end+1;
            i = end;
        }
        if (start < frames.Count)
            yield return start == 0 ? frames : frames.GetRange(start, frames.Count-start);
    }

    internal Entry? Match(Vector3 pos,Vector3 goal,int gun,Aim current,float minimumSeconds=0)
    {
        var (cx,cy)=Cell(pos);
        Vector2 route = new(goal.X-pos.X,goal.Y-pos.Y);
        if (route.LengthSquared()<32*32) return null;
        route=Vector2.Normalize(route);
        float best=float.MaxValue;
        Entry? match=null;
        for (int x=cx-1;x<=cx+1;x++) for(int y=cy-1;y<=cy+1;y++)
        {
            if (!cells.TryGetValue((x,y),out var entries)) continue;
            foreach(var e in entries)
            {
                var f=e.Run.Frames[e.Index];
                if (e.Run.Frames[^1].Time-f.Time<minimumSeconds) continue;
                if (f.Gun!=Weapon(gun) || Math.Abs(f.Pos.Z-pos.Z)>16) continue;
                float distance=Vector3.DistanceSquared(f.Pos,pos);
                if (distance>40*40) continue;
                var dest=e.Run.Frames[Math.Min(e.Index+18,e.Run.Frames.Length-1)].Pos-f.Pos;
                var direction=new Vector2(dest.X,dest.Y);
                if(direction.LengthSquared()<10*10) continue;
                float alignment=Vector2.Dot(Vector2.Normalize(direction),route);
                if(alignment<0.55f) continue;
                float angle=current.OffsetTo(f.View).Length();
                if(angle>85) continue;
                float score=distance+600*(1-alignment)+angle*2;
                if(score<best){best=score;match=e;}
            }
        }
        return match;
    }
}
