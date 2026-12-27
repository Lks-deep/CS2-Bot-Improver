using BotControllerApi;
using BotCrosshair;
using System.IO.Compression;
using System.Text.Json;

// Run with the same .NET 10 references as RouteChecks plus BotControllerApi.dll.
internal static class HabitChecks
{
    public static void Main(string[] args)
    {
        RouteChecks.Main(args);
        string folder = Path.Combine(Path.GetTempPath(), "studio-habits-" + Guid.NewGuid().ToString("N"));
        try
        {
            var ticks = new ReplayTick[24];
            var cmds = new ReplayCommandFrame[24];
            for (int i = 0; i < ticks.Length; i++)
            {
                ticks[i].WeaponDefIndex = 7;
                ticks[i].Post.OriginX = i * 2;
                ticks[i].Post.Yaw = i * 0.25f;
                ticks[i].Post.Buttons = i is >= 2 and < 12 ? 512UL : 0;
                ticks[i].Post.VelX = i < 12 ? 150 : 0;
                cmds[i].MouseDx = 2;
                cmds[i].Fields = 32;
            }
            var clip = new RecordingClip(ticks, [new SubtickMove { Button = 512, When = 0.5f }], cmds, [0,1,2,3]);
            HabitRecording.Save(folder, "de_dust2", "sample", 1f/64, clip, [(7,3),(17,180)]);
            var rows = File.ReadAllLines(Path.Combine(folder, "sample.csv"));
            Check(rows.Length == 25 && rows[3].Contains(",512,2,0,1,7,"), "Timeline preserves strafe, mouse and weapon");
            using (var file = File.OpenRead(Path.Combine(folder,"sample.br")))
            using (var compressed = new BrotliStream(file, CompressionMode.Decompress))
            {
                var read = JsonSerializer.Deserialize<RecordingClip>(compressed, HabitRecording.Json)!;
                Check(read.Ticks.Length == 24 && read.Commands[1].MouseDx == 2 && read.Subticks[0].When == 0.5 &&
                    read.InputHistory.SequenceEqual(clip.InputHistory), "Replay preserves native command, subtick and history data");
            }
            var habits = HabitRecording.LoadHabits(folder);
            Check(habits[7].ShotSpeed == 3 && habits[17].ShotSpeed == 180 && habits[7].Turns == 23, "Weapon-specific firing and turn speed");
            Check(habits[7].Strafes == 1 && habits[7].StrafeSeconds == 10f/64, "Recorded A/D duration");
            var sights = HabitRecording.LoadSights(folder,"de_dust2");
            Check(HabitRecording.Match(sights,7,new(10,0,0),0,new(0,0)) != null &&
                HabitRecording.Match(sights,17,new(10,0,0),0,new(0,0)) == null, "Preaim respects the recorded gun");
            Check(HabitRecording.Match(sights,7,new(10,0,150),0,new(0,0)) == null &&
                HabitRecording.Match(sights,7,new(10,0,0),180,new(0,0)) == null, "Preaim rejects other floors and reversed approaches");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    private static void Check(bool passed, string label)
    {
        if (!passed) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
    }
}
