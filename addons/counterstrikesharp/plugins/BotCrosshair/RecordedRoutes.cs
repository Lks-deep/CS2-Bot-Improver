using System.Globalization;
using System.Numerics;
using System.Text.Json;
using CounterStrikeSharp.API;

namespace BotCrosshair;

internal sealed partial class RecordedRoutes
{
    internal readonly record struct Frame(float Time, Vector3 Pos, Aim View, ulong Buttons, int Gun, float Forward, float Left);
    internal sealed record PathRun(string Name, Frame[] Frames)
    {
        public int? FirstThrownUtility()
        {
            foreach (var frame in Frames)
                if (frame.Gun is 43 or 44 or 45 or 46 or 47 or 48 && (frame.Buttons & (ulong)PlayerButtons.Attack) != 0)
                    return frame.Gun;
            return null;
        }
    }
    internal readonly record struct Entry(PathRun Run, int Index);
    internal readonly record struct PreAim(Vector3 Position, Aim View, int Gun, float? Heading, bool Duck);
    internal sealed record ContactSample(Frame Anchor, Frame[] Frames);
    private readonly Dictionary<(int X,int Y), List<Entry>> cells = new();
    private readonly Dictionary<(int X,int Y), List<PreAim>> preAimCells = new();
    private readonly Dictionary<(int X,int Y), List<ContactSample>> contactCells = new();
    public int Count { get; private set; }
    public int PreAimCount { get; private set; }
    public int ContactCount { get; private set; }

    private static (int,int) Cell(Vector3 p) => ((int)MathF.Floor(p.X/64),(int)MathF.Floor(p.Y/64));
    internal static int Weapon(int def) => def is 42 or 59 or 9001 or >= 500 and < 526 ? 9001 : def;
    internal static bool IsUtility(int def) => def is 43 or 44 or 45 or 46 or 47 or 48;
    internal static bool SameHeldWeapon(int first,int second)
    {
        if (Weapon(first)==Weapon(second)) return true;
        return (first==46 || first==48) && (second==46 || second==48);
    }
    private static bool WalkWeapon(int def) => def == 9001 || def is > 0 and <= 40 or 60 or 61 or 63 or 64 or 43 or 44 or 45 or 46 or 47 or 48;
    private static int GunClass(int gun) => gun switch
    {
        1 or 2 or 3 or 4 or 30 or 32 or 36 or 61 or 63 or 64 => 1,
        7 or 8 or 10 or 13 or 16 or 39 or 60 => 2,
        17 or 19 or 23 or 24 or 26 or 33 or 34 => 3,
        9 or 11 or 38 or 40 => 4,
        25 or 27 or 29 or 35 => 5,
        14 or 28 => 6,
        _ => 0
    };
    internal static bool SimilarGun(int recorded, int active) =>
        GunClass(recorded) is var kind && kind != 0 && kind == GunClass(active);

    internal static RecordedRoutes Load(string folder,string map)
    {
        var paths = new RecordedRoutes();
        if (!Directory.Exists(folder)) return paths;
        foreach (string file in Directory.EnumerateFiles(folder,map + "_*.csv").OrderDescending())
        {
            if (!BelongsToMap(file,map)) continue;
            try { paths.AddFile(file,map); }
            catch (IOException) { /* A recording can be moved while scanning. */ }
        }
        return paths;
    }

    private static bool BelongsToMap(string file,string map)
    {
        const string timestamp="yyyyMMdd_HHmmss_fffffff";
        string name=Path.GetFileNameWithoutExtension(file);
        if (!name.StartsWith(map+"_",StringComparison.Ordinal)) return false;
        int separator=name.Length-timestamp.Length-1;
        return separator<0 || name[separator]!='_' ||
            !DateTime.TryParseExact(name.AsSpan(separator+1),timestamp,CultureInfo.InvariantCulture,DateTimeStyles.None,out _) ||
            name.AsSpan(0,separator).SequenceEqual(map);
    }

    private void AddFile(string file,string map)
    {
        var info=ReadClipInfo(file);
        if (info!=null && info.Map!=map) return;
        var frames = new List<Frame>();
        var opening = new List<Frame>();
        var gunFrames = new List<Frame>();
        var shotTimes = ShotTimes(info);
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
            { collecting=false; Finish(); IndexGunFrames(gunFrames,shotTimes); continue; }
            bool Number(int i,out float n) => float.TryParse(r[i],NumberStyles.Float,CultureInfo.InvariantCulture,out n) && float.IsFinite(n);
            if (!Number(0,out var time) || !Number(1,out var x) || !Number(2,out var y) || !Number(3,out var z) ||
                !Number(4,out var pitch) || !Number(5,out var yaw) || !Number(6,out var speed) ||
                !Number(12,out var forward) || !Number(13,out var left))
            { collecting=false; Finish(); IndexGunFrames(gunFrames,shotTimes); continue; }
            var f = new Frame(time,new(x,y,z),new(pitch,yaw),buttons,Weapon(def),forward,left);
            if (gunFrames.Count>0 && (GunClass(f.Gun)==0 || f.Gun!=gunFrames[^1].Gun ||
                time<=gunFrames[^1].Time || time-gunFrames[^1].Time>0.085f ||
                Vector3.DistanceSquared(f.Pos,gunFrames[^1].Pos)>32*32)) IndexGunFrames(gunFrames,shotTimes);
            if (GunClass(f.Gun)!=0) gunFrames.Add(f);
            bool utility = f.Gun is 43 or 44 or 45 or 46 or 47 or 48;
            if (collecting)
            {
                if (((buttons & 1) != 0 && !utility) || (!WalkWeapon(f.Gun) && !utility) ||
                    (opening.Count > 0 && (time <= opening[^1].Time || time-opening[^1].Time > 0.085f ||
                    Vector3.DistanceSquared(opening[^1].Pos,f.Pos)>32*32))) collecting=false;
                else opening.Add(f);
            }
            if (!WalkWeapon(f.Gun) || ((buttons & 1)!=0 && !utility)) { Finish(); continue; }
            if (frames.Count>0 && (time<=frames[^1].Time || time-frames[^1].Time>0.085f ||
                frames[^1].Gun!=f.Gun || Vector3.DistanceSquared(frames[^1].Pos,f.Pos)>32*32)) Finish();
            if (!utility && speed < 6 && forward == 0 && left == 0)
            {
                if (frames.Count==0) continue;
                if (stationarySince<0) stationarySince=time;
                if (time-stationarySince>0.25f) { Finish(); continue; }
            }
            else stationarySince=-1;
            frames.Add(f);
        }
        Finish();
        IndexGunFrames(gunFrames,shotTimes);
        AddOpening(file,info,opening);
    }

    private static HabitRecording.ClipInfo? ReadClipInfo(string file)
    {
        string metadata = Path.ChangeExtension(file,".meta.json");
        if (!File.Exists(metadata)) return null;
        try
        {
            return JsonSerializer.Deserialize<HabitRecording.ClipInfo>(File.ReadAllText(metadata));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private static float[]? ShotTimes(HabitRecording.ClipInfo? info)
    {
        if (info?.Events==null || info.TickInterval is <=0 or >0.1f || !float.IsFinite(info.TickInterval)) return null;
        return info.Events.Where(e=>e.Action=="weapon_fire" && e.Tick>=info.StartTick)
            .Select(e=>(e.Tick-info.StartTick)*info.TickInterval).Order().ToArray();
    }

    private void IndexGunFrames(List<Frame> frames,float[]? shotTimes)
    {
        float lastAim=-10, lastAttack=-10;
        for (int i=0;i<frames.Count;i++)
        {
            Frame f=frames[i];
            bool attacking=(f.Buttons & (ulong)PlayerButtons.Attack)!=0;
            if (attacking)
            {
                if (f.Time-lastAttack>0.32f && CloseToShot(shotTimes,f.Time)) IndexContact(frames,i);
                lastAttack=f.Time;
            }
            if (attacking || f.Time-lastAttack<0.22f || f.Time-lastAim<0.084f || f.View.Pitch is < -28 or > 28 ||
                (f.Buttons & (ulong)PlayerButtons.Jump)!=0) continue;
            lastAim=f.Time;
            var prior=frames[Math.Max(0,i-5)].Pos;
            var movement=f.Pos-prior;
            if (MathF.Abs(movement.Z)>13) continue;
            float? heading=new Vector2(movement.X,movement.Y).LengthSquared()>3*3 ? Aim.Toward(movement).Yaw : null;
            var key=Cell(f.Pos);
            if (!preAimCells.TryGetValue(key,out var list)) preAimCells[key]=list=[];
            var sample=new PreAim(f.Pos,f.View,f.Gun,heading,(f.Buttons & (ulong)PlayerButtons.Duck)!=0);
            if (list.Count>=512 || list.Any(s=>s.Gun==sample.Gun && s.Duck==sample.Duck &&
                Vector3.DistanceSquared(s.Position,sample.Position)<10*10 && s.View.OffsetTo(sample.View).LengthSquared()<3*3 &&
                (s.Heading.HasValue==sample.Heading.HasValue && (!s.Heading.HasValue ||
                MathF.Abs(Aim.Wrap(s.Heading.Value-sample.Heading!.Value))<25)))) continue;
            list.Add(sample);
            PreAimCount++;
        }
        frames.Clear();
    }

    private static bool CloseToShot(float[]? shots,float time)
    {
        // Older recordings predate weapon-fire metadata. Their attack edge
        // still provides the timing for the recorded steps.
        if (shots==null) return true;
        int index=Array.BinarySearch(shots,time);
        if (index>=0) return true;
        index=~index;
        return (index<shots.Length && shots[index]-time<=0.14f) ||
            (index>0 && time-shots[index-1]<=0.05f);
    }

    private void IndexContact(List<Frame> frames,int shot)
    {
        var anchor=frames[shot];
        if (anchor.View.Pitch is < -30 or > 30) return;
        int begin=shot, end=shot;
        while (begin>0 && anchor.Time-frames[begin-1].Time<=0.095f) begin--;
        while (end+1<frames.Count && frames[end+1].Time-frames[begin].Time<=0.42f) end++;
        if (frames[end].Time-frames[begin].Time<0.15f) return;
        const ulong duck=(ulong)PlayerButtons.Duck, jump=(ulong)PlayerButtons.Jump;
        bool action=false;
        for (int i=begin;i<=end;i++)
        {
            var frame=frames[i];
            if (MathF.Abs(frame.Pos.Z-anchor.Pos.Z)>12 || anchor.View.OffsetTo(frame.View).LengthSquared()>36*36 ||
                Vector3.DistanceSquared(frame.Pos,anchor.Pos)>66*66 || (frame.Buttons & jump)!=0) return;
            action |= MathF.Abs(frame.Left)>=0.23f || (frame.Buttons & duck)!=0;
        }
        if (!action) return;
        var key=Cell(anchor.Pos);
        if (!contactCells.TryGetValue(key,out var list)) contactCells[key]=list=[];
        if (list.Count>=96) return;
        list.Add(new(anchor,frames.GetRange(begin,end-begin+1).ToArray()));
        ContactCount++;
    }

    internal IEnumerable<PreAim> PreAimNear(Vector3 pos,int gun,float? heading)
    {
        var (cx,cy)=Cell(pos);
        for (int x=cx-2;x<=cx+2;x++) for (int y=cy-2;y<=cy+2;y++)
        {
            if (!preAimCells.TryGetValue((x,y),out var entries)) continue;
            foreach (var sample in entries)
            {
                if (!SimilarGun(sample.Gun,gun) || MathF.Abs(sample.Position.Z-pos.Z)>14 ||
                    Vector3.DistanceSquared(sample.Position,pos)>78*78 ||
                    heading.HasValue && sample.Heading.HasValue && MathF.Abs(Aim.Wrap(sample.Heading.Value-heading.Value))>102)
                    continue;
                yield return sample;
            }
        }
    }

    internal ContactSample? MatchContact(Vector3 pos,int gun,Aim target)
    {
        var (cx,cy)=Cell(pos);
        ContactSample? best=null;
        float bestScore=float.PositiveInfinity;
        for (int x=cx-1;x<=cx+1;x++) for (int y=cy-1;y<=cy+1;y++)
        {
            if (!contactCells.TryGetValue((x,y),out var entries)) continue;
            foreach (var sample in entries)
            {
                var anchor=sample.Anchor;
                float distance=Vector3.DistanceSquared(anchor.Pos,pos);
                float angle=target.OffsetTo(anchor.View).LengthSquared();
                if (!SimilarGun(anchor.Gun,gun) || MathF.Abs(anchor.Pos.Z-pos.Z)>14 || distance>56*56 ||
                    angle>24*24) continue;
                float score=distance+angle*4+(anchor.Gun==gun ? 0 : 280);
                if (score>=bestScore) continue;
                bestScore=score;
                best=sample;
            }
        }
        return best;
    }

    internal static Vector3? ProjectPreAim(PreAim sample, Vector3 eye, Vector3 focus)
    {
        const float radians=MathF.PI/180f;
        var referenceEye=sample.Position+Vector3.UnitZ*(sample.Duck ? 47f : 64f);
        var delta=focus-eye;
        var plane=new Vector3(delta.X,delta.Y,0);
        if (plane.LengthSquared()<96*96) return null;
        plane=Vector3.Normalize(plane);
        float pitch=sample.View.Pitch*radians, yaw=sample.View.Yaw*radians;
        var direction=new Vector3(MathF.Cos(pitch)*MathF.Cos(yaw),MathF.Cos(pitch)*MathF.Sin(yaw),-MathF.Sin(pitch));
        float forward=Vector3.Dot(direction,plane);
        if (forward<0.94f) return null;
        float range=Vector3.Dot(focus-referenceEye,plane)/forward;
        if (range is < 75 or > 1950) return null;
        var point=referenceEye+direction*range;
        float lateralLimit=Math.Clamp(delta.Length()*0.20f,42f,110f);
        if (MathF.Abs(point.Z-focus.Z)>42 || new Vector2(point.X-focus.X,point.Y-focus.Y).LengthSquared()>lateralLimit*lateralLimit)
            return null;
        return point;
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
