using System.Globalization;
using System.Numerics;
using System.Threading.Tasks;
using BotControllerApi;
using BotStudio;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Commands;
using Microsoft.Extensions.Logging;

namespace BotCrosshair;

public sealed partial class BotCrosshair
{
    private sealed record TestBotCandidate(string Stem, string File, HabitRecording.ClipInfo Info, Vector3 Start);
    private enum TestBotPhase { Catalog, Choosing, Loading, Waiting, Replaying, Finished, Missing, Failed }
    private static readonly Dictionary<string, int> TestBotWeaponDefs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["weapon_deagle"]=1, ["weapon_elite"]=2, ["weapon_fiveseven"]=3, ["weapon_glock"]=4,
        ["weapon_ak47"]=7, ["weapon_aug"]=8, ["weapon_awp"]=9, ["weapon_famas"]=10, ["weapon_g3sg1"]=11,
        ["weapon_galilar"]=13, ["weapon_m249"]=14, ["weapon_m4a1"]=16, ["weapon_mac10"]=17, ["weapon_p90"]=19,
        ["weapon_mp5sd"]=23, ["weapon_ump45"]=24, ["weapon_xm1014"]=25, ["weapon_bizon"]=26, ["weapon_mag7"]=27,
        ["weapon_negev"]=28, ["weapon_sawedoff"]=29, ["weapon_tec9"]=30, ["weapon_taser"]=31, ["weapon_hkp2000"]=32,
        ["weapon_mp7"]=33, ["weapon_mp9"]=34, ["weapon_nova"]=35, ["weapon_p250"]=36, ["weapon_scar20"]=38,
        ["weapon_sg556"]=39, ["weapon_ssg08"]=40, ["weapon_m4a1_silencer"]=60, ["weapon_usp_silencer"]=61,
        ["weapon_cz75a"]=63, ["weapon_revolver"]=64
    };
    private static readonly Dictionary<int, int> TestBotPrices = new()
    {
        [1]=700,[2]=300,[3]=500,[4]=200,[7]=2700,[8]=3300,[9]=4750,[10]=2050,[11]=5000,[13]=1800,
        [14]=5200,[16]=3100,[17]=1050,[19]=2350,[23]=1500,[24]=1200,[25]=2000,[26]=1400,[27]=1300,
        [28]=1700,[29]=1100,[30]=500,[31]=200,[32]=200,[33]=1500,[34]=1250,[35]=1050,[36]=300,
        [38]=5000,[39]=3000,[40]=1700,[43]=200,[44]=300,[45]=300,[46]=400,[47]=50,[48]=600,
        [60]=2900,[61]=200,[63]=500,[64]=600
    };
    private sealed class TestBotRun(int slot, nint pawn, byte team, Vector3 spawn)
    {
        public readonly int Slot = slot;
        public readonly nint Pawn = pawn;
        public readonly byte Team = team;
        public readonly Vector3 Spawn = spawn;
        public long LockToken;
        public TestBotPhase Phase = TestBotPhase.Catalog;
        public TestBotCandidate? Candidate;
        public Task<RecordingClip>? Loading;
        public RecordingClip? Clip;

        public int Observed;
        public double SumPositionSq, SumAngleSq;
        public float MaxPosition, MaxAngle;
        public bool InventoryPrepared;
        public bool Reported;
    }

    private List<TestBotCandidate> testBotCatalog = new();
    private Task<List<TestBotCandidate>>? readingTestBots;
    private string testBotCatalogMap = "";
    private bool testBotCatalogReady, reloadTestBots;
    private readonly Dictionary<int, TestBotRun> testBotRuns = new();
    private readonly HashSet<string> rejectedTestBotClips = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> lastTestBotClip = new(StringComparer.OrdinalIgnoreCase);
    private int testBotStarts, testBotFrames, testBotCompleted, testBotMissing, testBotPurchases, testBotObserved, testBotThrows;

    private bool TestBotNameMatches(CCSPlayerController player)
    {
        if (!studio.TestBotEnabled || player is not { IsValid: true, IsBot: true }) return false;
        string wanted = (studio.TestBotName ?? "donk").Trim();
        return wanted.Length > 0 &&
            string.Equals((player.PlayerName ?? "").Trim(), wanted, StringComparison.OrdinalIgnoreCase);
    }

    private bool IsTestBot(CCSPlayerController player) => TestBotNameMatches(player);

    private void RegisterTestBot()
    {
        AddCommand("css_testbot", "Dedicated 1:1 test bot: status, on, off, name", (player, command) =>
        {
            if (!Host(player)) return;
            string mode = command.ArgCount > 1 ? command.GetArg(1).ToLowerInvariant() : "status";
            if (mode is "on" or "off")
            {
                studio.TestBotEnabled = mode == "on";
                SaveStudioSettings();
                StopAllTestBotRuns();
                testBotCatalogReady = false;
                if (studio.TestBotEnabled) LoadTestBotCatalog();
            }
            else if (mode == "name")
            {
                string name = command.ArgCount > 2 ? command.GetArg(2).Trim() : "";
                if (name.Length == 0 || name.Length > 64)
                {
                    command.ReplyToCommand("用法：css_testbot name donk。名字最多 64 个字符。");
                    return;
                }
                studio.TestBotName = name;
                SaveStudioSettings();
                StopAllTestBotRuns();
                testBotCatalogReady = false;
                if (studio.TestBotEnabled) LoadTestBotCatalog();
            }
            else if (mode != "status")
            {
                command.ReplyToCommand("用法：css_testbot status | on | off | name <游戏内人机名>");
                return;
            }
            string state = studio.TestBotEnabled ? "开启" : "关闭";
            string running = testBotRuns.Count == 0 ? "本回合未发现匹配人机" :
                string.Join(" / ", testBotRuns.Values.OrderBy(r => r.Slot)
                    .Select(r => $"{Utilities.GetPlayerFromSlot(r.Slot)?.PlayerName ?? ("槽位 " + r.Slot)}={r.Phase}" +
                        (r.Candidate == null ? "" : ":" + r.Candidate.Stem)));
            command.ReplyToCommand($"[Studio] 专属测试人机：{state}，名字 {studio.TestBotName.Trim()}。{running}。");
            command.ReplyToCommand($"本图候选录制 {testBotCatalog.Count} 段，已开始 {testBotStarts} 次，累计 {testBotFrames} 帧，完成 {testBotCompleted} 次，实际投出道具 {testBotThrows} 次，无匹配等待 {testBotMissing} 次。");
        });
    }

    private void SaveStudioSettings()
    {
        string path = Path.GetFullPath(Path.Combine(ModuleDirectory, "../../data/BotCrosshair/studio.json"));
        StudioSettings.SaveFile(path, StudioSettings.Serialize(studio));
    }

    private void LoadTestBotCatalog()
    {
        if (!studio.TestBotEnabled || !mapReady) return;
        if (readingTestBots != null) { reloadTestBots = true; return; }
        string folder = HabitFolder, map = SafeMap(Server.MapName);
        testBotCatalogMap = map;
        readingTestBots = Task.Run(() => ScanTestBotCatalog(folder, map));
    }

    private static List<TestBotCandidate> ScanTestBotCatalog(string folder, string map)
    {
        var result = new List<TestBotCandidate>();
        if (!Directory.Exists(folder)) return result;
        foreach (string metadata in Directory.EnumerateFiles(folder, map + "_*.meta.json").OrderDescending())
        {
            try
            {
                HabitRecording.ClipInfo? info = System.Text.Json.JsonSerializer.Deserialize<HabitRecording.ClipInfo>(File.ReadAllText(metadata));
                if (info is not { Version: 1, Spawn: { } spawn } || info.Map != map || info.Team is not (2 or 3) ||
                    !float.IsFinite(info.StartFreezeRemaining ?? 0) || info.FreezeFrames < 0) continue;
                string stem = metadata[..^".meta.json".Length];
                string raw = stem + ".br", csv = stem + ".csv";
                if (!File.Exists(raw) || !File.Exists(csv)) continue;
                using var reader = new StreamReader(csv);
                if (reader.ReadLine() == null) continue;
                string? row = reader.ReadLine();
                if (row == null) continue;
                string[] columns = row.Split(',');
                if (columns.Length != 14 ||
                    !float.TryParse(columns[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
                    !float.TryParse(columns[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) ||
                    !float.TryParse(columns[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float z)) continue;
                Vector3 start = new(x, y, z), expected = new(spawn.X, spawn.Y, spawn.Z);
                if (Vector3.DistanceSquared(start, expected) > 48 * 48) continue;
                result.Add(new TestBotCandidate(Path.GetFileName(stem), raw, info, start));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        }
        return result.OrderByDescending(c => c.Info.StartedAt).ToList();
    }

    private void PollTestBotCatalog()
    {
        if (readingTestBots is not { IsCompleted: true } job) return;
        readingTestBots = null;
        if (testBotCatalogMap == SafeMap(Server.MapName))
        {
            if (job.IsCompletedSuccessfully)
            {
                testBotCatalog = job.Result;
                testBotCatalogReady = true;
            }
            else Logger.LogWarning(job.Exception, "[Studio TestBot] Unable to scan recordings");
        }
        if (reloadTestBots) { reloadTestBots = false; LoadTestBotCatalog(); }
    }

    private void UpdateTestBots(float now, CCSGameRules? rules)
    {
        if (!studio.TestBotEnabled)
        {
            if (testBotRuns.Count > 0) StopAllTestBotRuns();
            return;
        }
        if (!mapReady || controller == null || roundOver) return;
        PollTestBotCatalog();
        if (!testBotCatalogReady && readingTestBots == null) LoadTestBotCatalog();
        var roster = GameRoster.Players().Where(p => p is { IsValid: true, IsBot: true, PawnIsAlive: true, TeamNum: 2 or 3 } && TestBotNameMatches(p))
            .ToArray();
        foreach (int slot in testBotRuns.Keys.Where(slot => roster.All(p => p.Slot != slot)).ToArray())
            StopTestBotRun(slot);
        foreach (var player in roster)
        {
            var pawn = player.PlayerPawn.Value!;
            if (!testBotRuns.TryGetValue(player.Slot, out var run) || run.Pawn != pawn.Handle)
            {
                if (run != null) StopTestBotRun(player.Slot);
                run = new TestBotRun(player.Slot, pawn.Handle, player.TeamNum, Position(pawn.AbsOrigin!));
                testBotRuns[player.Slot] = run;
                EnsureTestBotLock(run);
            }
            UpdateTestBotRun(player, run, pawn, now, rules);
        }
    }

    private void UpdateTestBotRun(CCSPlayerController player, TestBotRun run, CCSPlayerPawn pawn, float now, CCSGameRules? rules)
    {
        if (run.Phase == TestBotPhase.Replaying)
        {
            if (!controller!.IsReplaying(run.Slot))
            {
                FinishTestBotReplay(player, run, pawn, now);
                return;
            }
            if (controller.TryGetReplayTick(run.Slot, out ReplayTick tick))
            {
                run.Observed++;
                testBotObserved++;
                if (pawn.AbsOrigin is { } at)
                {
                    var position = Position(at);
                    var expected = new Vector3(tick.Post.OriginX, tick.Post.OriginY, tick.Post.OriginZ);
                    float error = Vector3.Distance(position, expected);
                    float angle = ReadView(pawn).OffsetTo(new Aim(tick.Post.Pitch, tick.Post.Yaw)).Length();
                    run.SumPositionSq += error * error;
                    run.SumAngleSq += angle * angle;
                    run.MaxPosition = MathF.Max(run.MaxPosition, error);
                    run.MaxAngle = MathF.Max(run.MaxAngle, angle);
                }
            }
            testBotFrames++;
            return;
        }
        if (run.Phase is TestBotPhase.Finished or TestBotPhase.Missing or TestBotPhase.Failed) return;
        if (!testBotCatalogReady)
        {
            EnsureTestBotLock(run);
            return;
        }
        if (run.Phase == TestBotPhase.Catalog)
        {
            run.Phase = TestBotPhase.Choosing;
            ChooseTestBotCandidate(run);
        }
        if (run.Phase == TestBotPhase.Loading)
        {
            EnsureTestBotLock(run);
            if (run.Loading is not { IsCompleted: true } loading) return;
            run.Loading = null;
            if (!loading.IsCompletedSuccessfully)
            {
                if (run.Candidate != null) rejectedTestBotClips.Add(run.Candidate.Stem);
                Logger.LogWarning(loading.Exception, "[Studio TestBot] Recording load failed");
                run.Phase = TestBotPhase.Choosing;
                ChooseTestBotCandidate(run);
                if (run.Phase != TestBotPhase.Loading) return;
            }
            else
            {
                RecordingClip clip = loading.Result;
                if (!ValidTestBotClip(run, clip))
                {
                    if (run.Candidate != null) rejectedTestBotClips.Add(run.Candidate.Stem);
                    run.Phase = TestBotPhase.Choosing;
                    ChooseTestBotCandidate(run);
                    if (run.Phase != TestBotPhase.Loading) return;
                }
                else
                {
                    run.Clip = clip;
                    run.Phase = TestBotPhase.Waiting;
                    if (!run.InventoryPrepared)
                    {
                        PrepareTestBotInventory(run, player, pawn, run.Clip);
                        run.InventoryPrepared = true;
                    }
                }
            }
        }
        if (run.Phase != TestBotPhase.Waiting || run.Clip == null || run.Candidate == null) return;
        EnsureTestBotLock(run);
        bool live = !frozen && !roundOver && rules is { WarmupPeriod: false };
        bool freeze = frozen && rules is { FreezePeriod: true, WarmupPeriod: false };
        float remaining = freeze ? FreezeRemaining(now, rules!) : 0;
        int skip = 0;
        if (freeze)
        {
            if (run.Candidate.Info.StartFreezeRemaining is not float recordedRemaining || recordedRemaining <= 0.05f ||
                run.Candidate.Info.FreezeFrames <= 1) return;
            if (remaining > recordedRemaining + 0.03f) return;
            float late = MathF.Max(0, recordedRemaining - remaining);
            float interval = Math.Clamp(run.Candidate.Info.TickInterval, 1f / 128, 1f / 16);
            skip = late <= 0 ? 0 : (int)MathF.Ceiling(late / interval);
            if (skip >= run.Candidate.Info.FreezeFrames - 1) return;
        }
        else if (live && run.Candidate.Info.FreezeFrames > 0 && run.Candidate.Info.StartFreezeRemaining is > 0.05f)
            skip = run.Candidate.Info.FreezeFrames;
        else if (!live) return;
        RecordingClip playable = skip > 0 ? TrimRecordingClip(run.Clip, skip) : run.Clip;
        if (playable.Ticks.Length < 2)
        {
            FailTestBot(player, run, "录制去掉倒计时后不足两帧");
            return;
        }
        StartTestBotReplay(player, run, pawn, playable, now);
    }

    private void ChooseTestBotCandidate(TestBotRun run)
    {
        var options = testBotCatalog.Where(candidate => candidate.Info.Team == run.Team &&
                candidate.Info.Spawn is { } spawn &&
                Vector3.DistanceSquared(new Vector3(spawn.X, spawn.Y, spawn.Z), run.Spawn) <= 44 * 44 &&
                MathF.Abs(spawn.Z - run.Spawn.Z) <= 12 &&
                !rejectedTestBotClips.Contains(candidate.Stem)).ToList();
        if (options.Count == 0)
        {
            run.Phase = TestBotPhase.Missing;
            testBotMissing++;
            if (!run.Reported && Utilities.GetPlayerFromSlot(0) is { } host)
                host.PrintToChat($"[Studio] {Utilities.GetPlayerFromSlot(run.Slot)?.PlayerName ?? "测试人机"} 在当前出生位没有匹配录制，本回合原地等待。");
            run.Reported = true;
            EnsureTestBotLock(run);
            return;
        }
        string key = $"{run.Team}:{MathF.Round(run.Spawn.X)}:{MathF.Round(run.Spawn.Y)}:{MathF.Round(run.Spawn.Z)}";
        string? previous = lastTestBotClip.GetValueOrDefault(key);
        if (options.Count > 1 && previous != null) options.RemoveAll(candidate => candidate.Stem == previous);
        var selected = options[Random.Shared.Next(options.Count)];
        lastTestBotClip[key] = selected.Stem;
        run.Candidate = selected;
        run.Phase = TestBotPhase.Loading;
        run.Loading = Task.Run(() => ReadPlayback(selected.File));
        EnsureTestBotLock(run);
    }

    private static void missingCount(ref int count) => count++;

    private bool ValidTestBotClip(TestBotRun run, RecordingClip clip)
    {
        if (clip.Ticks.Length < 2 || clip.Commands.Length != clip.Ticks.Length ||
            clip.Metadata?.ServerTicks is { Length: > 0 } ticks && ticks.Length != clip.Ticks.Length) return false;
        var first = clip.Ticks[0].Pre;
        Vector3 start = new(first.OriginX, first.OriginY, first.OriginZ);
        return Vector3.DistanceSquared(start, run.Spawn) <= 48 * 48 && MathF.Abs(start.Z - run.Spawn.Z) <= 16;
    }

    private void EnsureTestBotLock(TestBotRun run)
    {
        if (run.LockToken > 0 || controller == null || controller.IsLocked(run.Slot, LockKind.All)) return;
        run.LockToken = controller.AcquireLock(run.Slot, LockKind.All);
        if (run.LockToken <= 0) run.LockToken = 0;
    }

    private void ReleaseTestBotLock(TestBotRun run)
    {
        if (run.LockToken > 0 && controller != null) controller.ReleaseLock(run.Slot, run.LockToken);
        run.LockToken = 0;
    }

    private void PrepareTestBotInventory(TestBotRun run, CCSPlayerController player, CCSPlayerPawn pawn, RecordingClip clip)
    {
        if (controller == null) return;
        var weapons = new HashSet<int>();
        var utility = new Dictionary<int, int>();
        if (run.Candidate?.Info.Events is { } events)
        {
            foreach (var ev in events)
            {
                if (ev.Action == "grenade_thrown")
                {
                    int def = UtilityDefFromName(ev.Weapon);
                    if (def > 0) utility[def] = utility.GetValueOrDefault(def) + 1;
                }
                else if (ev.Action is "equip" or "weapon_fire")
                {
                    int def = WeaponDefFromName(ev.Weapon);
                    if (def > 0 && !RecordedRoutes.IsUtility(def) && RecordedRoutes.Weapon(def) != 9001) weapons.Add(def);
                }
            }
        }
        foreach (int def in clip.Ticks.Select(t => t.WeaponDefIndex).Where(RecordedRoutes.IsUtility).Distinct())
            if (!utility.ContainsKey(def)) utility[def] = 1;
        foreach (int def in clip.Ticks.Select(t => t.WeaponDefIndex).Distinct())
            if (def > 0 && !RecordedRoutes.IsUtility(def) && RecordedRoutes.Weapon(def) != 9001 && TestBotWeaponDefs.Values.Contains(def))
                weapons.Add(def);
        foreach (int def in weapons.Order())
        {
            if (AvailableWeaponDef(pawn, def) > 0) continue;
            string? name = TestBotWeaponDefs.FirstOrDefault(pair => pair.Value == def).Key;
            if (string.IsNullOrEmpty(name)) continue;
            if (player.GiveNamedItem<CCSWeaponBase>(name) is not { IsValid: true }) continue;
            DeductTestBotCost(player, def);
            testBotPurchases++;
        }
        foreach (var pair in utility.OrderBy(pair => pair.Key))
        {
            int def = pair.Key;
            string name = def switch
            {
                43 => "weapon_flashbang", 44 => "weapon_hegrenade", 45 => "weapon_smokegrenade",
                46 => "weapon_molotov", 47 => "weapon_decoy", 48 => "weapon_incgrenade", _ => ""
            };
            if (name.Length == 0) continue;
            int wanted = Math.Clamp(pair.Value, 1, def == 43 ? 2 : 1);
            int have = AvailableWeaponDef(pawn, def) > 0 ? 1 : 0;
            for (int i = have; i < wanted; i++)
            {
                if (player.GiveNamedItem<CCSWeaponBase>(name) is not { IsValid: true }) break;
                DeductTestBotCost(player, def);
                testBotPurchases++;
            }
        }
        int firstWeapon = clip.Ticks[0].WeaponDefIndex;
        int availableFirst = AvailableWeaponDef(pawn, firstWeapon);
        if (availableFirst > 0 && !RecordedRoutes.SameHeldWeapon(controller.BotActiveWeaponDef(run.Slot), availableFirst))
            controller.SwitchBotWeapon(run.Slot, availableFirst);
        Logger.LogInformation("[Studio TestBot] {Bot} restored recorded loadout with {Count} total purchases, ready weapon {Weapon}",
            player.PlayerName, testBotPurchases, firstWeapon);
    }

    private static void DeductTestBotCost(CCSPlayerController player, int def)
    {
        if (!TestBotPrices.TryGetValue(def, out int price) || player.InGameMoneyServices is not { } wallet) return;
        wallet.Account = Math.Max(0, wallet.Account - price);
        Utilities.SetStateChanged(player, "CCSPlayerController", "m_pInGameMoneyServices");
    }

    private static int WeaponDefFromName(string value)
    {
        string name = value.Trim().ToLowerInvariant();
        if (name.StartsWith("weapon_")) name = name.Substring(7);
        if (name.Length == 0 || name is "knife" or "knife_t" or "c4" or "world" or "taser") return 0;
        return TestBotWeaponDefs.TryGetValue("weapon_" + name, out int def) ? def : 0;
    }

    private static int UtilityDefFromName(string value)
    {
        string name = value.Trim().ToLowerInvariant().Replace("weapon_", "");
        return name switch
        {
            "flashbang" => 43, "hegrenade" => 44, "smokegrenade" => 45,
            "molotov" => 46, "decoy" => 47, "incgrenade" => 48, _ => 0
        };
    }

    private void StartTestBotReplay(CCSPlayerController player, TestBotRun run, CCSPlayerPawn pawn, RecordingClip clip, float now)
    {
        if (controller == null) return;
        if (controller.IsReplaying(run.Slot)) controller.StopReplay(run.Slot);
        ReleaseTestBotLock(run);
        if (!controller.SetReplayPawn(run.Slot, pawn.Handle) || !controller.LoadReplay(run.Slot, clip) ||
            !controller.StartReplay(run.Slot))
        {
            FailTestBot(player, run, "原生逐帧回放启动失败");
            EnsureTestBotLock(run);
            return;
        }
        run.Clip = clip;
        run.Phase = TestBotPhase.Replaying;
        testBotStarts++;
        if (!run.Reported && Utilities.GetPlayerFromSlot(0) is { } host)
            host.PrintToChat($"[Studio] {player.PlayerName}：开始 1:1 复刻录制 {run.Candidate?.Stem ?? "片段"}（{clip.Ticks.Length} 帧）。");
        run.Reported = true;
        Logger.LogInformation("[Studio TestBot] {Bot} started {Clip} on slot {Slot} with {Frames} frames",
            player.PlayerName, run.Candidate?.Stem, run.Slot, clip.Ticks.Length);
    }

    private void FinishTestBotReplay(CCSPlayerController player, TestBotRun run, CCSPlayerPawn pawn, float now)
    {
        testBotCompleted++;
        if (run.Observed > 0 && Utilities.GetPlayerFromSlot(0) is { } host)
        {
            double position = Math.Sqrt(run.SumPositionSq / run.Observed);
            double angle = Math.Sqrt(run.SumAngleSq / run.Observed);
            host.PrintToChat($"[Studio] {player.PlayerName}：1:1 复刻完成，{run.Observed} 帧，位置误差 {position:F2}，视角误差 {angle:F2}°。");
            Logger.LogInformation("[Studio TestBot] {Bot} completed with position RMS {Position:F2} and angle RMS {Angle:F2}",
                player.PlayerName, position, angle);
        }
        run.Phase = TestBotPhase.Finished;
        if (player.PawnIsAlive && pawn.IsValid) EnsureTestBotLock(run);
    }

    private void FailTestBot(CCSPlayerController player, TestBotRun run, string reason)
    {
        run.Phase = TestBotPhase.Failed;
        Logger.LogWarning("[Studio TestBot] {Bot}: {Reason}", player.PlayerName, reason);
        if (!run.Reported && Utilities.GetPlayerFromSlot(0) is { } host)
            host.PrintToChat($"[Studio] {player.PlayerName}：{reason}，本回合原地等待。");
        run.Reported = true;
        EnsureTestBotLock(run);
    }

    private static RecordingClip TrimRecordingClip(RecordingClip clip, int skip)
    {
        if (skip <= 0) return clip;
        int tickCount = clip.Ticks.Length - skip;
        if (tickCount < 2) return new RecordingClip([], [], [], []);
        var ticks = clip.Ticks.AsSpan(skip).ToArray();
        var commands = clip.Commands.AsSpan(skip).ToArray();
        int subStart = 0;
        for (int i = 0; i < skip; i++) subStart += (int)clip.Ticks[i].NumSubtick;
        int subEnd = Math.Min(clip.Subticks.Length, subStart + ticks.Sum(t => (int)t.NumSubtick));
        var subticks = subStart <= subEnd ? clip.Subticks.AsSpan(subStart, subEnd - subStart).ToArray() : [];
        ClipMetadata? metadata = null;
        if (clip.Metadata != null && clip.Metadata.ServerTicks.Length == clip.Ticks.Length)
            metadata = new ClipMetadata(clip.Metadata.SessionId, clip.Metadata.FirstFrameIndex + (ulong)skip,
                clip.Metadata.ServerTicks.AsSpan(skip).ToArray());
        return new RecordingClip(ticks, subticks, commands, SliceInputHistory(clip.InputHistory, clip.Ticks.Length, skip)) { Metadata = metadata };
    }

    private static byte[] SliceInputHistory(byte[] history, int tickCount, int skip)
    {
        if (history.Length == 0) return [];
        using var output = new MemoryStream(history.Length);
        int offset = 0;
        for (int i = 0; i < tickCount; i++)
        {
            if (offset + 4 > history.Length) return [];
            uint size = (uint)(history[offset] | history[offset + 1] << 8 | history[offset + 2] << 16 | history[offset + 3] << 24);
            offset += 4;
            if (size > history.Length - offset) return [];
            if (i >= skip)
            {
                output.Write(history, offset - 4, 4);
                output.Write(history, offset, (int)size);
            }
            offset += (int)size;
        }
        if (offset != history.Length) return [];
        return output.ToArray();
    }

    private void StopTestBotRun(int slot)
    {
        if (!testBotRuns.Remove(slot, out var run)) return;
        if (controller == null) return;
        if (run.LockToken > 0) controller.ReleaseLock(slot, run.LockToken);
        if (controller.IsReplaying(slot)) controller.StopReplay(slot);
    }

    private void StopAllTestBotRuns()
    {
        foreach (int slot in testBotRuns.Keys.ToArray()) StopTestBotRun(slot);
        if (controller != null)
            foreach (var player in GameRoster.Players().Where(TestBotNameMatches))
                if (controller.IsReplaying(player.Slot)) controller.StopReplay(player.Slot);
    }
}