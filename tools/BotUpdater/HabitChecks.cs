using BotControllerApi;
using BotStudio;
using BotCrosshair;
using System.IO.Compression;
using System.Text.Json;

// Run with the same .NET 10 references as RouteChecks plus BotControllerApi.dll.
internal static class HabitChecks
{
    private static void CheckOpenings()
    {
        string folder = Path.Combine(Path.GetTempPath(), "studio-spawn-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var info = new HabitRecording.ClipInfo(1,"de_dust2","test",1,2,DateTime.UtcNow,100,1f/64,
                new(0,0,0),[]);
            string stem = Path.Combine(folder,"de_dust2_test");
            File.WriteAllText(stem+".meta.json", JsonSerializer.Serialize(info));
            File.WriteAllLines(stem+".csv",new[]{"header"}.Concat(Enumerable.Range(0,140).Select(i =>
                FormattableString.Invariant($"{i/64f:F5},{Math.Min(i,115)*4},0,0,1,{i},200,0,0,0,1,{(i<40?42:7)},1,0"))));
            var routes = RecordedRoutes.Load(folder,"de_dust2");
            var role = new OpeningRoute("entry",new(460,0,0));
            var match = routes.FromSpawn(2,new(5,0,0),role);
            Check(routes.AtSpawn(2,new(5,0,0))?.Run.Frames.Length == 140 && routes.AtSpawn(3,new()) == null, "Real spawn route available even with a different planned lane");
            Check(match?.Run.Frames[^1].View.Yaw == 139, "Spawn sample retains weapon change and stationary view");
            Check(routes.FromSpawn(3,new(),role)==null && routes.FromSpawn(2,new(50,0,0),role)==null &&
                routes.FromSpawn(2,new(),role with {Target=new(0,500,0)})==null,"Reject other side, spawn and lane");
            var flash = info with {Events=[new(320,"grenade_thrown","flashbang")]};
            File.WriteAllText(stem+".meta.json",JsonSerializer.Serialize(flash));
            routes = RecordedRoutes.Load(folder,"de_dust2");
            Check(routes.FromSpawn(2,new(),role)==null && routes.FromSpawn(2,new(),role with {Grenade=43})!=null,
                "Flash support and entry clips have distinct roles");
            File.WriteAllLines(stem+".csv", new[]{"header"}.Concat(Enumerable.Range(0,1900).Select(i =>
                FormattableString.Invariant($"{i/64f:F5},{i*3},0,0,0,0,192,{(i==130?1:0)},0,0,0,{(i is >= 126 and < 140?43:9001)},1,0"))));
            Check(RecordedRoutes.Load(folder,"de_dust2").AtSpawn(2,new())?.Run.Frames.Length==1900,
                "An opening keeps the movement after a flash and beyond the old 24-second cutoff");
            var grenadeRoute=RecordedRoutes.Load(folder,"de_dust2").AtSpawn(2,new());
            Check(grenadeRoute is { } thrownRoute &&
                thrownRoute.Run.Frames.Any(f=>f.Gun==43 && (f.Buttons & 1)!=0) &&
                thrownRoute.Run.FirstThrownUtility()==43 && RecordedRoutes.SameHeldWeapon(46,48) &&
                RecordedRoutes.SameHeldWeapon(43,43) && !RecordedRoutes.SameHeldWeapon(43,45),
                "Recorded routes retain the actual grenade type and its attack frames");

            string shortStem=Path.Combine(folder,"de_dust2_partial");
            File.WriteAllText(shortStem+".meta.json",JsonSerializer.Serialize(info));
            File.WriteAllLines(shortStem+".csv",new[]{"header"}.Concat(Enumerable.Range(0,260).Select(i =>
                FormattableString.Invariant($"{i/64f:F5},{i*12},0,0,0,0,200,0,0,0,0,7,1,0"))));
            Check(RecordedRoutes.Load(folder,"de_dust2").AtSpawn(2,new(),new Random(5))?.Run.Frames.Length==1900,
                "Live spawn matching prefers a substantial recorded route over a short interrupted fragment");
            File.Delete(shortStem+".csv"); File.Delete(shortStem+".meta.json");
            File.WriteAllText(stem+".meta.json",JsonSerializer.Serialize(info with { Spawn=new(210,0,0) }));
            Check(RecordedRoutes.Load(folder,"de_dust2").OpeningCount==0,"Reject mid-round continuations");
        }
        finally { Directory.Delete(folder,true); }
    }

    public static void Main(string[] args)
    {
        RouteChecks.Main(args);
        CheckOpenings();
        string folder = Path.Combine(Path.GetTempPath(), "studio-habits-" + Guid.NewGuid().ToString("N"));
        try
        {
            string config = Path.Combine(folder,"studio.json");
            StudioSettings.SaveFile(config, "{}");
            var old = StudioSettings.Load(config);
            Check(old.Allows("Crouch") && old.Warmup,"Old settings retain freeze actions");
            Check(old.Allows("RecoverBomb") && old.Allows("GuardBomb"),"Existing settings enable dropped-bomb recovery and guarding");
            Check(old.Value("OpeningSource")==0 && old.Value("FreezeSweepScale")==100 && old.FreezeHabits,
                "Older settings use native openings and preserve the previous sweep amplitude");
            Check(!old.TestBotEnabled && old.TestBotName=="donk","Older settings add an opt-in test bot named donk");
            var testBotSettings=new StudioSettings { TestBotEnabled=true, TestBotName="  donk  " };
            string testBotPath=Path.Combine(folder,"testbot.json");
            StudioSettings.SaveFile(testBotPath,StudioSettings.Serialize(testBotSettings));
            var testBotLoaded=StudioSettings.Load(testBotPath);
            Check(testBotLoaded.TestBotEnabled && testBotLoaded.TestBotName=="donk",
                "Test bot settings persist and trim the in-game name");

            var legacyLearning=new StudioSettings { ApplyHabits=true };
            Check(legacyLearning.MigrateLearningRoutes() && legacyLearning.Value("OpeningSource")==2 &&
                legacyLearning.LearningRouteMigrated && !legacyLearning.MigrateLearningRoutes(),
                "Old learn-enabled settings migrate once to player-route imitation");
            legacyLearning.Tuning["OpeningSource"]=0;
            Check(!legacyLearning.MigrateLearningRoutes() && legacyLearning.Value("OpeningSource")==0,
                "A route choice made after migration is preserved");
            string recentFreeze=Path.Combine(folder,"freeze-recent");
            Directory.CreateDirectory(recentFreeze);
            var recentFrames=new[]{new FreezeRecording.Frame(0,0,0,3,false,false),
                new(0.15f,4,35,3,false,false),new(0.30f,-3,-40,1,false,false),new(0.45f,0,0,1,false,false)};
            var recentA=new FreezeRecording.Clip(1,2,0,0,0,0,recentFrames);
            var recentB=new FreezeRecording.Clip(1,2,0,0,0,0,recentFrames.Select(f=>f with {Yaw=f.Yaw+12}).ToArray());
            File.WriteAllText(Path.Combine(recentFreeze,"de_dust2_2_20261231_000001.json"),JsonSerializer.Serialize(recentA));
            File.WriteAllText(Path.Combine(recentFreeze,"de_dust2_2_20261231_000002.json"),JsonSerializer.Serialize(recentB));
            Check(FreezeRecording.Recent(recentFreeze,"de_dust2",2,10f,4).Count==2 &&
                FreezeRecording.Latest(recentFreeze,"de_dust2",2,10f)!=null,
                "Recent countdown clips can be distributed to several bots while Latest stays compatible");

            var preparation=Enumerable.Range(0,512).Select(i=>new FreezeRecording.Frame(i/64f,0,
                i is >= 128 and < 200 ? 55 : 0,i is >= 155 and < 197 ? 3 : 2,
                i is >= 162 and < 190,false)).ToArray();
            var take=FreezeRecording.Trim(2,-1015,-808,116,preparation);
            Check(take is { } && take.Delay>1.7f && take.Duration<1.7f &&
                take.Frames.Any(f=>f.Weapon==3 && f.Duck) && take.Frames[^1].Yaw==0,
                "Freeze recording trims idle time and retains the angle, crouch and weapon changes");
            string freeze=Path.Combine(folder,"freeze");
            Directory.CreateDirectory(freeze);
            File.WriteAllText(Path.Combine(freeze,"de_dust2_2_fixture.json"),JsonSerializer.Serialize(take));
            Check(FreezeRecording.Latest(freeze,"de_dust2",2,12)?.Frames.Length==take!.Frames.Length &&
                FreezeRecording.Latest(freeze,"de_dust2",3,12)==null && FreezeRecording.Latest(freeze,"de_nuke",2,12)==null &&
                FreezeRecording.Latest(freeze,"de_dust2",2,0.5f)==null,
                "Freeze playback uses a matching map and team and fits before departure");
            old.RemovedRules.Add("Crouch");
            old.RemovedRules.Add("Rotate");
            StudioSettings.SaveFile(config,StudioSettings.Serialize(old));
            var savedRules = StudioSettings.Load(config);
            Check(!savedRules.Allows("Crouch") && savedRules.Allows("Look") && !savedRules.Allows("Rotate"),
                "Removing one freeze action preserves independent rules across loads");
            savedRules.RemovedRules.Remove("Crouch");
            StudioSettings.SaveFile(config,StudioSettings.Serialize(savedRules));
            var restored = StudioSettings.Load(config);
            Check(restored.Allows("Crouch") && !restored.Allows("Rotate"),"Restore only selected rule");
            Check(restored.Allows("Nod") && restored.Allows("FreezeFace"),"Existing rule settings include new countdown gestures and departure facing");
            CheckCaptureLimits(folder);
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
            CheckRoutes(folder);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }

    private static void CheckCaptureLimits(string folder)
    {
        for (int i = 0; i < 50; i++)
            File.WriteAllText(Path.Combine(folder,$"de_dust2_20261229_101010_{i:D7}.csv"),"header");
        File.WriteAllText(Path.Combine(folder,"de_dust2_night_20261229_101010_0000000.csv"),"header");
        File.WriteAllText(Path.Combine(folder,"de_dust2_20261229_101010_0000011.csv.tmp"),"pending");
        Check(HabitRecording.CountRecordings(folder,"de_dust2") == 50 &&
            HabitRecording.CountRecordings(folder,"de_dust2_night") == 1 &&
            HabitRecording.AutomaticLimit == 48, "Recording limits count saved clips per exact map and retain the older library");

        var ticks = new ReplayTick[36];
        var commands = new ReplayCommandFrame[36];
        for (int i = 0; i < ticks.Length; i++) ticks[i].Post.Yaw = i > 0 ? -179 : 179;
        var clip = new RecordingClip(ticks, [], commands, []);
        Check(!HabitRecording.HasUsefulInput(clip,1f/64,[new(0,"equip","weapon_ak47")]),
            "Idle recording ignores an initial equip event and tiny turns across the yaw boundary");
        ticks[16].Post.OriginX = 120;
        Check(HabitRecording.HasUsefulInput(clip,1f/64,[]),"Useful capture keeps a route with real movement");
        ticks[16].Post.OriginX = 0;
        ticks[20].Post.Yaw = -151;
        Check(HabitRecording.HasUsefulInput(clip,1f/64,[]),"Useful capture keeps purposeful stationary aim");
        ticks[20].Post.Yaw = -179;
        Check(HabitRecording.HasUsefulInput(clip,1f/64,[new(16,"weapon_fire","weapon_ak47")]) &&
            !HabitRecording.HasUsefulInput(clip,1f/128,[new(16,"weapon_fire","weapon_ak47")]),
            "Useful capture keeps combat and discards fragments under the minimum duration");
    }

    private static void CheckRoutes(string folder)
    {
        var rows = new List<string> { "seconds,x,y,z,pitch,yaw,speed,buttons,mouseDx,mouseDy,mousePresent,weapon,forward,left" };
        for (int i = 0; i < 160; i++)
        {
            int step = Math.Max(0, i - 40);
            int x = 3 * step;
            int buttons = i == 54 ? 2 : i is >= 62 and <= 68 ? 4 : 0;
            float yaw = i > 110 ? (i - 110) * 13 : 8;
            if (i == 110) buttons = 2;
            string input = i < 40 ? "0.000,0.000" : "0.900,0.100";
            rows.Add(FormattableString.Invariant($"{i/64f:F5},{x},24,90,-3,{yaw},{(i < 40 ? 0 : 192)},{buttons},0,0,0,9001,{input}"));
        }
        File.WriteAllLines(Path.Combine(folder,"de_dust2_fixture.csv"),rows);
        var routes = RecordedRoutes.Load(folder,"de_dust2");
        var pos = new System.Numerics.Vector3(10,24,90);
        var goal = pos + new System.Numerics.Vector3(300,0,0);
        var view = new Aim(-3,8);
        var entry = routes.Match(pos,goal,42,view);
        Check(entry.HasValue && entry.Value.Run.Frames[0].Time >= 39/64f, "Knife recording skips the standing lead-in");
        var frames = entry!.Value.Run.Frames;
        Check(frames.Any(f => f.Buttons == 2) && frames.Any(f => f.Buttons == 4 && f.Left > 0 && f.View == view),
            "Learned route retains jump, crouch, strafe and pitch");
        Check(!frames.Any(f => f.Time >= 110/64f), "Learned box jump survives while a spinning jump is excluded");
        Check(routes.Match(pos,2*pos-goal,59,view) == null && routes.Match(pos with { Z = 180 },goal,42,view) == null &&
            routes.Match(pos,goal,7,view) == null && RecordedRoutes.Load(folder,"de_nuke").Count == 0,
            "Recorded routes reject another direction, floor, weapon or map");

        var gunRows=new List<string>{ rows[0] };
        for (int i=0;i<82;i++)
        {
            bool firing=i is >= 30 and <= 44;
            int posture=i is >= 37 and <= 52 ? 4 : 0;
            float side=i is >= 28 and <= 37 ? -1 : i is >= 42 and <= 51 ? 1 : 0;
            gunRows.Add(FormattableString.Invariant($"{i/64f:F5},10,24,90,0,0,0,{(firing ? 1 : 0)+posture},0,0,0,7,0,{side}"));
        }
        File.WriteAllLines(Path.Combine(folder,"de_dust2_contact.csv"),gunRows);
        routes=RecordedRoutes.Load(folder,"de_dust2");
        var muzzle=new System.Numerics.Vector3(10,24,154);
        var exit=muzzle+new System.Numerics.Vector3(400,0,0);
        var sights=routes.PreAimNear(pos,16,null).ToArray();
        Check(sights.Any(s=>!s.Heading.HasValue && s.Gun==7) &&
            routes.PreAimNear(pos with {Z=110},16,null).Count()==0 &&
            routes.PreAimNear(pos,9,null).Count()==0, "Raw rifle preaim can match a stationary hold and compatible weapon, while rejecting other floors or a sniper");
        var recorded=sights.First(s=>!s.Duck);
        Check(RecordedRoutes.ProjectPreAim(recorded,muzzle with {Y=36},exit)==exit &&
            RecordedRoutes.ProjectPreAim(recorded,muzzle,exit with {Z=235})==null &&
            RecordedRoutes.ProjectPreAim(recorded,muzzle,muzzle-new System.Numerics.Vector3(400,0,0))==null,
            "Recorded rifle aim projects across player offset to the same world opening and rejects different heights or directions");
        var contact=routes.MatchContact(pos,16,new(0,0));
        Check(contact!=null && contact.Frames.Any(f=>f.Left<0) && contact.Frames.Any(f=>f.Left>0) &&
            contact.Frames.Any(f=>(f.Buttons & 4)!=0) && routes.MatchContact(pos,9,new(0,0))==null &&
            routes.MatchContact(pos,16,new(0,90))==null && RecordedRoutes.Load(folder,"de_nuke").ContactCount==0,
            "Recorded contact preserves left-right and crouch near the shot only for a matched aim, gun class and map");
        string metadata=Path.Combine(folder,"de_dust2_contact.meta.json");
        var info=new HabitRecording.ClipInfo(1,"de_dust2","test",1,2,DateTime.UtcNow,100,1f/64,null,[]);
        File.WriteAllText(metadata,JsonSerializer.Serialize(info));
        Check(RecordedRoutes.Load(folder,"de_dust2").ContactCount==0,
            "Recorded attacks known to have no weapon fire do not train contact footwork");
        File.WriteAllText(metadata,JsonSerializer.Serialize(info with {Events=[new(130,"weapon_fire","weapon_ak47")]}));
        Check(RecordedRoutes.Load(folder,"de_dust2").ContactCount==1,"Actual shot events anchor contact footwork when available");
        File.WriteAllText(metadata,JsonSerializer.Serialize(info with {Map="de_dust2_custom"}));
        File.WriteAllLines(Path.Combine(folder,"de_dust2_custom_20261229_110000_0000000.csv"),gunRows);
        routes=RecordedRoutes.Load(folder,"de_dust2");
        Check(routes.ContactCount==0 && routes.PreAimCount==0,
            "Map name prefix and conflicting metadata cannot add another map's contact or preaim frames");
    }

    private static void Check(bool passed, string label)
    {
        if (!passed) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
    }
}
