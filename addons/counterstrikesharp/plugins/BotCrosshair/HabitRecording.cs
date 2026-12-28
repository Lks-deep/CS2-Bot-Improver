using System.Numerics;
using System.IO.Compression;
using System.Text.Json;
using BotControllerApi;

namespace BotCrosshair;

internal sealed class WeaponHabit
{
    public int Turns { get; set; }
    public int Shots { get; set; }
    public float TurnSpeed { get; set; }
    public float ShotSpeed { get; set; }
    public int Strafes { get; set; }
    public float StrafeSeconds { get; set; }
    public void Strafe(float seconds)
    {
        if (seconds is < 0.08f or > 0.8f) return;
        StrafeSeconds += (seconds - StrafeSeconds) / Math.Min(++Strafes, 120);
    }
    public void Turn(float degreesPerSecond)
    {
        if (degreesPerSecond is < 8 or > 720) return;
        TurnSpeed += (degreesPerSecond - TurnSpeed) / Math.Min(++Turns, 800);
    }
    public void Shot(float speed)
    {
        ShotSpeed += (speed - ShotSpeed) / Math.Min(++Shots, 100);
    }
}

internal static class HabitRecording
{
    internal sealed record ActionEvent(int Tick, string Action, string Weapon);
    internal sealed record Point(float X, float Y, float Z);
    internal sealed record ClipInfo(int Version, string Map, string Session, int Round, int Team, DateTime StartedAt,
        int StartTick, float TickInterval, Point? Spawn, ActionEvent[] Events);
    internal sealed record Sight(int Gun, float X, float Y, float Z, float Heading, float Pitch, float Yaw);
    internal static List<Sight> LoadSights(string folder, string map)
    {
        string path = Path.Combine(folder, map + ".angles.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<List<Sight>>(File.ReadAllText(path)) ?? new() : new();
    }

    internal static Sight? Match(IEnumerable<Sight> samples, int gun, Vector3 pos, float heading, Aim current)
    {
        float best = 112 * 112;
        Sight? result = null;
        foreach (var s in samples)
        {
            if (s.Gun != gun || Math.Abs(s.Z-pos.Z) > 36 || Math.Abs(Aim.Wrap(s.Heading-heading)) > 28 ||
                current.OffsetTo(new(s.Pitch,s.Yaw)).Length() > 55) continue;
            float d = Vector3.DistanceSquared(pos, new(s.X,s.Y,s.Z));
            if (d >= best) continue;
            best = d;
            result = s;
        }
        return result;
    }

    internal static readonly JsonSerializerOptions Json = new() { IncludeFields = true };
    internal static Dictionary<int, WeaponHabit> LoadHabits(string folder)
    {
        string path = Path.Combine(folder, "weapons.json");
        return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<int, WeaponHabit>>(File.ReadAllText(path)) ?? new() : new();
    }

    public static void Save(string folder, string map, string name, float interval, RecordingClip clip, List<(int Gun, float Speed)> shots, ClipInfo? info = null)
    {
        Directory.CreateDirectory(folder);
        var habits = LoadHabits(folder);
        var sights = LoadSights(folder, map);
        WeaponHabit For(int gun)
        {
            if (!habits.TryGetValue(gun, out var h)) habits[gun] = h = new();
            return h;
        }
        foreach (var shot in shots) For(shot.Gun).Shot(shot.Speed);
        string stem = Path.Combine(folder, name);
        try
        {
            using (var file = File.Create(stem + ".br.tmp"))
            using (var compressed = new BrotliStream(file, CompressionLevel.Fastest))
                JsonSerializer.Serialize(compressed, clip, Json);
            using (var rows = new StreamWriter(stem + ".csv.tmp"))
            {
                rows.WriteLine("seconds,x,y,z,pitch,yaw,speed,buttons,mouseDx,mouseDy,mousePresent,weapon,forward,left");
                int previousSide = 0, strafeStart = 0, previousGun = 0;
                for (int i = 0; i < clip.Ticks.Length; i++)
                {
                    var tick = clip.Ticks[i];
                    var p = tick.Post;
                    var cmd = clip.Commands[i];
                    int side = (p.Buttons & 1536UL) switch { 512 => 1, 1024 => -1, _ => 0 };
                    if (side != previousSide || tick.WeaponDefIndex != previousGun)
                    {
                        if (previousSide != 0 && strafeStart > 0 && previousGun == tick.WeaponDefIndex)
                            For(previousGun).Strafe((i-strafeStart)*interval);
                        previousSide = side;
                        strafeStart = i;
                        previousGun = tick.WeaponDefIndex;
                    }
                    float speed = MathF.Sqrt(p.VelX * p.VelX + p.VelY * p.VelY);
                    float turn = i == 0 ? 0 : new Aim(clip.Ticks[i-1].Post.Pitch, clip.Ticks[i-1].Post.Yaw)
                        .OffsetTo(new Aim(p.Pitch,p.Yaw)).Length() / interval;
                    For(tick.WeaponDefIndex).Turn(turn);
                    if (i % 12 == 0 && speed is > 45 and < 280 && (p.Buttons & 1) == 0 &&
                        p.Pitch is > -26 and < 25 && turn < 160 && tick.WeaponDefIndex is > 0 and < 41)
                    {
                        float heading = MathF.Atan2(p.VelY,p.VelX)*180f/MathF.PI;
                        var previous = Match(sights,tick.WeaponDefIndex,new(p.OriginX,p.OriginY,p.OriginZ),heading,new(p.Pitch,p.Yaw));
                        if (previous != null) sights.Remove(previous);
                        sights.Add(new(tick.WeaponDefIndex,p.OriginX,p.OriginY,p.OriginZ,heading,p.Pitch,p.Yaw));
                    }
                    rows.WriteLine(FormattableString.Invariant($"{i*interval:F5},{p.OriginX:F2},{p.OriginY:F2},{p.OriginZ:F2},{p.Pitch:F3},{p.Yaw:F3},{speed:F2},{p.Buttons},{cmd.MouseDx},{cmd.MouseDy},{((cmd.Fields & 32) != 0 ? 1 : 0)},{tick.WeaponDefIndex},{cmd.ForwardMove:F3},{cmd.LeftMove:F3}"));
                }
            }
            if (info != null)
                BotStudio.StudioSettings.SaveFile(stem + ".meta.json", JsonSerializer.Serialize(info));
            File.Move(stem + ".br.tmp", stem + ".br");
            File.Move(stem + ".csv.tmp", stem + ".csv");
            BotStudio.StudioSettings.SaveFile(Path.Combine(folder,"weapons.json"),JsonSerializer.Serialize(habits));
            BotStudio.StudioSettings.SaveFile(Path.Combine(folder,map + ".angles.json"),JsonSerializer.Serialize(sights.TakeLast(2000)));
        }
        finally { File.Delete(stem + ".br.tmp"); File.Delete(stem + ".csv.tmp"); }
    }
}
